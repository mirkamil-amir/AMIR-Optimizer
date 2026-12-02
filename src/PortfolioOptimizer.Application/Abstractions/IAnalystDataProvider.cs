namespace PortfolioOptimizer.Application.Abstractions;

/// <summary>
/// Rating counts of one month: <paramref name="MonthsAgo"/> 0 is the current month, 1 the month before (the latest month
/// with ratings when the current one has none, AMIR-61).
/// </summary>
public sealed record ProviderRatingCounts(int StrongBuy, int Buy, int Hold, int Sell, int StrongSell, int MonthsAgo = 0)
{
    public int Total => StrongBuy + Buy + Hold + Sell + StrongSell;
}

/// <summary>One rating change by a named firm; price targets in major units of the listing's currency.</summary>
public sealed record ProviderRatingChange(
    DateTime GradedAtUtc, string Firm, string? FromGrade, string? ToGrade, string? Action, string? PriceTargetAction,
    decimal? PriceTarget, decimal? PriorPriceTarget);

/// <summary>
/// The analyst data of one listing as published by the source, or the reason there are none. Price targets are in major
/// units of <see cref="Currency"/> (pence converted to pounds).
/// </summary>
public sealed record ProviderAnalystData(
    bool Found,
    ProviderRatingCounts? Ratings,
    double? RecommendationMean,
    string? RecommendationKey,
    int? AnalystCount,
    decimal? TargetMean,
    decimal? TargetMedian,
    decimal? TargetLow,
    decimal? TargetHigh,
    string? Currency,
    IReadOnlyList<ProviderRatingChange> Changes,
    string? NotFoundReason = null)
{
    public static ProviderAnalystData None(string reason) => new(false, null, null, null, null, null, null, null, null, null, [], reason);
}

/// <summary>
/// Analyst ratings, consensus and price targets per listing (AMIR-59, D-70). Third-party opinion shown on the stock page
/// only. Implementations throw <see cref="AnalystDataProviderException"/> for transport errors, rate limits and malformed responses.
/// </summary>
public interface IAnalystDataProvider
{
    string Name { get; }
    /// <summary>Display name of the source (shown to administrators only, D-30).</summary>
    string SourceName { get; }
    bool IsConfigured { get; }
    bool IsSimulated { get; }
    Task<ProviderAnalystData> GetAsync(string symbol, CancellationToken ct);
}

public sealed class AnalystDataProviderException(string provider, string message, bool isRateLimit = false, Exception? inner = null)
    : Exception($"{provider}: {message}", inner)
{
    public bool IsRateLimit { get; } = isRateLimit;
}
