using Microsoft.EntityFrameworkCore;
using PortfolioOptimizer.Application.Abstractions;
using PortfolioOptimizer.Application.Common;
using PortfolioOptimizer.Application.Dtos;
using PortfolioOptimizer.Domain;

namespace PortfolioOptimizer.Application.MarketData;

/// <summary>
/// The benchmark rule (owner, 2026-12-06, D-86): a benchmark is an index or an ETF of the catalogue – a market or a fund
/// that tracks one – never a single stock. Checked on the server wherever a benchmark is chosen.
/// </summary>
public static class BenchmarkRule
{
    public static bool IsBenchmarkType(AssetType type) => type is AssetType.Index or AssetType.Etf;

    private const string FundPrefix = "Exchange-traded index fund (";
    private const string IndexPrefix = "Stock index (";

    /// <summary>
    /// What a fund or an index tracks, from its catalogue text "Exchange-traded index fund (…)" or "Stock index (…)" –
    /// e.g. "IBEX 35 – the 35 most liquid Spanish companies"; null when not stated.
    /// </summary>
    public static string? TracksOf(string? industry)
    {
        if (industry is null || !industry.EndsWith(')')) return null;
        foreach (var prefix in new[] { FundPrefix, IndexPrefix })
            if (industry.StartsWith(prefix, StringComparison.Ordinal)) return industry[prefix.Length..^1];
        return null;
    }

    /// <summary>The catalogue text that records what a fund or an index tracks (read back by <see cref="TracksOf"/>).</summary>
    public static string IndustryFor(string tracks, AssetType type = AssetType.Etf) =>
        $"{(type == AssetType.Index ? IndexPrefix : FundPrefix)}{tracks.Trim()})";

    /// <summary>
    /// Throws a <see cref="ValidationException"/> for <paramref name="field"/> unless <paramref name="symbol"/> is an index or
    /// ETF of the catalogue. Returns the normalized symbol.
    /// </summary>
    public static async Task<string> EnsureAsync(IApplicationDbContext db, string? symbol, string field, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(symbol)) throw new ValidationException(field, "Choose a benchmark.");
        var s = Asset.NormalizeSymbol(symbol);
        var type = await db.Assets.AsNoTracking().Where(a => a.Symbol == s).Select(a => (AssetType?)a.AssetType).SingleOrDefaultAsync(ct);
        if (type is null) throw new ValidationException(field, $"Benchmark {s} is not in the catalogue.");
        if (!IsBenchmarkType(type.Value))
            throw new ValidationException(field, $"{s} is a single stock; a benchmark must be an index or an ETF.");
        return s;
    }
}

/// <summary>Lists every possible benchmark (indexes and ETFs) with what it tracks and what it is used for.</summary>
public sealed class BenchmarkService(IApplicationDbContext db, PriceQueryService prices, ICurrentUser user)
{
    public async Task<IReadOnlyList<BenchmarkDto>> ListAsync(CancellationToken ct)
    {
        var settings = await prices.SettingsAsync(ct);
        var assets = await db.Assets.AsNoTracking()
            .Where(a => a.AssetType == AssetType.Index || a.AssetType == AssetType.Etf)
            .Select(a => new { a.Id, a.Symbol, a.Name, a.AssetType, a.Currency, a.Country, a.Industry, a.IsEnabled })
            .ToListAsync(ct);
        var withPrices = await prices.AssetIdsWithPricesAsync(settings.ActiveProvider, ct);
        // Market lists the instrument is the benchmark of; the curated ETF lists ("US index ETFs") are not markets.
        var markets = (await db.MarketIndices.AsNoTracking().Where(i => i.BenchmarkSymbol != null && !i.Code.StartsWith("ETF"))
                .Select(i => new { i.Code, i.Name, i.BenchmarkSymbol, i.IsHistorical }).ToListAsync(ct))
            .GroupBy(i => i.BenchmarkSymbol!)
            .ToDictionary(g => g.Key, g => g.OrderBy(i => i.IsHistorical).ThenBy(i => i.Name).Select(i => i.Name).ToList());
        // Only the caller's own portfolios are counted.
        var userId = user.RequireUserId();
        var mine = (await db.Portfolios.AsNoTracking().Where(p => p.OwnerId == userId).Select(p => p.Settings).ToListAsync(ct))
            .GroupBy(s => Asset.NormalizeSymbol(s.BenchmarkSymbol)).ToDictionary(g => g.Key, g => g.Count());
        var defaultBenchmark = Asset.NormalizeSymbol(settings.DefaultBenchmark);

        return assets
            .Select(a => new BenchmarkDto(a.Symbol, a.Name, a.AssetType, a.Currency, a.Country,
                BenchmarkRule.TracksOf(a.Industry),
                markets.GetValueOrDefault(a.Symbol, []), a.Symbol == defaultBenchmark, mine.GetValueOrDefault(a.Symbol),
                withPrices.Contains(a.Id), a.IsEnabled))
            .OrderBy(b => b.AssetType == AssetType.Index ? 0 : 1).ThenBy(b => b.Name ?? b.Symbol, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
