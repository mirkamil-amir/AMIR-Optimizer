namespace PortfolioOptimizer.Domain;

/// <summary>
/// The latest analyst data of a listing as published by the source (AMIR-59, D-70): third-party opinion, never a Matrix
/// recommendation, and never an input of an optimization, an ML Optimization or Matrix Pilot. One row per listing, replaced
/// by each daily refresh – only the latest rating counts are kept (owner, 2026-12-02); the rating changes are events and
/// kept in <see cref="AnalystRatingChange"/>. Also the fetch state (status, attempt, error) that drives the refresh.
/// </summary>
public class AnalystSnapshot
{
    public int AssetId { get; set; }
    public Asset? Asset { get; set; }
    /// <summary>Provider name (e.g. "Yahoo", "MockAnalyst"); data of different sources are never mixed.</summary>
    public required string Source { get; set; }
    public FundamentalsFetchStatus Status { get; set; }
    public DateTime AttemptedAtUtc { get; set; }
    /// <summary>When the stored data were retrieved (set once a fetch succeeded).</summary>
    public DateTime? RetrievedAtUtc { get; set; }
    public string? LastError { get; set; }

    /// <summary>Month the rating counts belong to (the source's current month at retrieval); null when none are reported.</summary>
    public DateOnly? RatingMonth { get; set; }
    public int? StrongBuy { get; set; }
    public int? Buy { get; set; }
    public int? Hold { get; set; }
    public int? Sell { get; set; }
    public int? StrongSell { get; set; }

    /// <summary>The source's average rating, 1 = strong buy … 5 = strong sell.</summary>
    public double? RecommendationMean { get; set; }
    /// <summary>The source's label of that average, e.g. "buy", "hold", "underperform".</summary>
    public string? RecommendationKey { get; set; }
    /// <summary>Analysts behind the consensus and the price targets.</summary>
    public int? AnalystCount { get; set; }

    /// <summary>Price targets in ISO major units of <see cref="TargetCurrency"/> (the listing's trading currency; pence → pounds).</summary>
    public decimal? TargetMean { get; set; }
    public decimal? TargetMedian { get; set; }
    public decimal? TargetLow { get; set; }
    public decimal? TargetHigh { get; set; }
    public string? TargetCurrency { get; set; }
}

/// <summary>
/// One rating change by a named firm as published by the source (upgrade, downgrade, initiation, …). Events are never
/// rewritten: a refresh inserts only changes not stored yet (unique per listing, source, time and firm).
/// </summary>
public class AnalystRatingChange
{
    public long Id { get; set; }
    public int AssetId { get; set; }
    public Asset? Asset { get; set; }
    public required string Source { get; set; }
    public DateTime GradedAtUtc { get; set; }
    public required string Firm { get; set; }
    public string? FromGrade { get; set; }
    public string? ToGrade { get; set; }
    /// <summary>The source's code: up, down, main (maintained), init (initiated), reit (reiterated).</summary>
    public string? Action { get; set; }
    /// <summary>The source's wording, e.g. "Raises", "Lowers", "Maintains", "Announces".</summary>
    public string? PriceTargetAction { get; set; }
    /// <summary>Price target after the change, in <see cref="Currency"/> (major units); null when none was given.</summary>
    public decimal? PriceTarget { get; set; }
    public decimal? PriorPriceTarget { get; set; }
    public string? Currency { get; set; }
    public DateTime FirstSeenAtUtc { get; set; }
}
