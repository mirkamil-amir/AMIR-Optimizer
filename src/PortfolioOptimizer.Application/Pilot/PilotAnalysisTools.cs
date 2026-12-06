using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using PortfolioOptimizer.Application.Common;
using PortfolioOptimizer.Application.Dtos;
using PortfolioOptimizer.Domain;
using PortfolioOptimizer.MachineLearning.Labels;
using PortfolioOptimizer.MachineLearning.Models;
using PortfolioOptimizer.MachineLearning.Strategy;
using ValidationException = PortfolioOptimizer.Application.Common.ValidationException;

namespace PortfolioOptimizer.Application.Pilot;

/// <summary>
/// Matrix Pilot's analysis tools (AMIR-74, D-88): check and run Math Optimizations, run ML Optimizations, backtest and
/// compare them. Everything Pilot computes is an unsaved draft, exactly like the Optimizations steps of Solver and Pattern
/// (D-80): held in memory for 24 hours and stored only when the owner saves it in the app (Pilot cannot save yet). A saved
/// optimization is re-run as a draft before Pilot backtests it, so a Pilot backtest never adds a stored record. Every
/// request goes through the same services and validation as the app.
/// </summary>
public sealed partial class PilotToolbox
{
    /// <summary>When the current answer must be finished; waits for background work end well before it.</summary>
    public DateTimeOffset Deadline { get; set; } = DateTimeOffset.MaxValue;

    private static readonly TimeSpan WaitReserve = TimeSpan.FromSeconds(25);
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(1500);

    private static readonly string[] Objectives = Enum.GetNames<ObjectiveKind>();
    private static readonly string[] Covariances = Enum.GetNames<CovarianceKind>();
    private static readonly string[] Families = Enum.GetNames<ModelFamily>();
    private static readonly string[] Targets = Enum.GetNames<PredictionTarget>();
    private static readonly string[] Weightings = Enum.GetNames<WeightingMethod>();
    private static readonly string[] Rebalances = ["Monthly", "Quarterly", "None"];

    private const string DraftNote =
        "Unsaved draft: held in memory for 24 hours, nothing is stored. The owner can open it in the app (openInApp) and save it there.";

    private static object MathSettingsSchema(bool requirePortfolio) => new
    {
        type = "object", additionalProperties = false,
        required = requirePortfolio ? new[] { "portfolioId" } : [],
        properties = new
        {
            portfolioId = new { type = "string", description = "Portfolio id from list_portfolios. Its saved settings are the starting point." },
            fromOptimizationId = new { type = "string", description = "Start from the settings of this Math Optimization instead (saved or draft); its portfolio is used." },
            symbols = new { type = "array", items = new { type = "string" }, description = "The full universe (exact symbols, at most 500). Omit to keep the starting universe." },
            objective = new { type = "string", @enum = Objectives },
            covariance = new { type = "string", @enum = Covariances },
            lookbackDays = new { type = "integer", minimum = 60, maximum = 5040, description = "Estimation window in trading days (252 ≈ 1 year)." },
            riskFreeRate = new { type = "number", description = "Annual, as a fraction (0.03 = 3 %)." },
            minWeight = new { type = "number", minimum = 0, maximum = 1 },
            maxWeight = new { type = "number", minimum = 0.01, maximum = 1 },
            maxHoldings = new { type = "integer", minimum = 1, maximum = 500 },
            cashReserve = new { type = "number", minimum = 0, maximum = 0.99 },
            targetReturn = new { type = "number", description = "Annual, as a fraction; needed for objective TargetReturn." },
            maxVolatility = new { type = "number", description = "Annual, as a fraction; needed for objective MaximumReturnForRisk." },
            benchmark = new { type = "string", description = "An index or ETF symbol from list_benchmarks." },
            sectorLimits = new { type = "object", additionalProperties = new { type = "number" }, description = "Maximum weight per sector, e.g. {\"Energy\": 0.1}." },
            countryLimits = new { type = "object", additionalProperties = new { type = "number" }, description = "Maximum weight per market code, e.g. {\"US\": 0.5}." },
        },
    };

    private List<PilotTool> AnalysisTools() =>
    [
        new("check_optimization", "Check a Math Optimization setup",
            "Checks a Math Optimization setup before running it: prices, exchange rates, the common window and whether the limits can be met. Lists problems with possible fixes. Stores nothing.",
            Schema(MathSettingsSchema(false)), PilotToolKind.Analyze, CheckOptimizationAsync),
        new("run_optimization", "Run a Math Optimization",
            "Runs a mean-variance Math Optimization (Solver) as an unsaved draft: from a portfolio's settings or an earlier optimization, with the changes given. Returns the in-sample estimates and the allocation. Use check_optimization first when unsure.",
            Schema(MathSettingsSchema(false)), PilotToolKind.Analyze, RunOptimizationAsync),
        new("run_ml_optimization", "Run an ML Optimization",
            "Trains an ML Optimization (Pattern) on a portfolio's universe or given symbols as an unsaved draft and waits for it (up to about a minute). Returns out-of-sample test metrics next to their baselines, the walk-forward backtest and the resulting weights.",
            Schema(new
            {
                type = "object", required = new[] { "portfolioId" }, additionalProperties = false,
                properties = new
                {
                    portfolioId = new { type = "string" },
                    symbols = new { type = "array", items = new { type = "string" }, description = "5–150 exact symbols; omit for the portfolio's universe." },
                    modelFamily = new { type = "string", @enum = Families },
                    target = new { type = "string", @enum = Targets },
                    horizonDays = new { type = "integer", minimum = 5, maximum = 126 },
                    historyYears = new { type = "integer", minimum = 3, maximum = 20 },
                    topK = new { type = "integer", minimum = 1, maximum = 100, description = "How many top-ranked stocks are held." },
                    weighting = new { type = "string", @enum = Weightings },
                    maxWeight = new { type = "number", minimum = 0.01, maximum = 1 },
                    rebalance = new { type = "string", @enum = new[] { "Monthly", "Quarterly" } },
                    benchmark = new { type = "string" },
                },
            }), PilotToolKind.Analyze, RunMlAsync),
        new("get_ml_optimization", "Read an ML Optimization",
            "One ML Optimization (saved or draft) by id: status, out-of-sample test metrics with baselines, walk-forward backtest and the latest weights.",
            Schema(new
            {
                type = "object", required = new[] { "experimentId" }, additionalProperties = false,
                properties = new { experimentId = new { type = "string" } },
            }), PilotToolKind.Read, GetMlAsync),
        new("backtest_optimization", "Backtest an optimization",
            "Backtests a draft Math or ML Optimization over a past period (walk-forward: each rebalance uses only prices up to its date) and waits for it (up to about 40 s). A saved optimization must first be re-run as a draft (run_optimization with fromOptimizationId). Default period: the three years before the optimization's last price date.",
            Schema(new
            {
                type = "object", required = new[] { "optimizationId", "kind" }, additionalProperties = false,
                properties = new
                {
                    optimizationId = new { type = "string", description = "Id of a draft from run_optimization or run_ml_optimization." },
                    kind = new { type = "string", @enum = new[] { "math", "ml" } },
                    startDate = new { type = "string", description = "YYYY-MM-DD" },
                    endDate = new { type = "string", description = "YYYY-MM-DD" },
                    rebalance = new { type = "string", @enum = Rebalances },
                    transactionCostBps = new { type = "number", minimum = 0, maximum = 500, description = "Only when the user names costs; otherwise omit it: the portfolio's own cost setting is used." },
                },
            }), PilotToolKind.Analyze, BacktestAsync),
        new("get_backtest", "Read a backtest",
            "A backtest by id; waits a little if it is still running. Returns its figures for the strategy and the benchmark.",
            Schema(new
            {
                type = "object", required = new[] { "backtestId" }, additionalProperties = false,
                properties = new { backtestId = new { type = "string" } },
            }), PilotToolKind.Read, GetBacktestAsync),
        new("compare_backtests", "Compare backtests",
            "Puts 2–6 finished backtests side by side: total and annualized return, volatility, Sharpe and Sortino ratio, maximum drawdown, turnover and costs, and whether their periods, currencies and costs match. Only compare backtests over the same period.",
            Schema(new
            {
                type = "object", required = new[] { "backtestIds" }, additionalProperties = false,
                properties = new { backtestIds = new { type = "array", items = new { type = "string" }, minItems = 2, maxItems = 6 } },
            }), PilotToolKind.Read, CompareAsync),
    ];

    // ------------------------------------------------------------------ Math Optimization

    private async Task<(Guid PortfolioId, PortfolioSettingsDto Settings)> SettingsFromAsync(JsonElement args, CancellationToken ct)
    {
        Guid portfolioId;
        PortfolioSettingsDto s;
        if (Str(args, "fromOptimizationId") is not null)
        {
            var source = await _optimizations.GetAsync(RequireGuid(args, "fromOptimizationId"), ct);
            portfolioId = source.PortfolioId;
            s = source.Settings;
        }
        else
        {
            portfolioId = RequireGuid(args, "portfolioId");
            s = (await _portfolios.GetAsync(portfolioId, ct)).Settings;
        }
        s = s with
        {
            Universe = StrList(args, "symbols") is { Count: > 0 } symbols ? [.. symbols.Select(Asset.NormalizeSymbol).Distinct()] : s.Universe,
            Objective = EnumArg(args, "objective", s.Objective),
            CovarianceMethod = EnumArg(args, "covariance", s.CovarianceMethod),
            LookbackDays = Int(args, "lookbackDays") ?? s.LookbackDays,
            RiskFreeRate = Dbl(args, "riskFreeRate") ?? s.RiskFreeRate,
            MinWeight = Dbl(args, "minWeight") ?? s.MinWeight,
            MaxWeight = Dbl(args, "maxWeight") ?? s.MaxWeight,
            MaxHoldings = Int(args, "maxHoldings") ?? s.MaxHoldings,
            CashReserve = Dbl(args, "cashReserve") ?? s.CashReserve,
            TargetReturn = Dbl(args, "targetReturn") ?? s.TargetReturn,
            MaxVolatility = Dbl(args, "maxVolatility") ?? s.MaxVolatility,
            BenchmarkSymbol = Str(args, "benchmark") is { } b ? Asset.NormalizeSymbol(b) : s.BenchmarkSymbol,
            SectorLimits = Limits(args, "sectorLimits") ?? s.SectorLimits,
            CountryLimits = Limits(args, "countryLimits") is { } c ? c.ToDictionary(kv => kv.Key.ToUpperInvariant(), kv => kv.Value) : s.CountryLimits,
        };
        Validate(s);
        return (portfolioId, s);
    }

    private async Task<object> CheckOptimizationAsync(JsonElement args, CancellationToken ct)
    {
        var (portfolioId, settings) = await SettingsFromAsync(args, ct);
        return await _optimizations.CheckAsync(portfolioId, new CheckOptimizationRequest { Settings = settings }, ct);
    }

    private async Task<object> RunOptimizationAsync(JsonElement args, CancellationToken ct)
    {
        var (portfolioId, settings) = await SettingsFromAsync(args, ct);
        var run = await _optimizations.RunAsync(portfolioId,
            new RunOptimizationRequest { Settings = settings, PersistSettings = false, Draft = true, FrontierPoints = 10 }, ct);
        return RunSummary(run);
    }

    /// <summary>A Math Optimization for the model: estimates labelled in-sample, the allocation, and where to open it.</summary>
    internal static object RunSummary(OptimizationRunDto r)
    {
        var held = r.Allocation.Where(a => a.Weight > 0.0001).OrderByDescending(a => a.Weight).ToList();
        return new
        {
        optimizationId = r.Id, kind = "math", r.PortfolioId, r.Status, r.Message, saved = r.IsSaved, note = r.IsSaved ? null : DraftNote,
        openInApp = $"/portfolios/{r.PortfolioId}/optimize/{r.Id}",
        r.Currency, r.PeriodStart, r.PeriodEnd, r.Observations, r.UsesSimulatedData,
        estimates = new { r.ExpectedReturn, r.Volatility, r.SharpeRatio, basis = "in-sample, annualized, from past prices – not a forecast" },
        settings = new
        {
            r.Settings.Objective, covariance = r.Settings.CovarianceMethod, r.Settings.LookbackDays, r.Settings.RiskFreeRate, r.Settings.MinWeight,
            r.Settings.MaxWeight, r.Settings.MaxHoldings, r.Settings.CashReserve, benchmark = r.Settings.BenchmarkSymbol, universeSize = r.Symbols.Count,
        },
        positions = held.Count,
        allocation = held.Take(MaxListed).Select(a => new { a.Symbol, a.Name, a.Sector, a.Currency, a.Weight, a.ExpectedReturn, a.Volatility, a.RiskContribution }),
        notListed = held.Count > MaxListed ? new { count = held.Count - MaxListed, weight = held.Skip(MaxListed).Sum(a => a.Weight) } : null,
        r.Diagnostics, r.CurrencyExposure,
        };
    }

    /// <summary>Positions listed per result; the rest are summed, so a large universe stays within the tool-result limit.</summary>
    private const int MaxListed = 40;

    // ------------------------------------------------------------------ ML Optimization

    private async Task<object> RunMlAsync(JsonElement args, CancellationToken ct)
    {
        var portfolioId = RequireGuid(args, "portfolioId");
        var p = await _portfolios.GetAsync(portfolioId, ct);
        var universe = StrList(args, "symbols") is { Count: > 0 } symbols ? symbols.Select(Asset.NormalizeSymbol).Distinct().ToList() : p.Settings.Universe;
        if (universe.Count > CreateMlExperimentRequest.MaxUniverse)
            throw new ValidationException("symbols",
                $"An ML Optimization takes at most {CreateMlExperimentRequest.MaxUniverse} stocks; this universe has {universe.Count}. Pass a smaller list in symbols.");
        var family = EnumArg(args, "modelFamily", ModelFamily.RidgeRegression);
        var target = EnumArg(args, "target", PredictionTarget.ForwardExcessReturn);
        var request = new CreateMlExperimentRequest
        {
            Name = $"Pilot: {family} · {target}",
            Draft = true,
            PortfolioId = portfolioId,
            Universe = universe,
            BenchmarkSymbol = Str(args, "benchmark") is { } b ? Asset.NormalizeSymbol(b) : p.Settings.BenchmarkSymbol,
            ModelFamily = family,
            Target = target,
            HorizonDays = Int(args, "horizonDays") ?? 21,
            HistoryYears = Int(args, "historyYears") ?? 8,
            TopK = Int(args, "topK") ?? 10,
            Weighting = EnumArg(args, "weighting", WeightingMethod.RankWeighted),
            MaxWeight = Dbl(args, "maxWeight") ?? 0.2,
            Rebalance = EnumArg(args, "rebalance", RebalanceKind.Monthly),
            RiskFreeRate = p.Settings.RiskFreeRate,
        };
        Validate(request);
        var created = await _experiments.CreateAsync(request, ct);
        return MlSummary(await WaitAsync(c => _experiments.GetAsync(created.Summary.Id, c), e => Finished(e.Summary.Status), TimeSpan.FromSeconds(75), ct));
    }

    private async Task<object> GetMlAsync(JsonElement args, CancellationToken ct)
    {
        var id = RequireGuid(args, "experimentId");
        return MlSummary(await WaitAsync(c => _experiments.GetAsync(id, c), e => Finished(e.Summary.Status), TimeSpan.FromSeconds(20), ct));
    }

    internal static object MlSummary(MlExperimentDto e)
    {
        var s = e.Summary;
        var done = s.Status is JobStatus.Succeeded or JobStatus.PartiallySucceeded;
        return new
        {
            experimentId = s.Id, kind = "ml", s.PortfolioId, s.Name, s.Status, progress = s.ProgressPercent, s.ProgressMessage, s.Error,
            saved = s.IsSaved, note = done ? (s.IsSaved ? null : DraftNote) : "Still training: ask again with get_ml_optimization in a little while.",
            openInApp = s.PortfolioId is { } pid ? $"/portfolios/{pid}/ml-optimize/{s.Id}" : null,
            s.ModelFamily, s.Target, s.HorizonDays, s.UniverseSize, s.TopK, s.Weighting, e.Currency, s.UsesSimulatedData, s.IsExploratory,
            test = done ? new
            {
                basis = "out-of-sample test period, evaluated once",
                period = e.Results?.TestPeriod, rankCorrelation = s.TestRankCorrelation, outOfSampleR2 = s.TestOutOfSampleR2, rocAuc = s.TestRocAuc,
                metrics = e.Results?.TestMetrics, baselines = e.Results?.Baselines,
            } : null,
            walkForwardBacktest = done ? new { annualizedReturn = s.BacktestAnnualizedReturn, basis = "walk-forward on past prices, hypothetical" } : null,
            weights = e.LatestPredictions?.Predictions.Where(x => x.Selected).OrderByDescending(x => x.TargetWeight)
                .Select(x => new { x.Symbol, x.Name, x.Sector, x.TargetWeight, x.Rank }),
            cashWeight = e.LatestPredictions?.CashWeight, asOf = e.LatestPredictions?.AsOfDate, e.Warnings, e.Disclaimer,
        };
    }

    // ------------------------------------------------------------------ backtests

    private async Task<object> BacktestAsync(JsonElement args, CancellationToken ct)
    {
        var id = RequireGuid(args, "optimizationId");
        var kind = Str(args, "kind") == "ml" ? OptimizationKind.MachineLearning : OptimizationKind.Mathematical;
        Guid portfolioId;
        DateOnly lastDate;
        if (kind == OptimizationKind.Mathematical)
        {
            var run = await _optimizations.GetAsync(id, ct);
            if (run.IsSaved) throw new ValidationException("optimizationId", SavedFirst);
            if (run.Status != OptimizationRunStatus.Succeeded) throw new ValidationException("optimizationId", "Only a successful optimization can be backtested.");
            portfolioId = run.PortfolioId;
            lastDate = run.PeriodEnd ?? Today;
        }
        else
        {
            var e = await _experiments.GetAsync(id, ct);
            if (e.Summary.IsSaved) throw new ValidationException("optimizationId", SavedFirst);
            if (!Finished(e.Summary.Status) || e.Summary.PortfolioId is null)
                throw new ValidationException("optimizationId", "Only a finished ML Optimization of a portfolio can be backtested.");
            portfolioId = e.Summary.PortfolioId.Value;
            lastDate = e.HistoryEnd;
        }
        var end = DateArg(args, "endDate") ?? lastDate;
        var request = new CreateStrategyBacktestRequest
        {
            PortfolioId = portfolioId,
            Strategy = new StrategyRef { Kind = kind, Id = id },
            StartDate = DateArg(args, "startDate") ?? end.AddYears(-3),
            EndDate = end,
            RebalanceFrequency = EnumArg(args, "rebalance", kind == OptimizationKind.MachineLearning ? RebalanceKind.Monthly : RebalanceKind.Quarterly),
            TransactionCostBps = Dbl(args, "transactionCostBps") ?? (await _portfolios.GetAsync(portfolioId, ct)).Settings.TransactionCostBps,
        };
        Validate(request);
        var queued = await _backtests.CreateFromStrategyAsync(request, ct);
        return BacktestSummary(await WaitAsync(c => _backtests.GetAsync(queued.Id, c), b => Finished(b.Status), TimeSpan.FromSeconds(40), ct));
    }

    private const string SavedFirst =
        "This optimization is saved; Pilot backtests drafts only (a backtest of a saved optimization would be stored). Re-run it as a draft with run_optimization and fromOptimizationId, then backtest the draft.";

    private async Task<object> GetBacktestAsync(JsonElement args, CancellationToken ct)
    {
        var id = RequireGuid(args, "backtestId");
        return BacktestSummary(await WaitAsync(c => _backtests.GetAsync(id, c), b => Finished(b.Status), TimeSpan.FromSeconds(20), ct));
    }

    internal static object BacktestSummary(BacktestDto b) => new
    {
        backtestId = b.Id, b.Name, b.Status, b.Error, saved = b.IsSaved,
        note = Finished(b.Status) ? "Hypothetical walk-forward replay on past prices (each rebalance uses only prices up to its date), today's universe (survivorship bias); not a forecast."
            : "Still running: ask again with get_backtest in a little while.",
        period = new { b.Config.StartDate, b.Config.EndDate }, rebalance = b.Config.RebalanceFrequency, costBps = b.Config.TransactionCostBps,
        currency = b.Config.Currency, benchmark = b.Config.BenchmarkSymbol, b.UsesSimulatedData,
        series = b.Result?.Metrics.Select(m => new
        {
            m.Name, m.TotalReturn, annualizedReturn = m.AnnualizedReturn.Value, annualizedVolatility = m.AnnualizedVolatility.Value,
            sharpe = m.SharpeRatio.Value, sortino = m.SortinoRatio.Value, maxDrawdown = m.MaxDrawdown.Value, m.TotalTurnover, m.TotalTransactionCosts,
        }),
        beta = b.Result?.Beta.Value, trackingError = b.Result?.TrackingError.Value, informationRatio = b.Result?.InformationRatio.Value,
        rebalances = b.Result?.Rebalances.Count, warnings = b.Result?.Warnings,
    };

    private async Task<object> CompareAsync(JsonElement args, CancellationToken ct)
    {
        var ids = StrList(args, "backtestIds") ?? [];
        if (ids.Count is < 2 or > 6) throw new ValidationException("backtestIds", "Give 2 to 6 backtest ids.");
        var list = new List<BacktestDto>();
        foreach (var raw in ids.Distinct())
        {
            if (!Guid.TryParse(raw, out var id)) throw new ValidationException("backtestIds", $"{raw} is not a backtest id.");
            list.Add(await _backtests.GetAsync(id, ct));
        }
        var unfinished = list.Where(b => !Finished(b.Status) || b.Result is null).Select(b => b.Name).ToList();
        if (unfinished.Count > 0) throw new ValidationException("backtestIds", $"Not finished yet: {string.Join(", ", unfinished)}. Wait with get_backtest first.");
        string Key(BacktestDto b) => $"{b.Config.StartDate:yyyy-MM-dd}…{b.Config.EndDate:yyyy-MM-dd}";
        return new
        {
            samePeriod = list.Select(Key).Distinct().Count() == 1,
            sameCurrency = list.Select(b => b.Config.Currency).Distinct().Count() == 1,
            sameCosts = list.Select(b => b.Config.TransactionCostBps).Distinct().Count() == 1,
            note = "Figures as computed by each backtest; a fair comparison needs the same period, currency and costs. Past results do not predict future results.",
            backtests = list.Select(BacktestSummary),
        };
    }

    // ------------------------------------------------------------------ helpers

    private DateOnly Today => DateOnly.FromDateTime(_clock.GetUtcNow().UtcDateTime);

    private static bool Finished(JobStatus s) => s is not (JobStatus.Queued or JobStatus.Running);

    /// <summary>Polls until <paramref name="done"/> or the wait ends – at most <paramref name="max"/>, and well before the answer's deadline.</summary>
    private async Task<T> WaitAsync<T>(Func<CancellationToken, Task<T>> get, Func<T, bool> done, TimeSpan max, CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        var until = now + max;
        if (Deadline - WaitReserve < until) until = Deadline - WaitReserve;
        while (true)
        {
            var value = await get(ct);
            if (done(value) || _clock.GetUtcNow() + PollInterval >= until) return value;
            await Task.Delay(PollInterval, _clock, ct);
        }
    }

    /// <summary>Runs the request's data annotations and its own checks, as model binding does for the API.</summary>
    private static void Validate(object request)
    {
        var results = new List<ValidationResult>();
        if (Validator.TryValidateObject(request, new ValidationContext(request), results, validateAllProperties: true)) return;
        throw new ValidationException(results
            .SelectMany(r => (r.MemberNames.Any() ? r.MemberNames : [""]).Select(m => (Member: m, Message: r.ErrorMessage ?? "Invalid value.")))
            .GroupBy(x => x.Member).ToDictionary(g => g.Key, g => g.Select(x => x.Message).ToArray()));
    }

    private static T EnumArg<T>(JsonElement args, string name, T fallback) where T : struct, Enum =>
        Str(args, name) is not { } s ? fallback
        : Enum.TryParse<T>(s, ignoreCase: true, out var v) && Enum.IsDefined(v) ? v
        : throw new ValidationException(name, $"{name} must be one of {string.Join(", ", Enum.GetNames<T>())}.");

    private static double? Dbl(JsonElement args, string name) =>
        args.ValueKind == JsonValueKind.Object && args.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    private static DateOnly? DateArg(JsonElement args, string name) =>
        Str(args, name) is not { } s ? null
        : DateOnly.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d
        : throw new ValidationException(name, $"{name} must be a date like 2023-01-31.");

    private static List<string>? StrList(JsonElement args, string name) =>
        args.ValueKind == JsonValueKind.Object && args.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array
            ? [.. v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!.Trim()).Where(x => x.Length > 0)]
            : null;

    private static Dictionary<string, double>? Limits(JsonElement args, string name) =>
        args.ValueKind == JsonValueKind.Object && args.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object
            ? v.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.Number).ToDictionary(p => p.Name.Trim(), p => p.Value.GetDouble())
            : null;
}
