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
    public static string? LabelLimitsNote(IReadOnlyDictionary<string, double> labelLimits) => labelLimits.Count == 0 ? null :
        $"Label limits ({string.Join(", ", labelLimits.Select(kv => $"{kv.Key} ≤ {kv.Value:P0}"))}) are not applied in the simulation: labels describe " +
        "today's figures and would look ahead at past rebalances. Sector, country and currency limits are applied.";

    /// <summary>The group limits of <paramref name="s"/> (labels only when they were loaded), with keys in canonical form.</summary>
    public IReadOnlyList<PortfolioOptimizer.Optimization.Portfolio.GroupLimit> LimitsOf(Domain.PortfolioSettings s)
    {
        var limits = new List<PortfolioOptimizer.Optimization.Portfolio.GroupLimit>();
        limits.AddRange(s.CountryLimits.Select(kv => new PortfolioOptimizer.Optimization.Portfolio.GroupLimit(Country, kv.Key.Trim().ToUpperInvariant(), kv.Value)));
        limits.AddRange(s.CurrencyLimits.Select(kv => new PortfolioOptimizer.Optimization.Portfolio.GroupLimit(Currency, kv.Key.Trim().ToUpperInvariant(), kv.Value)));
        if (LabelsIncluded)
            foreach (var (label, cap) in s.LabelLimits)
                if (StockLabelCatalog.Canonical(label) is { } name)
                    limits.Add(new PortfolioOptimizer.Optimization.Portfolio.GroupLimit(StockLabelCatalog.DimensionOf(name)!, name, cap));
        return limits;
    }
}
