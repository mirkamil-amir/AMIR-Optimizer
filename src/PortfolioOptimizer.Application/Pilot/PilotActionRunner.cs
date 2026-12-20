using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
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
    TradingService trading,
    MarketData.MarketDataService marketData,
    Abstractions.IApplicationDbContext db,
    Abstractions.ICurrentUser user,
    Abstractions.IAuditLog audit,
    TimeProvider clock)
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
            case PilotActionKind.DownloadPrices:
                return await DownloadAsync(Payload<DownloadPricesPayload>(action), ct);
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
        PilotActionKind.DownloadPrices => "Download prices",
        _ => "Confirm",
    };

    /// <summary>
    /// Adds the confirmed new listings to the catalogue (administrators only, checked again now; recorded in the audit log) and
    /// queues Atlas's download for every stock of the card. A listing someone added meanwhile is only downloaded.
    /// </summary>
    private async Task<PilotActionOutcome> DownloadAsync(DownloadPricesPayload p, CancellationToken ct)
    {
        var venues = await AddVenuesAsync(p.NewVenues ?? [], ct);
        var added = new List<string>();
        if (p.NewListings.Count > 0)
        {
            if (!user.IsAdministrator) throw new Common.ForbiddenException("Only administrators can add stocks to Matrix's catalogue.");
            var symbols = p.NewListings.Select(l => l.Symbol).ToList();
            var existing = db.Assets.Where(a => symbols.Contains(a.Symbol)).Select(a => a.Symbol).ToHashSet();
            var now = clock.GetUtcNow().UtcDateTime;
            foreach (var l in p.NewListings.Where(l => !existing.Contains(l.Symbol)))
            {
                db.Assets.Add(new Asset
                {
                    Symbol = l.Symbol, Name = l.Name, Sector = l.Sector, Exchange = l.Exchange, Currency = l.Currency, Country = l.Country, Mic = l.Mic,
                    AssetType = AssetType.Equity, IsEnabled = true, MetadataSource = l.Source, MetadataUpdatedAtUtc = now, CreatedAtUtc = now,
                });
                added.Add(l.Symbol);
            }
            await db.SaveChangesAsync(ct);
            if (added.Count > 0)
                await audit.RecordAsync(AuditActions.CatalogueImported, "Catalogue", null,
                    $"Matrix Pilot, confirmed by the administrator: {added.Count} listing(s) added ({string.Join(", ", added)}).", ct: ct);
        }
        var all = p.Symbols.Concat(p.NewListings.Select(l => l.Symbol)).Distinct().ToList();
        var job = await marketData.EnqueueSyncAsync(new SyncRequest { Symbols = all }, ct);
        return new($"Started downloading prices for {all.Count} stock(s){(added.Count > 0 ? $", {added.Count} of them new to the catalogue" : "")}" +
            $"{(venues.Count > 0 ? $", on {venues.Count} newly added exchange(s) ({string.Join(", ", venues)})" : "")}; it runs in the background.",
            "/market-data", new { jobId = job.Id, stocks = all.Count, addedToCatalogue = added, addedExchanges = venues });
    }

    /// <summary>
    /// Stores the exchanges the card names (AMIR-80, D-90) and registers them at once, so the listings, the sync and the
    /// conversions of their currency work now; an exchange known meanwhile is skipped. Administrators only, audited.
    /// </summary>
    private async Task<List<string>> AddVenuesAsync(List<NewVenue> venues, CancellationToken ct)
    {
        if (venues.Count == 0) return [];
        if (!user.IsAdministrator) throw new Common.ForbiddenException("Only administrators can add exchanges to Matrix.");
        var suffixes = venues.Select(v => v.Suffix).ToList();
        var stored = await db.AddedMarketVenues.Where(v => suffixes.Contains(v.Suffix)).Select(v => v.Suffix).ToListAsync(ct);
        var now = clock.GetUtcNow().UtcDateTime;
        var rows = venues.Where(v => !stored.Contains(v.Suffix) && MarketData.Markets.KnownVenue("X" + v.Suffix) is null)
            .Select(v => new AddedMarketVenue
            {
                Id = Guid.NewGuid(), Suffix = v.Suffix, Country = v.Country, CountryName = v.CountryName, Exchange = v.Exchange, Mic = v.Mic,
                Currency = v.Currency, TimeZoneId = v.TimeZoneId, SessionOpen = v.Open, SessionClose = v.Close, Source = v.Source,
                AddedAtUtc = now, AddedById = user.UserId,
            }).ToList();
        if (rows.Count == 0) return [];
        db.AddedMarketVenues.AddRange(rows);
        await db.SaveChangesAsync(ct);
        MarketData.Markets.Register(rows.Select(MarketData.AddedVenues.ToVenue));
        var names = rows.Select(r => $"{r.Exchange} ({r.Suffix}, {r.Currency})").ToList();
        await audit.RecordAsync(AuditActions.CatalogueImported, "Exchange", null,
            $"Matrix Pilot, confirmed by the administrator: exchange(s) added – {string.Join("; ", names)}.", ct: ct);
        return names;
    }
}
