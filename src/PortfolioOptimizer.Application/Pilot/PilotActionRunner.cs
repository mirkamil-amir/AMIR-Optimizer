using System.Globalization;
using System.Text.Json;
using PortfolioOptimizer.Application.Comparisons;
using PortfolioOptimizer.Application.Dtos;
using PortfolioOptimizer.Application.MachineLearning;
using PortfolioOptimizer.Application.Optimization;
using PortfolioOptimizer.Application.Portfolios;
using PortfolioOptimizer.Application.Trading;
using PortfolioOptimizer.Domain;
using ValidationException = PortfolioOptimizer.Application.Common.ValidationException;

namespace PortfolioOptimizer.Application.Pilot;

/// <summary>What a confirmed action did: a sentence for the chat, a link into the app, and the new ids for the model.</summary>
public sealed record PilotActionOutcome(string Text, string? OpenInApp, object Ids);

/// <summary>
/// Runs a Matrix Pilot action the owner confirmed (AMIR-76), as the signed-in owner and through the same services as the app's
/// own buttons – the same ownership checks, validation and rules (an archived portfolio, an expired draft or a changed holding
/// fails here as it would in the app). Simulated trades use the action's id as their idempotency key, so they run once.
/// </summary>
public sealed class PilotActionRunner(
    OptimizationService optimizations,
    MlExperimentService experiments,
    PortfolioService portfolios,
    StrategyComparisonService comparisons,
    TradingService trading)
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static T Payload<T>(PilotAction a) =>
        JsonSerializer.Deserialize<T>(a.PayloadJson, PilotToolbox.ActionJson) ?? throw new InvalidOperationException("Empty action payload.");

    public async Task<PilotActionOutcome> RunAsync(PilotAction action, CancellationToken ct)
    {
        switch (action.Kind)
        {
            case PilotActionKind.SaveOptimization:
            {
                var p = Payload<SaveOptimizationPayload>(action);
                if (p.Kind == OptimizationKind.MachineLearning)
                {
                    var e = await experiments.SaveAsync(p.OptimizationId, ct);
                    return new("Saved the ML Optimization.", $"/portfolios/{p.PortfolioId}/ml-optimize/trace/{e.Summary.Id}", new { experimentId = e.Summary.Id, saved = e.Summary.IsSaved });
                }
                var r = await optimizations.SaveAsync(p.PortfolioId, p.OptimizationId, ct);
                return new("Saved the Math Optimization.", $"/portfolios/{p.PortfolioId}/optimize/trace/{r.Id}", new { optimizationId = r.Id, saved = r.IsSaved });
            }
            case PilotActionKind.CreatePortfolio:
            {
                var portfolio = await portfolios.CreateAsync(Payload<CreatePortfolioPayload>(action).Request, ct);
                return new($"Created the portfolio “{portfolio.Name}”.", $"/portfolios/{portfolio.Id}", new { portfolioId = portfolio.Id });
            }
            case PilotActionKind.CompareOptimizations:
            {
                var c = await comparisons.CreateAsync(Payload<ComparePayload>(action).Request, ct);
                var pid = c.Summary.PortfolioId;
                return new("Started the Arena comparison; it runs in the background.", pid is null ? null : $"/portfolios/{pid}/comparison/{c.Summary.Id}",
                    new { comparisonId = c.Summary.Id, status = c.Summary.Status.ToString() });
            }
            case PilotActionKind.CreateTradeProposal:
            {
                var p = Payload<TradeProposalPayload>(action);
                TradeProposalDto proposal;
                string link;
                if (p.Kind == OptimizationKind.MachineLearning)
                {
                    var e = await experiments.GetAsync(p.OptimizationId, ct);
                    if (e.Summary.PortfolioId != p.PortfolioId) throw new ValidationException("optimizationId", "The ML Optimization no longer belongs to this portfolio.");
                    var weights = (e.LatestPredictions?.Predictions ?? []).Where(x => x.TargetWeight > 0).ToDictionary(x => x.Symbol, x => x.TargetWeight);
                    if (weights.Count == 0) throw new ValidationException("optimizationId", "The ML Optimization has no target weights.");
                    proposal = await trading.RebalancePreviewAsync(p.PortfolioId, new RebalancePreviewRequest { TargetWeights = weights }, ct);
                    link = $"/portfolios/{p.PortfolioId}/ml-optimize/{p.OptimizationId}/trade";
                }
                else
                {
                    proposal = await trading.CreateFromRunAsync(p.OptimizationId, ct);
                    link = $"/portfolios/{p.PortfolioId}/optimize/{p.OptimizationId}/trade";
                }
                var orders = proposal.Lines.Count(l => l.Action is ProposalAction.Buy or ProposalAction.Sell && l.OrderQuantity != 0);
                return new($"Created a trade proposal with {orders} order(s); nothing was traded.", link,
                    new { proposalId = proposal.Id, orders, totalBuys = proposal.TotalBuys, totalSells = proposal.TotalSells, estimatedCosts = proposal.EstimatedCosts });
            }
            case PilotActionKind.ExecuteTrades:
            {
                var p = Payload<ExecuteTradesPayload>(action);
                var result = await trading.ExecuteAsync(p.PortfolioId, new ExecutePaperTradesRequest { ProposalId = p.ProposalId, Confirm = true }, $"pilot-{action.Id}", ct);
                return new($"Executed the simulated trades (fees {result.TotalFees.ToString("N2", Inv)}, cash after {result.CashAfter.ToString("N2", Inv)}).",
                    $"/portfolios/{p.PortfolioId}/transactions", new { batchId = result.BatchId, result.TotalFees, result.CashAfter });
            }
            default:
                throw new InvalidOperationException($"Unknown action kind {action.Kind}.");
        }
    }

    public static string ConfirmLabel(PilotActionKind kind) => kind switch
    {
        PilotActionKind.SaveOptimization => "Save optimization",
        PilotActionKind.CreatePortfolio => "Create portfolio",
        PilotActionKind.CompareOptimizations => "Start comparison",
        PilotActionKind.CreateTradeProposal => "Create trade proposal",
        PilotActionKind.ExecuteTrades => "Execute simulated trades",
        _ => "Confirm",
    };
}
