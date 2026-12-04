using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PortfolioOptimizer.Application.Abstractions;
using PortfolioOptimizer.Application.Common;
using PortfolioOptimizer.Application.Fx;
using PortfolioOptimizer.Application.Dtos;
using PortfolioOptimizer.Application.MarketData;
using PortfolioOptimizer.Application.Portfolios;
using PortfolioOptimizer.Domain;
using PortfolioOptimizer.Optimization;
using PortfolioOptimizer.Optimization.Portfolio;
using PortfolioOptimizer.Optimization.Statistics;

namespace PortfolioOptimizer.Application.Optimization;

public sealed class OptimizationService(
    IApplicationDbContext db,
    PortfolioService portfolios,
    PortfolioValuationService valuations,
    PriceQueryService prices,
    FxService fx,
    IPortfolioOptimizer optimizer,
    AnalyticsConventions conventions,
    ICurrentUser currentUser,
    TimeProvider clock,
    UnsavedResults unsaved,
    ILogger<OptimizationService> logger)
{
    public const int MinimumObservations = 60;

    /// <summary>
    /// Largest Math Optimization universe. Mean-variance weights of more stocks than this are not meaningful with a few
    /// years of daily returns (the covariance matrix has more parameters than observations), and the solve would exceed
    /// the request timeout.
    /// </summary>
    public const int MaxUniverse = 500;

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public const string Methodology =
        "Expected returns: arithmetic mean of daily simple returns of adjusted closes × 252 (historical estimate, not a forecast). " +
        "Covariance: sample (n−1) or Ledoit–Wolf shrinkage towards a scaled identity, annualized × 252. " +
        "Returns are aligned on dates where every selected asset has a price (no forward-filling). " +
        "Optimization: long-only mean-variance QP solved with an ADMM (OSQP-style) solver with active-set polishing; maximum Sharpe via the " +
        "Cornuejols–Tütüncü homogenization; risk-constrained objective via bisection along the efficient frontier. " +
        "Max-holdings and minimum-position limits use a heuristic (remove smallest position, re-solve). Cash earns 0% in the optimizer. " +
        "Sharpe = (expected return − risk-free rate) / volatility. Historical estimates of expected returns are noisy; results are not guarantees.";

    public async Task<OptimizationRunDto> RunAsync(Guid portfolioId, RunOptimizationRequest request, CancellationToken ct)
    {
        var portfolio = await portfolios.LoadAsync(portfolioId, ct);
        portfolio.EnsureActive();
        var settings = request.Settings?.ToDomain() ?? portfolio.Settings;
        if (settings.Universe.Count > MaxUniverse)
            throw new ValidationException("universe",
                $"A Math Optimization can use at most {MaxUniverse} stocks; this universe has {settings.Universe.Count}. Narrow it by market, index or sector.");
        var persistSettings = request.Settings is not null && request.PersistSettings;
        // An unsaved run (D-80) changes nothing: the portfolio's defaults are updated only when it is saved.
        if (persistSettings && !request.Draft)
            await portfolios.UpdateSettingsAsync(portfolioId, settings, ct);

        var timer = new PhaseTimer();
        var (run, assets) = await EvaluateAsync(portfolio, portfolio.OwnerId, settings, request.FrontierPoints, ct, timer: timer);
        if (request.Draft)
            unsaved.Put(new UnsavedResult { Id = run.Id, OwnerId = portfolio.OwnerId, PortfolioId = portfolio.Id, Entity = run, PersistSettings = persistSettings, ExpiresAtUtc = unsaved.NewExpiry() });
        else
        {
            db.OptimizationRuns.Add(run);
            await db.SaveChangesAsync(ct);
        }
        timer.Mark("store");
        if (run.Status == OptimizationRunStatus.Succeeded)
            logger.LogInformation("Optimization run {RunId} for portfolio {PortfolioId}: {Objective} E[r]={Return:P2} σ={Vol:P2}",
                run.Id, portfolioId, run.Objective, run.ExpectedReturn, run.Volatility);
        else
            logger.LogInformation("Optimization run {RunId} ended with {Status}: {Message}", run.Id, run.Status, run.Message);
        var dto = ToDto(run, assets) with { IsSaved = !request.Draft };
        timer.Mark("response");
        logger.LogInformation("Optimization run {RunId} ({Count} stocks) phases: {Phases}", run.Id, run.Symbols.Count, timer);
        return dto;
    }

    /// <summary>
    /// Checks a Math Optimization setup before it runs (AMIR-67): the same data steps as a run (prices, exchange rates, common
    /// window, estimates), then <see cref="IPortfolioOptimizer.Check"/> instead of the solve. Lists every problem with its fixes;
    /// stores nothing. Read-only, so archived portfolios can be checked too.
    /// </summary>
    public async Task<OptimizationCheckDto> CheckAsync(Guid portfolioId, CheckOptimizationRequest request, CancellationToken ct)
    {
        var portfolio = await portfolios.LoadAsync(portfolioId, ct);
        var settings = request.Settings?.ToDomain() ?? portfolio.Settings;
        var now = clock.GetUtcNow().UtcDateTime;
        var universe = settings.Universe.Except(settings.ExcludedSymbols, StringComparer.OrdinalIgnoreCase).ToList();
        OptimizationCheckDto Stop(string area, string message) =>
            new(false, [new SetupFindingDto("Blocked", area, message, [])], universe.Count, 0, [], null, null, 0, portfolio.BaseCurrency, now);
        if (universe.Count == 0) return Stop("Universe", "The universe is empty: choose stocks first.");
        if (universe.Count > MaxUniverse)
            return Stop("Universe", $"A Math Optimization can use at most {MaxUniverse} stocks; this universe has {universe.Count}. Narrow it by market, index or sector.");

        var check = new SetupCheckResult();
        var (run, _) = await EvaluateAsync(portfolio, portfolio.OwnerId, settings, 2, ct, check: check);
        var findings = new List<SetupFinding>();
        if (check.ShortHistory.Count > 0)
            findings.Add(SetupFinding.Warning("Data",
                $"{check.ShortHistory.Count} stock(s) have too little stored history and are left out: {Names(check.ShortHistory)}. The other findings count without them – fetch their prices first.",
                new SetupFix("FetchPrices", string.Join(",", check.ShortHistory.Take(50)), 0, $"Fetch prices for {Math.Min(50, check.ShortHistory.Count)} stock(s)")));
        var otherExcluded = check.Excluded.Except(check.ShortHistory).ToList();
        if (otherExcluded.Count > 0)
            findings.Add(SetupFinding.Warning("Data", $"{otherExcluded.Count} stock(s) are left out for missing exchange rates or a short common window: {Names(otherExcluded)}. The run's diagnostics give each reason."));
        if (run.Status == OptimizationRunStatus.InvalidInput)
            findings.Insert(0, SetupFinding.Blocked("Data", run.Message ?? "The data are not sufficient for an optimization."));
        else
        {
            if (run.Observations < settings.LookbackDays * 0.8)
                findings.Add(SetupFinding.Warning("Data",
                    $"Only {run.Observations} daily returns are shared by all stocks, fewer than the {settings.LookbackDays}-day lookback; the shortest histories set the window."));
            if (run.UsesSimulatedData)
                findings.Add(SetupFinding.Warning("Data", "Some prices are SIMULATED: the result is a demonstration, not an estimate from market data."));
            findings.AddRange(check.Findings);
        }
        return new OptimizationCheckDto(
            !findings.Any(f => f.Severity == FindingSeverity.Blocked),
            findings.Select(f => new SetupFindingDto(f.Severity.ToString(), f.Area, f.Message,
                f.Fixes.Select(x => new SetupFixDto(x.Target, x.Group, x.Value, x.Label)).ToList())).ToList(),
            universe.Count, run.Symbols.Count, check.Excluded, run.Observations > 0 ? run.PeriodStart : null,
            run.Observations > 0 ? run.PeriodEnd : null, run.Observations, run.Currency, now);

        static string Names(List<string> symbols) => string.Join(", ", symbols.Take(8)) + (symbols.Count > 8 ? $" and {symbols.Count - 8} more" : "");
    }

    /// <summary>
    /// A trial optimization (D-76): the complete run of <see cref="RunAsync"/> on these settings – the same data steps, solve
    /// and validation – but nothing is stored and the portfolio's settings are not changed. Read-only, so it is owner-scoped
    /// like a check and works on archived portfolios too. Solve repeats the run and stores it.
    /// </summary>
    public async Task<OptimizationTrialDto> TrialAsync(Guid portfolioId, CheckOptimizationRequest request, CancellationToken ct)
    {
        var portfolio = await portfolios.LoadAsync(portfolioId, ct);
        var settings = request.Settings?.ToDomain() ?? portfolio.Settings;
        if (settings.Universe.Count > MaxUniverse)
            throw new ValidationException("universe",
                $"A Math Optimization can use at most {MaxUniverse} stocks; this universe has {settings.Universe.Count}. Narrow it by market, index or sector.");
        var started = System.Diagnostics.Stopwatch.StartNew();
        var (run, _) = await EvaluateAsync(portfolio, portfolio.OwnerId, settings, new RunOptimizationRequest().FrontierPoints, ct);
        started.Stop();
        var ok = run.Status == OptimizationRunStatus.Succeeded;
        return new OptimizationTrialDto(run.Status.ToString(), run.Message, ok ? run.ExpectedReturn : null, ok ? run.Volatility : null,
            ok ? run.SharpeRatio : null, ok ? run.Weights.Count(w => w.Weight > 1e-6) : 0, run.Symbols.Count, started.ElapsedMilliseconds,
            clock.GetUtcNow().UtcDateTime);
    }

    /// <summary>
    /// Runs the optimization for <paramref name="settings"/> and returns the complete run record WITHOUT saving it
    /// (successful or not). <see cref="RunAsync"/> saves it; Matrix Pilot uses it as an unsaved evaluation and never saves it, as the
    /// pilot only proposes. Without a portfolio, there are no current holdings (no turnover limit context) and
    /// <see cref="OptimizationRun.PortfolioId"/> stays empty until the run is saved to a portfolio.
    /// </summary>
    /// <param name="analysisCurrency">Currency of the analysis when there is no portfolio (the portfolio's base currency wins).</param>
    /// <param name="asOf">Last price date the estimate may use (Matrix Pilot's decision date); null = the latest stored prices.</param>
    public async Task<(OptimizationRun Run, Dictionary<string, Asset> Assets)> EvaluateAsync(Portfolio? portfolio, Guid ownerId, PortfolioSettings settings,
        int frontierPoints, CancellationToken ct, string? analysisCurrency = null, DateOnly? asOf = null, PhaseTimer? timer = null, SetupCheckResult? check = null)
    {
        var sw = Stopwatch.StartNew();
        timer ??= new PhaseTimer();
        var app = await prices.SettingsAsync(ct);
        var source = app.ActiveProvider;
        var run = new OptimizationRun
        {
            Id = Guid.NewGuid(),
            PortfolioId = portfolio?.Id ?? Guid.Empty,
            OwnerId = ownerId,
            CreatedAtUtc = clock.GetUtcNow().UtcDateTime,
            Objective = settings.Objective,
            PriceSource = source,
            SettingsSnapshot = settings,
        };

        var diagnostics = new List<string>();
        var excludedForData = check?.Excluded ?? [];
        var shortHistory = check?.ShortHistory ?? [];
        var universe = settings.Universe.Except(settings.ExcludedSymbols, StringComparer.OrdinalIgnoreCase).ToList();
        run.Currency = portfolio?.BaseCurrency ?? analysisCurrency ?? app.DefaultCurrency;
        if (universe.Count > 0)
        {
            // Stocks of any currency are analysed in the portfolio's base currency; the benchmark is converted the same way.
            var currency = await UniverseCurrency.ResolveAsync(db, universe, settings.BenchmarkSymbol, portfolio?.BaseCurrency ?? analysisCurrency, ct);
            if (currency.Note is not null) diagnostics.Add(currency.Note);
            run.Currency = currency.Currency;
            settings = settings with { BenchmarkSymbol = currency.Benchmark };
            run.SettingsSnapshot = settings;
        }
        var assets = await db.Assets.AsNoTracking().Where(a => universe.Contains(a.Symbol)).ToDictionaryAsync(a => a.Symbol, ct);
        timer.Mark("setup");

        var conversion = await fx.GetSeriesInCurrencyAsync(universe, source, null, asOf, run.Currency, ct, settings.LookbackDays + 1);
        var series = conversion.PriceSeries();
        timer.Mark("prices");
        run.FxSource = conversion.FxSource;
        diagnostics.AddRange(conversion.Notes);
        var usable = new List<string>();
        foreach (var symbol in universe)
        {
            if (conversion.Excluded.TryGetValue(symbol, out var why))
            {
                excludedForData.Add(symbol);
                diagnostics.Add($"{symbol}: excluded – {why}");
            }
            else if (!series.TryGetValue(symbol, out var s) || s.Points.Count == 0)
            {
                shortHistory.Add(symbol);
                excludedForData.Add(symbol);
                diagnostics.Add($"{symbol}: no stored price data; excluded. Fetch its price history first.");
            }
            else if (s.Points.Count < MinimumObservations + 1)
            {
                shortHistory.Add(symbol);
                excludedForData.Add(symbol);
                diagnostics.Add($"{symbol}: only {s.Points.Count} prices (minimum {MinimumObservations + 1}); excluded for insufficient history.");
            }
            else
            {
                usable.Add(symbol);
                if (!s.UsesAdjustedClose) diagnostics.Add($"{symbol}: adjusted closes unavailable; raw closes used (dividends ignored).");
            }
        }
        run.UsesSimulatedData = series.Values.Any(s => s.IsSimulated);

        if (usable.Count == 0)
            return (Fail(run, OptimizationRunStatus.InvalidInput, "No asset in the universe has sufficient price history. Synchronize market data first.", diagnostics, excludedForData, sw), assets);

        // One common window for all assets: recent listings or stale histories would shrink it for every other asset.
        var points = series.Where(kv => usable.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value.Points);
        var (kept, outOfWindow) = CommonWindow.Choose(points, usable, Math.Max(MinimumObservations + 1, settings.LookbackDays / 2));
        foreach (var x in outOfWindow)
        {
            excludedForData.Add(x.Symbol);
            diagnostics.Add($"{x.Symbol}: {x.Reason}");
        }
        usable = [.. kept];
        var matrix = ReturnMatrix.Build(points, usable);
        run.Symbols = usable;
        run.PeriodStart = matrix.PriceDates.FirstOrDefault();
        run.PeriodEnd = matrix.PriceDates.LastOrDefault();
        run.Observations = matrix.Observations;
        run.DataSnapshotHash = Hash(series, usable, matrix.PriceDates);
        diagnostics.AddRange(DroppedObservationNotes(matrix.DroppedObservations));

        if (matrix.Observations < MinimumObservations)
            return (Fail(run, OptimizationRunStatus.InvalidInput,
                $"Only {matrix.Observations} aligned daily returns are available (minimum {MinimumObservations}). Check for assets with short or non-overlapping histories.",
                diagnostics, excludedForData, sw), assets);

        timer.Mark("returns");
        var est = CovarianceEstimator.Estimate(matrix.Returns, settings.CovarianceMethod.ToOptimization(), conventions);
        timer.Mark("estimate");
        var groups = await AssetGroups.LoadAsync(db, usable, withLabels: true, ct);
        var current = portfolio is null ? null : await CurrentWeightsAsync(portfolio, usable, diagnostics, ct);
        var input = new OptimizationInput(usable, est.ExpectedReturns, est.Covariance, settings.Objective.ToOptimization(),
            settings.ToConstraints(groups), settings.RiskFreeRate, current);
        if (check is not null)
        {
            // The setup check (AMIR-67) stops here: the same input the solver would get, checked instead of solved.
            check.Findings.AddRange(optimizer.Check(input, ct));
            var bench = await BenchmarkSeriesAsync(settings.BenchmarkSymbol, source, matrix.PriceDates, run.Currency, diagnostics, ct);
            if (bench is null || !matrix.PriceDates.All(bench.ContainsKey))
                check.Findings.Add(SetupFinding.Warning("Data", $"The benchmark {settings.BenchmarkSymbol} has no prices for every date of the window, so the run shows no benchmark comparison."));
            run.Diagnostics = diagnostics;
            run.DurationMs = sw.Elapsed.TotalMilliseconds;
            return (run, assets);
        }

        timer.Mark("holdings");
        var result = optimizer.Optimize(input);
        timer.Mark("solve");
        diagnostics.AddRange(result.Diagnostics);
        run.SolverIterations = result.SolverIterations;
        run.SolverCalls = result.SolverCalls;

        var benchmark = await BenchmarkSeriesAsync(settings.BenchmarkSymbol, source, matrix.PriceDates, run.Currency, diagnostics, ct);
        timer.Mark("benchmark");
        var analytics = BuildAnalytics(input, est, matrix, series, settings, result, excludedForData, benchmark, frontierPoints, timer);
        run.AnalyticsJson = JsonSerializer.Serialize(analytics, Json);
        timer.Mark("json");

        if (!result.Succeeded)
        {
            var status = result.Status switch
            {
                OptimizationStatus.Infeasible => OptimizationRunStatus.Infeasible,
                OptimizationStatus.InvalidInput => OptimizationRunStatus.InvalidInput,
                _ => OptimizationRunStatus.Failed,
            };
            return (Fail(run, status, result.Message, diagnostics, excludedForData, sw, keepAnalytics: true), assets);
        }

        // Independent check of the solver's answer against the user's hard constraints; a violation fails the run (nothing is relaxed).
        var validation = AllocationValidator.Validate(usable, result.Weights!, input.Constraints, result.Statistics!.ExpectedReturn, result.Statistics.Volatility, current);
        if (!validation.IsValid)
            return (Fail(run, OptimizationRunStatus.Failed, $"The solver's allocation failed independent validation: {string.Join(" ", validation.Violations)}",
                diagnostics, excludedForData, sw, keepAnalytics: true), assets);
        diagnostics.Add($"Independent validation passed ({string.Join(", ", validation.Checks)}).");

        run.Status = OptimizationRunStatus.Succeeded;
        run.Message = result.Message;
        run.ExpectedReturn = result.Statistics!.ExpectedReturn;
        run.Volatility = result.Statistics.Volatility;
        run.SharpeRatio = result.Statistics.SharpeRatio;
        run.Diagnostics = diagnostics;
        run.Weights = usable.Select((s, i) => new OptimizationRunWeight
        {
            RunId = run.Id,
            Symbol = s,
            AssetId = assets[s].Id,
            Weight = result.Weights![i],
            ExpectedReturn = est.ExpectedReturns[i],
            Volatility = est.Volatilities[i],
            RiskContribution = result.RiskContributions?[i],
        }).ToList();
        run.DurationMs = sw.Elapsed.TotalMilliseconds;
        return (run, assets);
    }

    /// <summary>The DTO of an unsaved run (unsaved evaluations use the same shape as saved runs).</summary>
    public async Task<OptimizationRunDto> ToDtoAsync(OptimizationRun run, CancellationToken ct)
    {
        var assets = await db.Assets.AsNoTracking().Where(a => run.Symbols.Contains(a.Symbol)).ToDictionaryAsync(a => a.Symbol, ct);
        return ToDto(run, assets);
    }

    public async Task<PagedResult<OptimizationRunSummaryDto>> ListAsync(Guid portfolioId, int page, int pageSize, CancellationToken ct)
    {
        if (page < 1 || pageSize is < 1 or > 200) throw new ValidationException("Invalid paging parameters (page ≥ 1, 1 ≤ pageSize ≤ 200).");
        await portfolios.EnsureExistsAsync(portfolioId, ct);
        return await PageAsync(db.OptimizationRuns.AsNoTracking().Where(r => r.PortfolioId == portfolioId), page, pageSize, ct);
    }

    /// <summary>Optimization history of the current user across all portfolios, newest first.</summary>
    public async Task<PagedResult<OptimizationRunSummaryDto>> ListForUserAsync(Guid? portfolioId, OptimizationRunStatus? status, int page, int pageSize, CancellationToken ct)
    {
        if (page < 1 || pageSize is < 1 or > 200) throw new ValidationException("Invalid paging parameters (page ≥ 1, 1 ≤ pageSize ≤ 200).");
        var owner = currentUser.RequireUserId();
        var q = db.OptimizationRuns.AsNoTracking().Where(r => r.OwnerId == owner);
        if (portfolioId is { } pid) q = q.Where(r => r.PortfolioId == pid);
        if (status is { } st) q = q.Where(r => r.Status == st);
        return await PageAsync(q, page, pageSize, ct);
    }

    private static async Task<PagedResult<OptimizationRunSummaryDto>> PageAsync(IQueryable<OptimizationRun> q, int page, int pageSize, CancellationToken ct)
    {
        var total = await q.CountAsync(ct);
        var runs = await q.OrderByDescending(r => r.CreatedAtUtc).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(r => new { r.Id, r.PortfolioId, r.CreatedAtUtc, r.Objective, r.Status, r.Message, r.ExpectedReturn, r.Volatility, r.SharpeRatio, r.Symbols, r.PeriodStart, r.PeriodEnd, r.PriceSource, r.UsesSimulatedData, r.Currency })
            .ToListAsync(ct);
        var items = runs.Select(r => new OptimizationRunSummaryDto(r.Id, r.PortfolioId, r.CreatedAtUtc, r.Objective, r.Status, r.Message,
            r.ExpectedReturn, r.Volatility, r.SharpeRatio, r.Symbols.Count, r.PeriodStart, r.PeriodEnd, r.PriceSource, r.UsesSimulatedData, r.Currency)).ToList();
        return new PagedResult<OptimizationRunSummaryDto>(items, page, pageSize, total);
    }

    public async Task<OptimizationRunDto> GetAsync(Guid runId, CancellationToken ct)
    {
        var run = await LoadRunAsync(runId, ct, includeUnsaved: true);
        var assets = await db.Assets.AsNoTracking().Where(a => run.Symbols.Contains(a.Symbol)).ToDictionaryAsync(a => a.Symbol, ct);
        return ToDto(run, assets) with { IsSaved = !unsaved.Contains(run.Id) };
    }

    /// <summary>
    /// Save (D-80): stores an unsaved run of the caller with its finished backtests – and, when asked at Solve, its settings as
    /// the portfolio's defaults – in one transaction. A run that is already stored is returned as it is; a backtest still
    /// running → 409; another user's or an expired run → 404.
    /// </summary>
    public async Task<OptimizationRunDto> SaveAsync(Guid portfolioId, Guid runId, CancellationToken ct)
    {
        var owner = currentUser.RequireUserId();
        var portfolio = await portfolios.LoadAsync(portfolioId, ct);
        var entry = unsaved.Get(runId, owner);
        if (entry is null || entry.PortfolioId != portfolioId)
        {
            var stored = await GetAsync(runId, ct);
            return stored.PortfolioId == portfolioId ? stored : throw new NotFoundException("Optimization run", runId);
        }
        portfolio.EnsureActive();
        var backtests = unsaved.ChildrenOf(runId);
        if (backtests.Any(b => b.As<BacktestRun>().Status is JobStatus.Queued or JobStatus.Running))
            throw new ConflictException("A backtest of this optimization is still running; save once it has finished.");
        var run = entry.As<OptimizationRun>();
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            if (entry.PersistSettings) await portfolios.UpdateSettingsAsync(portfolioId, run.SettingsSnapshot, ct);
            db.OptimizationRuns.Add(run);
            foreach (var b in backtests) db.Backtests.Add(b.As<BacktestRun>());
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        unsaved.Remove(runId);
        logger.LogInformation("Optimization run {RunId} saved with {Backtests} backtest(s)", runId, backtests.Count);
        return await GetAsync(runId, ct);
    }

    public async Task<IReadOnlyList<AllocationDto>> GetAllocationAsync(Guid runId, CancellationToken ct) => (await GetAsync(runId, ct)).Allocation;

    /// <summary>
    /// Deletes one Math Optimization of an active portfolio of the current user (another user's run → 404, archived portfolio →
    /// business-rule error). Its weights go with it; trade proposals made from it stay but lose the link, backtests and comparisons keep
    /// their frozen copy of its settings, and holdings and transactions never change.
    /// </summary>
    public async Task DeleteAsync(Guid runId, CancellationToken ct)
    {
        if (unsaved.Get(runId, currentUser.RequireUserId()) is not null) { unsaved.Remove(runId); return; }
        var run = await LoadRunAsync(runId, ct);
        var portfolio = await portfolios.LoadAsync(run.PortfolioId, ct);
        portfolio.EnsureActive();
        await db.OptimizationRuns.Where(r => r.Id == runId && r.OwnerId == run.OwnerId).ExecuteDeleteAsync(ct);
    }

    /// <summary>
    /// Loads one of the current user's stored runs – with <paramref name="includeUnsaved"/> also an unsaved one (D-80); runs of
    /// other users are reported as not found.
    /// </summary>
    public async Task<OptimizationRun> LoadRunAsync(Guid runId, CancellationToken ct, bool includeUnsaved = false)
    {
        var owner = currentUser.RequireUserId();
        if (includeUnsaved && unsaved.Get(runId, owner) is { } entry) return entry.As<OptimizationRun>();
        return await db.OptimizationRuns.AsNoTracking().Include(r => r.Weights).SingleOrDefaultAsync(r => r.Id == runId && r.OwnerId == owner, ct)
               ?? throw new NotFoundException("Optimization run", runId);
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>Current weights in the portfolio currency (foreign positions converted at the rate of their price date).</summary>
    /// <summary>
    /// Notes on observations dropped to align the stocks' dates: one note per number dropped, naming every stock with it
    /// (owner, 2026-12-04: 46 stocks of one EUR portfolio each lost 77 dates – 46 identical lines hid the run's message).
    /// </summary>
    public static IEnumerable<string> DroppedObservationNotes(IReadOnlyDictionary<string, int> dropped) =>
        dropped.Where(d => d.Value > 0)
            .GroupBy(d => d.Value)
            .OrderByDescending(g => g.Key)
            .Select(g =>
            {
                var symbols = g.Select(d => d.Key).Order(StringComparer.Ordinal).ToList();
                return symbols.Count == 1
                    ? $"{symbols[0]}: {g.Key} observation(s) dropped to align dates with the other assets."
                    : $"{symbols.Count} stocks: {g.Key} observation(s) each dropped to align dates with the other assets ({string.Join(", ", symbols)}).";
            });

    private async Task<double[]?> CurrentWeightsAsync(Portfolio portfolio, IReadOnlyList<string> symbols, List<string> diagnostics, CancellationToken ct)
    {
        if (!portfolio.Holdings.Any(h => h.Quantity > 0)) return null;
        var valuation = await valuations.ValueAsync(portfolio, null, ct);
        if (valuation.TotalValue is not { } total || total <= 0)
        {
            diagnostics.AddRange(valuation.Problems);
            diagnostics.Add("Current holdings could not be valued, so turnover against them is not considered.");
            return null;
        }
        var values = valuation.Positions.Values.Where(v => v.Value is not null).ToDictionary(v => v.Symbol, v => v.Value!.Value, StringComparer.OrdinalIgnoreCase);
        return symbols.Select(s => values.TryGetValue(s, out var v) ? (double)(v / total) : 0d).ToArray();
    }

    private async Task<Dictionary<DateOnly, double>?> BenchmarkSeriesAsync(string symbol, string source, IReadOnlyList<DateOnly> dates, string currency,
        List<string> diagnostics, CancellationToken ct)
    {
        if (dates.Count == 0) return null;
        var c = await fx.GetSeriesInCurrencyAsync([symbol], source, dates[0], dates[^1], currency, ct);
        if (c.Excluded.TryGetValue(symbol, out var why))
        {
            diagnostics.Add($"Benchmark {symbol} not shown – {why}");
            return null;
        }
        if (!c.Series.TryGetValue(symbol, out var series) || series.Series.Points.Count == 0) return null;
        if (series.NativeCurrency != currency) diagnostics.Add($"Benchmark {symbol} ({series.NativeCurrency}) converted to {currency} like the stocks.");
        return series.Series.Points.ToDictionary(p => p.Date, p => p.Price);
    }

    private RunAnalyticsDto BuildAnalytics(
        OptimizationInput input, MomentEstimates est, ReturnMatrix matrix, Dictionary<string, PriceSeries> series,
        PortfolioSettings settings, OptimizationResult result, List<string> excludedForData,
        Dictionary<DateOnly, double>? benchmark, int frontierPoints, PhaseTimer timer)
    {
        var symbols = input.Symbols;
        var frontier = optimizer.EfficientFrontier(input with { Objective = OptimizationObjective.MinimumVariance }, frontierPoints)
            .Select(p => new FrontierPointDto(p.ExpectedReturn, p.Volatility, p.SharpeRatio,
                symbols.Select((s, i) => (s, w: p.Weights[i])).Where(x => x.w > 1e-6).ToDictionary(x => x.s, x => x.w)))
            .ToList();
        timer.Mark("frontier");

        var corr = Enumerable.Range(0, symbols.Count).Select(i => Enumerable.Range(0, symbols.Count).Select(j => est.Correlation[i, j]).ToArray()).ToArray();
        var metrics = new PerformanceMetrics(conventions);
        var assetStats = symbols.Select((s, i) => new AssetStatisticsDto(
            s, est.ExpectedReturns[i], est.Volatilities[i],
            PortfolioMath.Sharpe(est.ExpectedReturns[i], est.Volatilities[i], settings.RiskFreeRate),
            matrix.DroppedObservations.GetValueOrDefault(s), series[s].UsesAdjustedClose)).ToList();

        var references = new List<ReferencePortfolioDto>();
        var eq = optimizer.Optimize(input with { Objective = OptimizationObjective.EqualWeight, Constraints = input.Constraints.EqualWeightReference() });
        if (eq.Succeeded) references.Add(new ReferencePortfolioDto("Equal weight", eq.Statistics!.ExpectedReturn, eq.Statistics.Volatility, eq.Statistics.SharpeRatio, "Same universe and cash reserve, 1/N weights."));

        double[]? benchReturns = null;
        if (benchmark is not null && matrix.PriceDates.All(benchmark.ContainsKey))
        {
            var bp = matrix.PriceDates.Select(d => benchmark[d]).ToArray();
            benchReturns = ReturnCalculator.SimpleReturns(bp);
            references.Add(new ReferencePortfolioDto($"Benchmark ({settings.BenchmarkSymbol})",
                metrics.AnnualizedMeanReturn(benchReturns).Value, metrics.AnnualizedVolatility(benchReturns).Value,
                metrics.SharpeRatio(benchReturns, settings.RiskFreeRate).Value, "Historical estimate over the same window."));
        }
        else
        {
            references.Add(new ReferencePortfolioDto($"Benchmark ({settings.BenchmarkSymbol})", null, null, null,
                "Benchmark prices are missing for part of the estimation window; synchronize the benchmark."));
        }

        InSampleSeriesDto? inSample = null;
        if (matrix.Observations > 0)
        {
            var curves = new Dictionary<string, IReadOnlyList<double>>();
            if (result.Weights is not null) curves["Optimized"] = Cumulative(matrix, result.Weights);
            if (eq.Weights is not null) curves["Equal weight"] = Cumulative(matrix, eq.Weights);
            if (benchReturns is not null) curves[$"Benchmark ({settings.BenchmarkSymbol})"] = Wealth(benchReturns);
            inSample = new InSampleSeriesDto(matrix.PriceDates, curves);
        }

        timer.Mark("analytics");
        return new RunAnalyticsDto(frontier, symbols, corr, assetStats, references, inSample, est.ShrinkageIntensity, excludedForData);
    }

    /// <summary>Cumulative return of constant (daily rebalanced) weights over the estimation window; cash earns zero.</summary>
    private static IReadOnlyList<double> Cumulative(ReturnMatrix m, double[] w)
    {
        var r = new double[m.Observations];
        for (var t = 0; t < m.Observations; t++)
            for (var j = 0; j < w.Length; j++)
                r[t] += w[j] * m.Returns[t, j];
        return Wealth(r);
    }

    private static IReadOnlyList<double> Wealth(double[] returns) => ReturnCalculator.WealthIndex(returns).Select(v => v - 1).ToArray();

    /// <summary>Fingerprint of the exact price observations used (lets later readers detect re-downloaded or revised data).</summary>
    public static string Hash(Dictionary<string, PriceSeries> series, IReadOnlyList<string> symbols, IReadOnlyList<DateOnly> dates)
    {
        var sb = new StringBuilder();
        var dateSet = dates.ToHashSet();
        foreach (var s in symbols.OrderBy(x => x, StringComparer.Ordinal))
            foreach (var p in series[s].Points.Where(p => dateSet.Contains(p.Date)))
                sb.Append(s).Append('|').Append(p.Date.ToString("yyyy-MM-dd")).Append('|').Append(p.Price.ToString("R")).Append('\n');
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())))[..16].ToLowerInvariant();
    }

    private static OptimizationRun Fail(OptimizationRun run, OptimizationRunStatus status, string message,
        List<string> diagnostics, List<string> excludedForData, Stopwatch sw, bool keepAnalytics = false)
    {
        run.Status = status;
        run.Message = message;
        run.Diagnostics = diagnostics;
        if (!keepAnalytics)
            run.AnalyticsJson = JsonSerializer.Serialize(new RunAnalyticsDto([], [], [], [], [], null, 0, excludedForData), Json);
        run.DurationMs = sw.Elapsed.TotalMilliseconds;
        return run;
    }

    private static OptimizationRunDto ToDto(OptimizationRun r, IReadOnlyDictionary<string, Asset> assets)
    {
        var analytics = JsonSerializer.Deserialize<RunAnalyticsDto>(r.AnalyticsJson, Json)
                        ?? new RunAnalyticsDto([], [], [], [], [], null, 0, []);
        var allocation = r.Weights.OrderByDescending(w => w.Weight).Select(w =>
        {
            assets.TryGetValue(w.Symbol, out var a);
            return new AllocationDto(w.Symbol, a?.Name, a?.Sector, w.Weight, w.ExpectedReturn, w.Volatility, w.RiskContribution, a?.Currency);
        }).ToList();
        var exposure = allocation.Where(x => x.Weight > 1e-9 && x.Currency is not null).GroupBy(x => x.Currency!)
            .Select(g => new CurrencyExposureDto(g.Key, g.Sum(x => x.Weight), g.Count())).OrderByDescending(e => e.Weight).ToList();
        return new OptimizationRunDto(r.Id, r.PortfolioId, r.CreatedAtUtc, r.Objective, r.Status, r.Message, r.Symbols,
            r.PeriodStart, r.PeriodEnd, r.Observations, r.PriceSource, r.UsesSimulatedData, r.DataSnapshotHash, r.SettingsSnapshot.ToDto(),
            r.ExpectedReturn, r.Volatility, r.SharpeRatio, r.SolverIterations, r.SolverCalls, r.DurationMs, r.Diagnostics,
            allocation, analytics, Methodology, r.Currency, r.FxSource, exposure);
    }
}
