namespace PortfolioOptimizer.Domain;

/// <summary>
/// One label dimension of a listed company (AMIR-65): its style, size, momentum, volatility, quality, dividend, cycle or
/// blue-chip label, derived from stored prices and reported figures by <c>StockClassifier</c>. Shared reference data like
/// prices: one row per (company, dimension), replaced by every recomputation. <see cref="Label"/> is null when the stock sits
/// between the groups (e.g. average momentum) or its inputs are missing; <see cref="Explanation"/> always says which.
/// </summary>
public class StockClassification
{
    public int AssetId { get; set; }
    public Asset? Asset { get; set; }
    /// <summary>Dimension key (<c>StockLabelCatalog</c>): Style, Size, Momentum, Volatility, Quality, Dividend, Cycle, BlueChip.</summary>
    public required string Dimension { get; set; }
    /// <summary>The label (e.g. "Value", "Large cap"), or null when none applies.</summary>
    public string? Label { get; set; }
    /// <summary>The measured input: composite score, 12-1 return, volatility, dividend yield or market cap in EUR.</summary>
    public double? Value { get; set; }
    /// <summary>
    /// Percentile rank 0–1 among the market's comparable stocks; for Size the share of the market's capitalization held by
    /// larger companies.
    /// </summary>
    public double? Percentile { get; set; }
    /// <summary>Peer group the stock was ranked in: the ISO country of its listing (its market).</summary>
    public string? PeerGroup { get; set; }
    /// <summary>How many stocks of the peer group had the input.</summary>
    public int PeerCount { get; set; }
    /// <summary>Plain-language reason for the label (or for its absence), with the numbers it used.</summary>
    public required string Explanation { get; set; }
    /// <summary>Date of the newest input (last price or latest reported figure); null when there was none.</summary>
    public DateOnly? AsOf { get; set; }
    public DateTime ComputedAtUtc { get; set; }
    /// <summary>Computed from simulated prices or simulated company figures.</summary>
    public bool IsSimulated { get; set; }
}
