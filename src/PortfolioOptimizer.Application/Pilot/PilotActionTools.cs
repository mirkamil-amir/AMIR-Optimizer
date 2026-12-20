using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using PortfolioOptimizer.Application.Common;
using PortfolioOptimizer.Application.Dtos;
using PortfolioOptimizer.Domain;
using ValidationException = PortfolioOptimizer.Application.Common.ValidationException;

namespace PortfolioOptimizer.Application.Pilot;

// What runs when the owner confirms (PilotActionRunner): ids and requests only, checked again at that moment.
internal sealed record SaveOptimizationPayload(Guid PortfolioId, Guid OptimizationId, OptimizationKind Kind);
internal sealed record CreatePortfolioPayload(CreatePortfolioRequest Request);
internal sealed record ComparePayload(CreateStrategyComparisonRequest Request);
internal sealed record TradeProposalPayload(Guid PortfolioId, Guid OptimizationId, OptimizationKind Kind);
internal sealed record ExecuteTradesPayload(Guid PortfolioId, Guid ProposalId);

/// <summary>
/// Matrix Pilot's Act tools (AMIR-76, D-88): each checks what the model asks for and stores a <see cref="PilotAction"/> that
/// waits for the owner – nothing is saved, created or traded here. The card the owner sees (title, facts, orders) is written
/// by Matrix from stored data. The owner confirms or declines in the chat with a request of their own; the model has no tool
/// for that. Then <see cref="PilotActionRunner"/> runs it once through the app's own services.
/// </summary>
public sealed partial class PilotToolbox
{
    /// <summary>The conversation the current answer belongs to (actions are shown in it).</summary>
    public Guid ConversationId { get; set; }

    /// <summary>The tool call being run (its prepared action is shown under it).</summary>
    public string CurrentToolCallId { get; set; } = "";

    /// <summary>How long a prepared action can be confirmed – as long as Pilot's drafts are kept (D-80).</summary>
    public static readonly TimeSpan ActionLifetime = TimeSpan.FromHours(24);

    internal static readonly JsonSerializerOptions ActionJson = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private const string AwaitingNote =
        "Nothing has happened yet. The owner sees a card with a confirm button and Decline under this message and in the " +
        "\"Waiting for you\" list above the message box; only they can confirm it – you cannot, and their words in the chat do not " +
        "count as a confirmation. Say briefly what it will do and that it waits for their click. If this replaced an earlier card " +
        "(replacedEarlierCards), say so. You will see what they decided in a note from Matrix.";

    private static object OptimizationRef => new
    {
        type = "object", required = new[] { "optimizationId", "kind" }, additionalProperties = false,
        properties = new { optimizationId = new { type = "string" }, kind = new { type = "string", @enum = new[] { "math", "ml" } } },
    };

    private List<PilotTool> ActionTools() =>
    [
        new("save_optimization", "Prepare: save an optimization",
            "Prepares saving an unsaved Math or ML Optimization draft (with its finished backtests) into its portfolio. Runs only after the owner confirms it.",
            Schema(OptimizationRef), PilotToolKind.Act, PrepareSaveAsync),
        new("create_portfolio", "Prepare: create a portfolio",
            "Prepares a new paper portfolio: name, currency, starting cash (simulated) and optionally its stock universe (exact symbols). Runs only after the owner confirms it.",
            Schema(new
            {
                type = "object", required = new[] { "name" }, additionalProperties = false,
                properties = new
                {
                    name = new { type = "string", maxLength = 100 },
                    baseCurrency = new { type = "string", description = "ISO code, e.g. USD or EUR (default USD)." },
                    initialInvestment = new { type = "number", minimum = 100, description = "Simulated starting cash (default 100000)." },
                    symbols = new { type = "array", items = new { type = "string" }, description = "The universe (exact symbols); omit for the app's default." },
                },
            }), PilotToolKind.Act, PrepareCreatePortfolioAsync),
        new("compare_optimizations", "Prepare: an Arena comparison",
            "Prepares an Arena comparison of two SAVED optimizations of one portfolio on the shared evaluation engine (stored, runs in the background). Default period: out-of-sample for ML, else three years. Runs only after the owner confirms it.",
            Schema(new
            {
                type = "object", required = new[] { "portfolioId", "a", "b" }, additionalProperties = false,
                properties = new
                {
                    portfolioId = new { type = "string" }, a = OptimizationRef, b = OptimizationRef,
                    startDate = new { type = "string", description = "YYYY-MM-DD" }, endDate = new { type = "string", description = "YYYY-MM-DD" },
                },
            }), PilotToolKind.Act, PrepareCompareAsync),
        new("create_trade_proposal", "Prepare: a trade proposal",
            "Prepares a trade proposal from a SAVED optimization: whole-share orders towards its weights at the latest stored prices. Creating it trades nothing; executing it is a separate action. Runs only after the owner confirms it.",
            Schema(OptimizationRef), PilotToolKind.Act, PrepareTradeProposalAsync),
        new("execute_trades", "Prepare: execute simulated trades",
            "Prepares executing a pending trade proposal as simulated paper trades (holdings and cash change; no real orders). The owner sees every order before confirming.",
            Schema(new
            {
                type = "object", required = new[] { "proposalId" }, additionalProperties = false,
                properties = new { proposalId = new { type = "string" } },
            }), PilotToolKind.Act, PrepareExecuteAsync),
        new("get_comparison", "Read an Arena comparison",
            "An Arena comparison by id: status, period, each strategy's performance, whether the comparison is fair, warnings.",
            Schema(new
            {
                type = "object", required = new[] { "comparisonId" }, additionalProperties = false,
                properties = new { comparisonId = new { type = "string" } },
            }), PilotToolKind.Read, GetComparisonAsync),
    ];

    // ------------------------------------------------------------------ prepare

    private async Task<object> PrepareSaveAsync(JsonElement args, CancellationToken ct)
    {
        var id = RequireGuid(args, "optimizationId");
        if (Str(args, "kind") == "ml")
        {
            var e = await _experiments.GetAsync(id, ct);
            var s = e.Summary;
            if (s.IsSaved) throw new ValidationException("optimizationId", "This ML Optimization is already saved.");
            if (s.Status != JobStatus.Succeeded) throw new ValidationException("optimizationId", "Only a finished ML Optimization can be saved.");
            if (s.PortfolioId is not { } pid) throw new ValidationException("optimizationId", "This ML Optimization belongs to no portfolio.");
            var p = await ActivePortfolioAsync(pid, ct);
            return await PrepareAsync(PilotActionKind.SaveOptimization, $"Save the ML Optimization “{s.Name}” of “{p.Name}”",
                new SaveOptimizationPayload(pid, id, OptimizationKind.MachineLearning),
                [
                    new("Portfolio", p.Name), new("Model", $"{s.ModelFamily} · target {s.Target} · {s.HorizonDays}-day horizon"),
                    new("Holds", $"top {s.TopK} of {s.UniverseSize} stocks ({s.Weighting})"),
                    new("Out-of-sample rank correlation", s.TestRankCorrelation is { } rc ? rc.ToString("0.000", Inv) : "not available"),
                ], [], "Stores the ML Optimization with its model and finished backtests; until then it is a draft kept for 24 hours.", ct);
        }
        var r = await _optimizations.GetAsync(id, ct);
        if (r.IsSaved) throw new ValidationException("optimizationId", "This Math Optimization is already saved.");
        if (r.Status != OptimizationRunStatus.Succeeded) throw new ValidationException("optimizationId", "Only a successful Math Optimization can be saved.");
        var portfolio = await ActivePortfolioAsync(r.PortfolioId, ct);
        return await PrepareAsync(PilotActionKind.SaveOptimization, $"Save the Math Optimization “{Spaced(r.Objective)}” of “{portfolio.Name}”",
            new SaveOptimizationPayload(r.PortfolioId, id, OptimizationKind.Mathematical),
            [
                new("Portfolio", portfolio.Name), new("Method", $"{Spaced(r.Objective)} · {r.Settings.CovarianceMethod} covariance · {r.Settings.LookbackDays}-day lookback"),
                new("Stocks held", r.Allocation.Count(a => a.Weight > 0.0001).ToString(Inv)),
                new("Estimates (in-sample, annualized)", $"return {Pct(r.ExpectedReturn)} · volatility {Pct(r.Volatility)} · Sharpe {Num(r.SharpeRatio)} ({r.Currency})"),
                new("Price window", $"{r.PeriodStart:yyyy-MM-dd} to {r.PeriodEnd:yyyy-MM-dd}"),
            ], [], "Stores the optimization with its finished backtests. The portfolio's settings stay as they are; nothing is traded.", ct);
    }

    private async Task<object> PrepareCreatePortfolioAsync(JsonElement args, CancellationToken ct)
    {
        var asked = StrList(args, "symbols")?.Select(Asset.NormalizeSymbol).Distinct().ToList() ?? [];
        // Symbols Matrix does not know are left out and shown on the card (AMIR-78) – the owner sees exactly what they confirm.
        var known = asked.Count == 0 ? []
            : await _db.Assets.AsNoTracking().Where(a => asked.Contains(a.Symbol)).Select(a => new { a.Id, a.Symbol, a.Name }).ToListAsync(ct);
        var leftOut = asked.Except(known.Select(k => k.Symbol)).ToList();
        if (asked.Count > 0 && known.Count == 0)
            throw new ValidationException("symbols", $"None of these symbols is in Matrix's catalogue: {string.Join(", ", leftOut)}. Use symbols from search_instruments.");
        var universe = asked.Where(s => !leftOut.Contains(s)).ToList();
        var request = new CreatePortfolioRequest
        {
            Name = RequireStr(args, "name").Trim(),
            BaseCurrency = (Str(args, "baseCurrency") ?? "USD").Trim().ToUpperInvariant(),
            InitialInvestment = (decimal)(Dbl(args, "initialInvestment") ?? 100_000),
            Universe = universe.Count > 0 ? universe : null,
        };
        Validate(request);
        var names = universe.Select(s => known.First(k => k.Symbol == s)).Select(k => $"{k.Name} ({k.Symbol})").ToList();
        var cash = $"{request.InitialInvestment.ToString("N0", Inv)} {request.BaseCurrency}";
        List<PilotActionFactDto> facts =
        [
            new("Name", request.Name), new("Currency", request.BaseCurrency), new("Starting cash (simulated)", cash),
            new("Universe", names.Count == 0 ? "the app's default" : $"{names.Count} stocks: {string.Join(", ", names)}"),
        ];
        if (leftOut.Count > 0) facts.Add(new("Left out (not in Matrix)", string.Join(", ", leftOut)));
        // Stored history from Matrix's price coverage, not the model's memory: an optimization leaves these out (AMIR-78).
        var ids = known.Select(k => k.Id).ToList();
        var days = await _db.PriceCoverage.AsNoTracking().Where(c => ids.Contains(c.AssetId))
            .GroupBy(c => c.AssetId).Select(g => new { g.Key, Days = g.Max(c => c.Observations) }).ToDictionaryAsync(x => x.Key, x => x.Days, ct);
        var shortHistory = known.Where(k => universe.Contains(k.Symbol)).Select(k => (k.Name, k.Symbol, Days: days.GetValueOrDefault(k.Id)))
            .Where(x => x.Days < ShortHistoryDays).OrderBy(x => x.Days).Select(x => $"{x.Name} ({x.Symbol}) {x.Days} days").ToList();
        if (shortHistory.Count > 0) facts.Add(new($"Short history (under {ShortHistoryDays} days of prices)", string.Join(", ", shortHistory)));
        var result = await PrepareAsync(PilotActionKind.CreatePortfolio, $"Create the portfolio “{request.Name}” in {request.BaseCurrency} with {cash} simulated cash",
            new CreatePortfolioPayload(request), facts, [], "Paper money only. Nothing is bought: the portfolio starts as cash.", ct);
        return leftOut.Count == 0 && shortHistory.Count == 0 ? result : new
        {
            prepared = result, stocks = universe.Count, leftOut = leftOut.Count > 0 ? leftOut : null,
            shortHistory = shortHistory.Count > 0 ? shortHistory : null,
            note = "From Matrix, shown on the card: leftOut = not in the catalogue, left out; shortHistory = the only chosen stocks with under " +
                   $"{ShortHistoryDays} days of prices. Report exactly these.",
        };
    }

    private async Task<object> PrepareCompareAsync(JsonElement args, CancellationToken ct)
    {
        var portfolioId = RequireGuid(args, "portfolioId");
        var p = await ActivePortfolioAsync(portfolioId, ct);
        StrategyRef Ref(string name)
        {
            var o = args.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object ? v : throw new ValidationException(name, $"{name} is required.");
            return new StrategyRef { Id = RequireGuid(o, "optimizationId"), Kind = Str(o, "kind") == "ml" ? OptimizationKind.MachineLearning : OptimizationKind.Mathematical };
        }
        var a = Ref("a");
        var b = Ref("b");
        if (a.Id == b.Id) throw new ValidationException("b", "Choose two different optimizations.");
        // Saved ones only, like the Arena (an unsaved draft → not found).
        var sa = await _strategies.SnapshotAsync(portfolioId, a, ct);
        var sb = await _strategies.SnapshotAsync(portfolioId, b, ct);
        var request = new CreateStrategyComparisonRequest
        {
            Name = $"{sa.Label} vs {sb.Label}" is { Length: <= 100 } n ? n : $"{sa.Label} vs {sb.Label}"[..99] + "…",
            PortfolioId = portfolioId, StrategyA = a, StrategyB = b,
            StartDate = DateArg(args, "startDate"), EndDate = DateArg(args, "endDate"),
            BenchmarkSymbol = p.Settings.BenchmarkSymbol, TransactionCostBps = p.Settings.TransactionCostBps,
        };
        Validate(request);
        var period = request.StartDate is null && request.EndDate is null ? "default: out-of-sample for ML strategies, else the last three years"
            : $"{request.StartDate?.ToString("yyyy-MM-dd", Inv) ?? "default start"} to {request.EndDate?.ToString("yyyy-MM-dd", Inv) ?? "today"}";
        return await PrepareAsync(PilotActionKind.CompareOptimizations, $"Compare “{sa.Label}” and “{sb.Label}” in the Arena of “{p.Name}”",
            new ComparePayload(request),
            [
                new("Portfolio", p.Name), new("Strategy A", sa.Label), new("Strategy B", sb.Label), new("Period", period),
                new("Benchmark", request.BenchmarkSymbol), new("Costs", $"{request.TransactionCostBps.ToString("0.#", Inv)} bps per trade"),
            ], [], "Stores the comparison and runs it in the background; past results do not predict future results.", ct);
    }

    private async Task<object> PrepareTradeProposalAsync(JsonElement args, CancellationToken ct)
    {
        var id = RequireGuid(args, "optimizationId");
        Guid portfolioId;
        string label;
        OptimizationKind kind;
        if (Str(args, "kind") == "ml")
        {
            var e = await _experiments.GetAsync(id, ct);
            if (!e.Summary.IsSaved) throw new ValidationException("optimizationId", "Save the ML Optimization first (save_optimization): trades come from saved optimizations only.");
            if (e.Summary.PortfolioId is not { } pid) throw new ValidationException("optimizationId", "This ML Optimization belongs to no portfolio.");
            if (e.LatestPredictions?.Predictions.Any(x => x.TargetWeight > 0) != true) throw new ValidationException("optimizationId", "This ML Optimization has no target weights.");
            (portfolioId, label, kind) = (pid, $"ML: {e.Summary.Name}", OptimizationKind.MachineLearning);
        }
        else
        {
            var r = await _optimizations.GetAsync(id, ct);
            if (!r.IsSaved) throw new ValidationException("optimizationId", "Save the Math Optimization first (save_optimization): trades come from saved optimizations only.");
            if (r.Status != OptimizationRunStatus.Succeeded) throw new ValidationException("optimizationId", "Only a successful optimization has weights to trade.");
            (portfolioId, label, kind) = (r.PortfolioId, $"Math: {Spaced(r.Objective)} · {r.CreatedAtUtc:yyyy-MM-dd HH:mm}", OptimizationKind.Mathematical);
        }
        var p = await ActivePortfolioAsync(portfolioId, ct);
        return await PrepareAsync(PilotActionKind.CreateTradeProposal, $"Create a trade proposal for “{p.Name}” from “{label}”",
            new TradeProposalPayload(portfolioId, id, kind),
            [new("Portfolio", p.Name), new("Optimization", label), new("Prices", "the latest stored prices, after costs")], [],
            "Calculates whole-share orders; nothing is traded. Executing them is a separate action you confirm again.", ct);
    }

    private async Task<object> PrepareExecuteAsync(JsonElement args, CancellationToken ct)
    {
        var proposal = await _trading.GetProposalAsync(RequireGuid(args, "proposalId"), ct);
        if (proposal.Status != ProposalStatus.Pending)
            throw new ValidationException("proposalId", $"The proposal is {proposal.Status.ToString().ToLowerInvariant()}; create a new one (create_trade_proposal).");
        var p = await ActivePortfolioAsync(proposal.PortfolioId, ct);
        var orders = proposal.Lines.Where(l => l.Action is ProposalAction.Buy or ProposalAction.Sell && l.OrderQuantity != 0).ToList();
        if (orders.Count == 0) throw new ValidationException("proposalId", "The proposal has no orders to execute.");
        var cur = p.BaseCurrency;
        string Money(decimal v) => $"{v.ToString("N2", Inv)} {cur}";
        var noPrice = proposal.Lines.Count(l => l.Action == ProposalAction.NoPrice);
        return await PrepareAsync(PilotActionKind.ExecuteTrades, $"Execute {orders.Count} simulated order(s) in “{p.Name}”",
            new ExecuteTradesPayload(proposal.PortfolioId, proposal.Id),
            [
                new("Portfolio", p.Name), new("Proposal", $"created {proposal.CreatedAtUtc:yyyy-MM-dd HH:mm} UTC"),
                new("Buys", Money(proposal.TotalBuys)), new("Sells", Money(proposal.TotalSells)), new("Estimated costs", Money(proposal.EstimatedCosts)),
                new("Cash", $"{Money(proposal.CashBefore)} now → about {Money(proposal.EstimatedCashAfter)} after"),
            ],
            [.. orders.Select(l => new PilotOrderDto(l.Action.ToString(), l.Symbol, l.CompanyName, Math.Abs(l.OrderQuantity), l.Price, l.Currency, l.PriceDate,
                Math.Abs(l.EstimatedTradeValue), l.EstimatedCost, cur))],
            "Simulated paper trades, no real orders. They fill at the latest stored prices when you confirm (the estimates above may differ). " +
            "Holdings and cash change; a correction is a reversing entry." + (noPrice > 0 ? $" {noPrice} stock(s) have no price and are left out." : ""), ct);
    }

    private async Task<object> GetComparisonAsync(JsonElement args, CancellationToken ct)
    {
        var id = RequireGuid(args, "comparisonId");
        var c = await WaitAsync(cc => _comparisons.GetAsync(id, cc), x => Finished(x.Summary.Status), TimeSpan.FromSeconds(20), ct);
        return new
        {
            comparisonId = c.Summary.Id, c.Summary.Name, c.Summary.Status, progress = c.Summary.ProgressPercent, c.Summary.Error,
            period = new { start = c.Summary.EvaluationStart, end = c.Summary.EvaluationEnd }, c.Currency, benchmark = c.BenchmarkSymbol, c.Summary.UsesSimulatedData,
            openInApp = c.Summary.PortfolioId is { } pid ? $"/portfolios/{pid}/comparison/{c.Summary.Id}" : null,
            fair = c.Result?.Fairness,
            strategies = c.Result?.Strategies.Select(s => new { s.Name, s.Kind, s.Performance }),
            rankingBySharpe = c.Result?.RankingBySharpe, warnings = c.Warnings.Concat(c.Result?.Warnings ?? []), c.Disclaimer,
            note = "Hypothetical replay on past prices; past results do not predict future results.",
        };
    }

    // ------------------------------------------------------------------ helpers

    private async Task<PortfolioDto> ActivePortfolioAsync(Guid id, CancellationToken ct)
    {
        var p = await _portfolios.GetAsync(id, ct);
        return p.Status == "Active" ? p : throw new ValidationException("portfolioId", $"“{p.Name}” is archived and read-only.");
    }

    /// <summary>Stores the action as pending and tells the model that it waits for the owner.</summary>
    private async Task<object> PrepareAsync(PilotActionKind kind, string title, object payload, List<PilotActionFactDto> facts,
        List<PilotOrderDto> orders, string note, CancellationToken ct)
    {
        if (ConversationId == Guid.Empty) throw new InvalidOperationException("An action needs its conversation.");
        var now = _clock.GetUtcNow().UtcDateTime;
        var action = new PilotAction
        {
            Id = Guid.NewGuid(), OwnerId = _user.RequireUserId(), ConversationId = ConversationId, ToolCallId = CurrentToolCallId,
            Kind = kind, Title = title.Length <= 300 ? title : title[..299] + "…",
            DetailsJson = JsonSerializer.Serialize(new PilotActionDetailsDto(facts, orders, note), ActionJson),
            PayloadJson = JsonSerializer.Serialize(payload, payload.GetType(), ActionJson),
            Status = PilotActionStatus.Pending, CreatedAtUtc = now, ExpiresAtUtc = now + ActionLifetime,
        };
        _db.PilotActions.Add(action);

        // A newer card for the same thing replaces the waiting one (AMIR-78), so a refined request cannot be confirmed twice.
        var subject = SubjectOf(kind, action.PayloadJson);
        var waiting = await _db.PilotActions.Where(a => a.ConversationId == ConversationId && a.Kind == kind && a.Status == PilotActionStatus.Pending)
            .Select(a => new { a.Id, a.PayloadJson }).ToListAsync(ct);
        var replaced = waiting.Where(a => SubjectOf(kind, a.PayloadJson) == subject).Select(a => a.Id).ToList();
        await _db.SaveChangesAsync(ct);
        if (replaced.Count > 0)
            await _db.PilotActions.Where(a => replaced.Contains(a.Id) && a.Status == PilotActionStatus.Pending)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.Status, PilotActionStatus.Superseded).SetProperty(a => a.DecidedAtUtc, now), ct);
        return new
        {
            actionId = action.Id, status = "awaitingConfirmation", title = action.Title,
            replacedEarlierCards = replaced.Count > 0 ? replaced.Count : (int?)null, note = AwaitingNote,
        };
    }

    /// <summary>What an action is about – the same subject in a newer card replaces the waiting one.</summary>
    internal static string SubjectOf(PilotActionKind kind, string payloadJson)
    {
        T P<T>() => JsonSerializer.Deserialize<T>(payloadJson, ActionJson)!;
        return kind switch
        {
            PilotActionKind.SaveOptimization => P<SaveOptimizationPayload>().OptimizationId.ToString(),
            PilotActionKind.CreatePortfolio => P<CreatePortfolioPayload>().Request.Name.Trim().ToUpperInvariant(),
            PilotActionKind.CompareOptimizations => P<ComparePayload>().Request is var r
                ? $"{r.PortfolioId}:{string.Join(":", new[] { r.StrategyA.Id, r.StrategyB.Id }.Order())}" : "",
            PilotActionKind.CreateTradeProposal => P<TradeProposalPayload>().OptimizationId.ToString(),
            PilotActionKind.ExecuteTrades => P<ExecuteTradesPayload>().ProposalId.ToString(),
            PilotActionKind.DownloadPrices => P<DownloadPricesPayload>() is var d ? string.Join(",", d.Symbols.Concat(d.NewListings.Select(l => l.Symbol)).Order()) : "",
            _ => payloadJson,
        };
    }

    private static string Spaced<T>(T value) where T : struct, Enum =>
        string.Concat(value.ToString().Select((ch, i) => i > 0 && char.IsUpper(ch) ? " " + char.ToLowerInvariant(ch) : ch.ToString()));

    private static string Pct(double? v) => v is { } x ? (x * 100).ToString("0.0", Inv) + " %" : "n/a";
    private static string Num(double? v) => v is { } x ? x.ToString("0.00", Inv) : "n/a";
}
