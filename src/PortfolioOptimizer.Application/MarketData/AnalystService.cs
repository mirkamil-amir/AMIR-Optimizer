using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PortfolioOptimizer.Application.Abstractions;
using PortfolioOptimizer.Application.Common;
using PortfolioOptimizer.Domain;

namespace PortfolioOptimizer.Application.MarketData;

/// <summary>Rating counts of one month (the source's latest).</summary>
public sealed record AnalystRatingsDto(DateOnly Month, int StrongBuy, int Buy, int Hold, int Sell, int StrongSell)
{
    public int Total => StrongBuy + Buy + Hold + Sell + StrongSell;
}

/// <summary>The source's average rating (1 = strong buy … 5 = strong sell), its label and the number of analysts.</summary>
public sealed record AnalystConsensusDto(double? Mean, string? Key, int? AnalystCount);

/// <summary>Price targets in major units of <see cref="Currency"/> (the listing's trading currency).</summary>
public sealed record AnalystTargetsDto(decimal? Mean, decimal? Median, decimal? Low, decimal? High, string? Currency);

public sealed record AnalystRatingChangeDto(
    DateTime GradedAtUtc, string Firm, string? FromGrade, string? ToGrade, string? Action, string? PriceTargetAction,
    decimal? PriceTarget, decimal? PriorPriceTarget, string? Currency);

/// <summary>
/// The analyst data tab of a stock (<c>GET /stocks/{symbol}/analyst</c>, AMIR-59): the latest rating counts, consensus,
/// price targets and the most recent rating changes (<see cref="TotalChanges"/> stored). <see cref="Status"/> as in
/// <see cref="StockFundamentalsDto"/>. Third-party opinion – <see cref="Disclaimer"/> says so wherever it is shown.
/// </summary>
public sealed record StockAnalystDto(
    string Symbol,
    string Status,
    AnalystRatingsDto? Ratings,
    AnalystConsensusDto? Consensus,
    AnalystTargetsDto? Targets,
    IReadOnlyList<AnalystRatingChangeDto> Changes,
    int TotalChanges,
    DateTime? RetrievedAtUtc,
    bool IsSimulated,
    string? Message,
    string Disclaimer);

/// <summary>
/// Analyst data per listing (D-70): read from <see cref="AnalystSnapshot"/> and <see cref="AnalystRatingChange"/>, never
/// waiting for the source – missing or due listings are queued on the company-figure worker
/// (<see cref="IFundamentalsRefreshScheduler"/>), which calls <see cref="RefreshAsync"/>. Refreshed daily (after
/// <see cref="AvailableTtl"/>, the scheduled refresh queues every company), "not found" after 7 days, errors after 15
/// minutes. Only the latest snapshot is kept; rating changes are inserted once and never rewritten. Nothing here feeds an
/// optimization, an ML Optimization or Matrix Pilot.
/// </summary>
public sealed class AnalystService(
    IApplicationDbContext db,
    IEnumerable<IAnalystDataProvider> providers,
    IFundamentalsRefreshScheduler scheduler,
    TimeProvider clock,
    ILogger<AnalystService> logger)
{
    public static readonly TimeSpan AvailableTtl = TimeSpan.FromDays(1);
    public static readonly TimeSpan NotFoundTtl = TimeSpan.FromDays(7);
    public static readonly TimeSpan ErrorRetry = TimeSpan.FromMinutes(15);
    /// <summary>Rating changes returned per request (newest first); the rest stay stored.</summary>
    public const int MaxChanges = 200;
    private static readonly TimeSpan FetchTimeout = TimeSpan.FromSeconds(60);

    public const string Disclaimer =
        "Opinions of third-party analysts as published by the data source – not a recommendation by Matrix and not investment advice. " +
        "Matrix does not use them in any optimization, ML Optimization or Matrix Pilot.";

    private IAnalystDataProvider? Provider => providers.FirstOrDefault(p => p.IsConfigured);

    public async Task<StockAnalystDto> GetAsync(string symbol, CancellationToken ct)
    {
        symbol = Asset.NormalizeSymbol(symbol);
        var asset = await db.Assets.AsNoTracking().Where(a => a.Symbol == symbol)
            .Select(a => new { a.Id, a.AssetType }).SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException("Stock", symbol);
        StockAnalystDto Empty(string status, string message, bool simulated = false) =>
            new(symbol, status, null, null, null, [], 0, null, simulated, message, Disclaimer);
        if (asset.AssetType != AssetType.Equity)
            return Empty("NotApplicable", "Analyst data exist only for individual companies, not for ETFs or indices.");
        var provider = Provider;
        if (provider is null) return Empty("NotConfigured", "Analyst data are unavailable: no source is enabled.");

        var snap = await db.AnalystSnapshots.AsNoTracking().SingleOrDefaultAsync(s => s.AssetId == asset.Id, ct);
        if (snap is null || snap.Source != provider.Name || IsDue(snap)) scheduler.Schedule([asset.Id]);
        if (snap is not null && snap.Source != provider.Name) snap = null;

        if (snap is { RetrievedAtUtc: not null })
        {
            var changes = db.AnalystRatingChanges.AsNoTracking().Where(c => c.AssetId == asset.Id && c.Source == provider.Name);
            var total = await changes.CountAsync(ct);
            var recent = await changes.OrderByDescending(c => c.GradedAtUtc).ThenBy(c => c.Firm).Take(MaxChanges)
                .Select(c => new AnalystRatingChangeDto(c.GradedAtUtc, c.Firm, c.FromGrade, c.ToGrade, c.Action, c.PriceTargetAction,
                    c.PriceTarget, c.PriorPriceTarget, c.Currency))
                .ToListAsync(ct);
            // A consensus label without an average or analyst count is the source's placeholder, not an opinion (AMIR-61).
            var consensus = snap.RecommendationMean is null && snap.AnalystCount is null
                ? null : new AnalystConsensusDto(snap.RecommendationMean, snap.RecommendationKey, snap.AnalystCount);
            var targets = snap.TargetMean is null && snap.TargetLow is null && snap.TargetHigh is null && snap.TargetMedian is null
                ? null : new AnalystTargetsDto(snap.TargetMean, snap.TargetMedian, snap.TargetLow, snap.TargetHigh, snap.TargetCurrency);
            var ratings = Ratings(snap);
            if (ratings is null && consensus is null && targets is null && total == 0)
                return Empty("NotFound", "Analyst data are unavailable: the source has no analyst coverage for this listing.", provider.IsSimulated);
            var message = snap.LastError is not { } err ? null
                : snap.Status == FundamentalsFetchStatus.NotFound
                    ? $"Showing analyst data retrieved on {snap.RetrievedAtUtc:yyyy-MM-dd}; the source no longer reports any for this listing ({err})."
                    : $"Showing analyst data retrieved on {snap.RetrievedAtUtc:yyyy-MM-dd}; the latest refresh failed ({err}).";
            return new StockAnalystDto(symbol, "Available", ratings, consensus, targets, recent, total, snap.RetrievedAtUtc, provider.IsSimulated, message, Disclaimer);
        }
        if (snap is null || scheduler.IsQueued(asset.Id))
            return Empty("Pending", "Analyst data are being retrieved.", provider.IsSimulated);
        return snap.Status == FundamentalsFetchStatus.NotFound
            ? Empty("NotFound", $"Analyst data are unavailable: {snap.LastError ?? "the source has none for this listing."}", provider.IsSimulated)
            : Empty("Error", $"The source of analyst data could not be reached ({snap.LastError ?? "unknown error"}). It will be retried in a few minutes.", provider.IsSimulated);
    }

    /// <summary>Queues every company whose analyst data are missing or due behind page requests (the daily refresh).</summary>
    public async Task<int> ScheduleDueAsync(CancellationToken ct)
    {
        var provider = Provider;
        if (provider is null) return 0;
        var ids = await db.Assets.AsNoTracking().Where(a => a.AssetType == AssetType.Equity).OrderBy(a => a.Symbol).Select(a => a.Id).ToListAsync(ct);
        var snaps = await db.AnalystSnapshots.AsNoTracking()
            .Select(s => new { s.AssetId, s.Source, s.Status, s.AttemptedAtUtc, s.LastError })
            .ToDictionaryAsync(s => s.AssetId, ct);
        var due = ids.Where(id => !snaps.TryGetValue(id, out var s) || s.Source != provider.Name || IsDue(s.Status, s.AttemptedAtUtc, s.LastError)).ToList();
        if (due.Count > 0) scheduler.Schedule(due, background: true);
        return due.Count;
    }

    /// <summary>Fetches one listing's analyst data if missing or due (called by the background worker).</summary>
    public async Task RefreshAsync(int assetId, CancellationToken ct)
    {
        var provider = Provider;
        if (provider is null) return;
        var asset = await db.Assets.AsNoTracking().SingleOrDefaultAsync(a => a.Id == assetId, ct);
        if (asset is null || asset.AssetType != AssetType.Equity) return;
        var snap = await db.AnalystSnapshots.SingleOrDefaultAsync(s => s.AssetId == assetId, ct);
        if (snap is not null && snap.Source == provider.Name && !IsDue(snap)) return;
        if (snap is null)
        {
            snap = new AnalystSnapshot { AssetId = assetId, Source = provider.Name, Status = FundamentalsFetchStatus.Error };
            db.AnalystSnapshots.Add(snap);
        }
        else if (snap.Source != provider.Name)
        {
            Clear(snap);
            snap.Source = provider.Name;
            snap.Status = FundamentalsFetchStatus.Error;
        }
        var now = clock.GetUtcNow().UtcDateTime;
        snap.AttemptedAtUtc = now;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(FetchTimeout);
            var data = await provider.GetAsync(asset.Symbol, timeout.Token);
            if (data.Found)
            {
                Apply(snap, data, now);
                var added = await AddNewChangesAsync(assetId, provider.Name, data, now, ct);
                if (added > 0) logger.LogInformation("Analyst data for {Symbol}: {Added} new rating change(s).", asset.Symbol, added);
            }
            else
            {
                // Earlier data stay and are shown with a note that the source no longer reports any.
                snap.Status = FundamentalsFetchStatus.NotFound;
                snap.LastError = Truncate(data.NotFoundReason ?? "the source has no analyst data for this listing.", 300);
            }
        }
        catch (Exception ex) when (ex is AnalystDataProviderException or HttpRequestException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            var message = ex is OperationCanceledException ? "The source did not answer in time." : ex.Message;
            logger.LogWarning("Analyst data for {Symbol} failed: {Message}", asset.Symbol, message);
            snap.LastError = Truncate(message, 300);
            if (snap.Status != FundamentalsFetchStatus.Available) snap.Status = FundamentalsFetchStatus.Error;
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Replaces the snapshot with the source's latest data. Only one month of rating counts is kept: the latest month with
    /// ratings, labelled with that month. When an answer has none (or only an older month than the stored one), the last
    /// stored counts stay with their month (AMIR-61, owner 2026-12-02).
    /// </summary>
    public static void Apply(AnalystSnapshot snap, ProviderAnalystData data, DateTime now)
    {
        snap.Status = FundamentalsFetchStatus.Available;
        snap.RetrievedAtUtc = now;
        snap.LastError = null;
        if (data.Ratings is { } r)
        {
            var month = new DateOnly(now.Year, now.Month, 1).AddMonths(-r.MonthsAgo);
            if (snap.RatingMonth is not { } stored || month >= stored || snap.StrongBuy is null)
            {
                snap.RatingMonth = month;
                (snap.StrongBuy, snap.Buy, snap.Hold, snap.Sell, snap.StrongSell) = (r.StrongBuy, r.Buy, r.Hold, r.Sell, r.StrongSell);
            }
        }
        snap.RecommendationMean = data.RecommendationMean;
        snap.RecommendationKey = data.RecommendationKey is { } k ? Truncate(k, 24) : null;
        snap.AnalystCount = data.AnalystCount;
        snap.TargetMean = data.TargetMean;
        snap.TargetMedian = data.TargetMedian;
        snap.TargetLow = data.TargetLow;
        snap.TargetHigh = data.TargetHigh;
        snap.TargetCurrency = data.Currency;
    }

    /// <summary>Inserts rating changes not stored yet (by time and firm); stored ones are never rewritten.</summary>
    private async Task<int> AddNewChangesAsync(int assetId, string source, ProviderAnalystData data, DateTime now, CancellationToken ct)
    {
        if (data.Changes.Count == 0) return 0;
        var known = (await db.AnalystRatingChanges.AsNoTracking().Where(c => c.AssetId == assetId && c.Source == source)
                .Select(c => new { c.GradedAtUtc, c.Firm }).ToListAsync(ct))
            .Select(c => (c.GradedAtUtc, c.Firm)).ToHashSet();
        var added = 0;
        foreach (var c in data.Changes)
        {
            var firm = Truncate(c.Firm, 120);
            if (!known.Add((c.GradedAtUtc, firm))) continue; // stored, or a duplicate in the same answer
            db.AnalystRatingChanges.Add(new AnalystRatingChange
            {
                AssetId = assetId, Source = source, GradedAtUtc = c.GradedAtUtc, Firm = firm,
                FromGrade = Cut(c.FromGrade, 40), ToGrade = Cut(c.ToGrade, 40), Action = Cut(c.Action, 16),
                PriceTargetAction = Cut(c.PriceTargetAction, 40), PriceTarget = c.PriceTarget, PriorPriceTarget = c.PriorPriceTarget,
                Currency = data.Currency, FirstSeenAtUtc = now,
            });
            added++;
        }
        return added;
    }

    private static AnalystRatingsDto? Ratings(AnalystSnapshot s) =>
        s.RatingMonth is { } month && s.StrongBuy is { } sb && s.Buy is { } b && s.Hold is { } h && s.Sell is { } se && s.StrongSell is { } ss
            ? new AnalystRatingsDto(month, sb, b, h, se, ss) : null;

    /// <summary>Another source's data are not shown: empties the snapshot (no retrieval yet).</summary>
    private static void Clear(AnalystSnapshot s)
    {
        Apply(s, ProviderAnalystData.None(""), DateTime.MinValue);
        s.RetrievedAtUtc = null;
        s.RatingMonth = null;
        (s.StrongBuy, s.Buy, s.Hold, s.Sell, s.StrongSell) = (null, null, null, null, null);
    }

    private bool IsDue(AnalystSnapshot s) => IsDue(s.Status, s.AttemptedAtUtc, s.LastError);

    private bool IsDue(FundamentalsFetchStatus status, DateTime attemptedAtUtc, string? lastError)
    {
        var age = clock.GetUtcNow().UtcDateTime - attemptedAtUtc;
        if (lastError is not null && status != FundamentalsFetchStatus.NotFound) return age >= ErrorRetry;
        return status switch
        {
            FundamentalsFetchStatus.Available => age >= AvailableTtl,
            FundamentalsFetchStatus.NotFound => age >= NotFoundTtl,
            _ => age >= ErrorRetry,
        };
    }

    private static string? Cut(string? s, int max) => s is null ? null : Truncate(s, max);
    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];
}
