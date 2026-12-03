using Microsoft.EntityFrameworkCore;
using PortfolioOptimizer.Application.Abstractions;
using PortfolioOptimizer.Application.MarketData;

namespace PortfolioOptimizer.Application.Optimization;

/// <summary>
/// The groups of the stocks of an optimization (AMIR-66): sector, market (<c>Asset.Country</c>), trading currency and –
/// when <see cref="LabelsIncluded"/> – today's stock label per dimension. Group limits of the settings refer to them.
/// </summary>
public sealed record AssetGroups(
    IReadOnlyDictionary<string, string> Sectors,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Groups,
    bool LabelsIncluded)
{
    public const string Country = "Country";
    public const string Currency = "Currency";

    /// <summary>
    /// Loads the groups of <paramref name="symbols"/> in two queries. Labels describe the current figures, so a
    /// simulation over past dates loads them with <paramref name="withLabels"/> = false (they would look ahead).
    /// </summary>
    public static async Task<AssetGroups> LoadAsync(IApplicationDbContext db, IReadOnlyCollection<string> symbols, bool withLabels, CancellationToken ct)
    {
        var list = symbols.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var assets = await db.Assets.AsNoTracking().Where(a => list.Contains(a.Symbol))
            .Select(a => new { a.Id, a.Symbol, a.Sector, a.Country, a.Currency }).ToListAsync(ct);
        var sectors = assets.Where(a => a.Sector is not null).ToDictionary(a => a.Symbol, a => a.Sector!, StringComparer.OrdinalIgnoreCase);
        var groups = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.OrdinalIgnoreCase)
        {
            [Country] = assets.Where(a => a.Country is not null).ToDictionary(a => a.Symbol, a => a.Country!, StringComparer.OrdinalIgnoreCase),
            [Currency] = assets.ToDictionary(a => a.Symbol, a => a.Currency, StringComparer.OrdinalIgnoreCase),
            [PortfolioOptimizer.Optimization.Portfolio.MeanVarianceOptimizer.SectorKind] = sectors,
        };
        if (withLabels)
        {
            var ids = assets.Select(a => a.Id).ToList();
            var symbolOf = assets.ToDictionary(a => a.Id, a => a.Symbol);
            var labels = await db.StockClassifications.AsNoTracking().Where(c => ids.Contains(c.AssetId) && c.Label != null)
                .Select(c => new { c.AssetId, c.Dimension, c.Label }).ToListAsync(ct);
            foreach (var dimension in labels.GroupBy(l => l.Dimension))
                groups[dimension.Key] = dimension.ToDictionary(l => symbolOf[l.AssetId], l => l.Label!, StringComparer.OrdinalIgnoreCase);
        }
        return new AssetGroups(sectors, groups, withLabels);
    }

    /// <summary>Only the sectors (e.g. from an ML panel); no market, currency or label groups.</summary>
    public static AssetGroups SectorsOnly(IReadOnlyDictionary<string, string> sectors) =>
        new(sectors, new Dictionary<string, IReadOnlyDictionary<string, string>>(), false);

    /// <summary>The note of a simulation that leaves the label limits out, or null when there are none.</summary>
    public static string? LabelLimitsNote(IReadOnlyDictionary<string, double> labelLimits, IReadOnlyDictionary<string, double>? labelMinimums = null) =>
        labelLimits.Count == 0 && (labelMinimums?.Count ?? 0) == 0 ? null :
        $"Label limits ({string.Join(", ", labelLimits.Select(kv => $"{kv.Key} ≤ {kv.Value:P0}").Concat((labelMinimums ?? new Dictionary<string, double>()).Select(kv => $"{kv.Key} ≥ {kv.Value:P0}")))}) are not applied in the simulation: labels describe " +
        "today's figures and would look ahead at past rebalances. Sector, country and currency limits are applied.";

    /// <summary>The group limits of <paramref name="s"/> (labels only when they were loaded), with keys in canonical form.</summary>
    public IReadOnlyList<PortfolioOptimizer.Optimization.Portfolio.GroupLimit> LimitsOf(Domain.PortfolioSettings s)
    {
        var limits = new List<PortfolioOptimizer.Optimization.Portfolio.GroupLimit>();
        // Sector maximums stay sector caps (SectorMaxWeights, exact greedy and turnover bound); only their minimums are group limits.
        Add(limits, PortfolioOptimizer.Optimization.Portfolio.MeanVarianceOptimizer.SectorKind, new Dictionary<string, double>(), s.SectorMinimums, k => k.Trim());
        Add(limits, Country, s.CountryLimits, s.CountryMinimums, k => k.Trim().ToUpperInvariant());
        Add(limits, Currency, s.CurrencyLimits, s.CurrencyMinimums, k => k.Trim().ToUpperInvariant());
        if (LabelsIncluded)
            foreach (var dimension in s.LabelLimits.Keys.Concat(s.LabelMinimums.Keys).Select(StockLabelCatalog.Canonical).OfType<string>()
                         .Select(l => StockLabelCatalog.DimensionOf(l)!).Distinct())
                Add(limits, dimension,
                    s.LabelLimits.Where(kv => StockLabelCatalog.DimensionOf(StockLabelCatalog.Canonical(kv.Key) ?? "") == dimension).ToDictionary(kv => kv.Key, kv => kv.Value),
                    s.LabelMinimums.Where(kv => StockLabelCatalog.DimensionOf(StockLabelCatalog.Canonical(kv.Key) ?? "") == dimension).ToDictionary(kv => kv.Key, kv => kv.Value),
                    k => StockLabelCatalog.Canonical(k)!);
        return limits;
    }

    /// <summary>One group limit per name with a maximum or a minimum (a missing maximum is 100 %, a missing minimum 0 %).</summary>
    private static void Add(List<PortfolioOptimizer.Optimization.Portfolio.GroupLimit> limits, string kind,
        IReadOnlyDictionary<string, double> max, IReadOnlyDictionary<string, double> min, Func<string, string> key)
    {
        var maxBy = max.ToDictionary(kv => key(kv.Key), kv => kv.Value, StringComparer.OrdinalIgnoreCase);
        var minBy = min.Where(kv => kv.Value > 0).ToDictionary(kv => key(kv.Key), kv => kv.Value, StringComparer.OrdinalIgnoreCase);
        foreach (var name in maxBy.Keys.Concat(minBy.Keys).Distinct(StringComparer.OrdinalIgnoreCase))
            limits.Add(new PortfolioOptimizer.Optimization.Portfolio.GroupLimit(kind, name, maxBy.GetValueOrDefault(name, 1), minBy.GetValueOrDefault(name)));
    }
}
