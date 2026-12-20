using System.Text.Json;
using System.Text.Json.Nodes;
using PortfolioOptimizer.Application.Dtos;
using PortfolioOptimizer.Domain;
using PortfolioOptimizer.Optimization.Backtesting;
using ValidationException = PortfolioOptimizer.Application.Common.ValidationException;

namespace PortfolioOptimizer.Application.Pilot;

/// <summary>
/// Matrix Pilot's search for the best portfolio (AMIR-79, D-89): up to <see cref="MaxVariants"/> Math Optimization variants
/// (stock sets, methods, weight limits) of one portfolio, each run as an unsaved draft and backtested walk-forward on a
/// selection period; they are ranked by the Sharpe ratio after costs there. The winner is then backtested on the following
/// year, which played no part in the choice. The result always says how many variants were tried and that the best of many
/// overstates what to expect. Nothing is stored (D-80); saving is a card the owner confirms.
/// </summary>
public sealed partial class PilotToolbox
{
    public const int MaxVariants = 8;

    private List<PilotTool> BestPortfolioTools() =>
    [
        new("find_best_portfolio", "Find the best portfolio",
            $"Tries up to {MaxVariants} Math Optimization variants of one portfolio – different stock sets (symbols), methods, covariance, " +
            "lookback and weight limits – as unsaved drafts. Each is backtested walk-forward on a selection period (default the three " +
            "years before the last year of prices) and ranked by Sharpe ratio after costs; the winner is then checked on the last year, " +
            "which was not used to choose. Takes up to about two minutes. Report the ranking, the check result next to equal weight, and " +
            "the selection-bias warning it returns.",
            Schema(new
            {
                type = "object", required = new[] { "portfolioId", "variants" }, additionalProperties = false,
                properties = new
                {
                    portfolioId = new { type = "string" },
                    variants = new
                    {
                        type = "array", minItems = 1, maxItems = MaxVariants,
                        items = VariantSchema(),
                    },
                    selectionYears = new { type = "integer", minimum = 1, maximum = 5, description = "Length of the selection period (default 3)." },
                },
            }), PilotToolKind.Analyze, FindBestAsync),
    ];

    private static object VariantSchema()
    {
        // The Math Optimization settings (as run_optimization) plus a short label; the portfolio comes from the call.
        var settings = JsonSerializer.SerializeToNode(MathSettingsSchema(false))!.AsObject();
        var props = settings["properties"]!.AsObject();
        props.Remove("portfolioId");
        props.Remove("fromOptimizationId");
        props["label"] = new JsonObject { ["type"] = "string", ["maxLength"] = 60, ["description"] = "Short name, e.g. 'Min variance, max 10 %'." };
        settings["required"] = new JsonArray("label");
        return settings;
    }

    private sealed record Variant(string Label, OptimizationRunDto? Run, string? Error)
    {
        public BacktestDto? Selection { get; set; }
    }

    private async Task<object> FindBestAsync(JsonElement args, CancellationToken ct)
    {
        var portfolioId = RequireGuid(args, "portfolioId");
        var portfolio = await _portfolios.GetAsync(portfolioId, ct); // owner check first
        if (!args.TryGetProperty("variants", out var list) || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() == 0)
            throw new ValidationException("variants", "Give at least one variant.");
        if (list.GetArrayLength() > MaxVariants) throw new ValidationException("variants", $"At most {MaxVariants} variants.");
        var years = Math.Clamp(Int(args, "selectionYears") ?? 3, 1, 5);

        // 1. Every variant as a draft optimization (same services and validation as run_optimization).
        var variants = new List<Variant>();
        foreach (var v in list.EnumerateArray())
        {
            var label = Str(v, "label")?.Trim() is { Length: > 0 } l ? (l.Length <= 60 ? l : l[..60]) : $"Variant {variants.Count + 1}";
            try
            {
                var merged = JsonNode.Parse(v.GetRawText())!.AsObject();
                merged.Remove("label");
                merged["portfolioId"] = portfolioId.ToString();
                var (_, settings) = await SettingsFromAsync(JsonSerializer.SerializeToElement(merged), ct);
                var run = await _optimizations.RunAsync(portfolioId,
                    new RunOptimizationRequest { Settings = settings, PersistSettings = false, Draft = true, FrontierPoints = 10 }, ct);
                variants.Add(run.Status == OptimizationRunStatus.Succeeded ? new Variant(label, run, null) : new Variant(label, null, run.Message ?? "The optimization failed."));
            }
            catch (Exception ex) when (ex is ValidationException or DomainException or Fx.FxRateUnavailableException or Common.ConflictException)
            {
                variants.Add(new Variant(label, null, ex is ValidationException ve && ve.Errors.Count > 0 ? string.Join(" ", ve.Errors.SelectMany(e => e.Value)) : ex.Message));
            }
        }
        var ran = variants.Where(v => v.Run is not null).ToList();
        if (ran.Count == 0)
            return new { variantsTried = variants.Count, failed = variants.Select(v => new { v.Label, v.Error }), note = "No variant could be optimized." };

        // 2. Periods: the last year of prices is held back for the check; the selection period ends where it starts.
        var lastDate = ran.Min(v => v.Run!.PeriodEnd) ?? Today;
        var checkStart = lastDate.AddYears(-1);
        var selectionStart = checkStart.AddYears(-years);
        var costs = portfolio.Settings.TransactionCostBps;
        foreach (var v in ran)
        {
            try
            {
                v.Selection = await _backtests.CreateFromStrategyAsync(Request(v.Run!.Id, selectionStart, checkStart), ct);
            }
            catch (Exception ex) when (ex is ValidationException or DomainException or Fx.FxRateUnavailableException or Common.ConflictException)
            {
                variants[variants.IndexOf(v)] = v with { Run = null, Error = $"Backtest not possible: {ex.Message}" };
            }
        }
        ran = [.. variants.Where(v => v.Run is not null && v.Selection is not null)];

        // 3. Wait for the selection backtests (the analysis lane runs them one after another), keeping time for the check.
        var until = Deadline - WaitReserve - TimeSpan.FromSeconds(25);
        while (true)
        {
            foreach (var v in ran.Where(v => !Finished(v.Selection!.Status))) v.Selection = await _backtests.GetAsync(v.Selection!.Id, ct);
            if (ran.All(v => Finished(v.Selection!.Status)) || _clock.GetUtcNow() + PollInterval >= until) break;
            await Task.Delay(PollInterval, _clock, ct);
        }

        var ranked = ran.Where(v => v.Selection!.Status == JobStatus.Succeeded && Series(v.Selection, BacktestEngine.Strategy) is not null)
            .OrderByDescending(v => Series(v.Selection!, BacktestEngine.Strategy)!.SharpeRatio.Value ?? double.MinValue)
            .ThenBy(v => -(Series(v.Selection!, BacktestEngine.Strategy)!.MaxDrawdown.Value ?? double.MinValue)).ToList();
        var pending = ran.Where(v => !Finished(v.Selection!.Status)).ToList();
        var failedBacktests = ran.Where(v => Finished(v.Selection!.Status) && !ranked.Contains(v)).ToList();

        // 4. The winner on the held-back year.
        object? check = null;
        if (ranked.Count > 0)
        {
            var winner = ranked[0];
            try
            {
                var queued = await _backtests.CreateFromStrategyAsync(Request(winner.Run!.Id, checkStart, lastDate), ct);
                var done = await WaitAsync(c => _backtests.GetAsync(queued.Id, c), b => Finished(b.Status), TimeSpan.FromSeconds(60), ct);
                check = Finished(done.Status) ? new { backtestId = done.Id, period = new { from = checkStart, to = lastDate }, status = done.Status, result = Figures(done), done.Error }
                    : new { backtestId = done.Id, period = new { from = checkStart, to = lastDate }, status = done.Status, result = default(object), Error = "Still running: read it with get_backtest." };
            }
            catch (Exception ex) when (ex is ValidationException or DomainException or Fx.FxRateUnavailableException or Common.ConflictException)
            {
                check = new { error = ex.Message };
            }
        }

        return new
        {
            variantsTried = variants.Count,
            selectionPeriod = new { from = selectionStart, to = checkStart }, checkPeriod = new { from = checkStart, to = lastDate },
            rebalance = "Quarterly", costBps = costs, currency = portfolio.BaseCurrency,
            ranking = ranked.Select((v, i) => new
            {
                rank = i + 1, v.Label, optimizationId = v.Run!.Id, backtestId = v.Selection!.Id, stocks = v.Run.Symbols.Count,
                held = v.Run.Allocation.Count(a => a.Weight > 0.0001), objective = v.Run.Settings.Objective.ToString(), maxWeight = v.Run.Settings.MaxWeight,
                selection = Figures(v.Selection),
                openInApp = $"/portfolios/{portfolioId}/optimize/{v.Run.Id}",
            }),
            winnerCheck = check,
            stillRunning = pending.Select(v => new { v.Label, optimizationId = v.Run!.Id, backtestId = v.Selection!.Id }),
            failed = variants.Where(v => v.Run is null).Select(v => new { v.Label, v.Error })
                .Concat(failedBacktests.Select(v => new { v.Label, Error = v.Selection!.Error ?? "The backtest failed." })),
            warning = $"{variants.Count} variant(s) were tried and the best was picked by its result on the selection period, so that result " +
                      "overstates what to expect (selection bias). Only the check period was not used for choosing – judge the winner by it, " +
                      "next to equal weight. Hypothetical walk-forward replays on past prices with today's universe (survivorship bias); not a forecast and not advice.",
            next = "All are unsaved drafts (24 h). To keep the winner, prepare save_optimization with its optimizationId; the owner confirms it.",
        };

        CreateStrategyBacktestRequest Request(Guid optimizationId, DateOnly from, DateOnly to)
        {
            var r = new CreateStrategyBacktestRequest
            {
                PortfolioId = portfolioId, Strategy = new StrategyRef { Kind = OptimizationKind.Mathematical, Id = optimizationId },
                StartDate = from, EndDate = to, RebalanceFrequency = RebalanceKind.Quarterly, TransactionCostBps = costs,
            };
            Validate(r);
            return r;
        }
    }

    private static BacktestSeriesMetricsDto? Series(BacktestDto b, string name) => b.Result?.Metrics.FirstOrDefault(m => m.Name == name);

    /// <summary>The strategy next to equal weight (and the benchmark when there is one), after costs.</summary>
    private static object? Figures(BacktestDto b) => b.Result is null ? null : b.Result.Metrics
        .Where(m => m.Name != BacktestEngine.BuyAndHold)
        .Select(m => new
        {
            series = m.Name, totalReturn = Round(m.TotalReturn), annualizedReturn = Round(m.AnnualizedReturn.Value), volatility = Round(m.AnnualizedVolatility.Value),
            sharpe = Round(m.SharpeRatio.Value), maxDrawdown = Round(m.MaxDrawdown.Value), turnover = Round(m.TotalTurnover),
        }).ToList();

    private static double? Round(double? v) => v is { } x ? Math.Round(x, 4) : null;
}
