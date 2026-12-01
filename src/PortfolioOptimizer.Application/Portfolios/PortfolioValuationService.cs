using Microsoft.EntityFrameworkCore;
using PortfolioOptimizer.Application.Abstractions;
using PortfolioOptimizer.Application.Fx;
using PortfolioOptimizer.Application.MarketData;
using PortfolioOptimizer.Domain;

namespace PortfolioOptimizer.Application.Portfolios;

/// <summary>A position valued in the valuation currency.</summary>
/// <param name="Price">Latest price in the asset's own currency.</param>
/// <param name="Fx">Rate from the asset's currency to the valuation currency, dated at the price date (null for the same currency).</param>
/// <param name="UnitValue">Price × rate: value of one share in the valuation currency (null when the price or the rate is missing).</param>
/// <param name="Problem">Why the position cannot be valued, if it cannot.</param>
public sealed record HoldingValue(int AssetId, string Symbol, string Currency, decimal Quantity, LatestPrice? Price, FxQuote? Fx, decimal? UnitValue, string? Problem)
{
    public decimal? Value => UnitValue is { } u ? Quantity * u : null;
}

/// <summary>
/// The portfolio valued in <see cref="Currency"/>. <see cref="MarketValue"/> and <see cref="TotalValue"/> are null when a
/// held position cannot be converted (missing or too old exchange rate): no plausible-looking partial total is reported.
/// A position without any price is excluded with a warning (existing behaviour, see <see cref="Warnings"/>).
/// </summary>
public sealed record PortfolioValuation(
    string Currency,
    string AccountCurrency,
    decimal Cash,
    FxQuote? CashFx,
    IReadOnlyDictionary<int, HoldingValue> Positions,
    decimal? MarketValue,
    decimal? TotalValue,
    IReadOnlyList<string> Problems,
    IReadOnlyList<string> Warnings,
    string? FxSource,
    bool UsesSimulatedData)
{
    public bool IsReportingConversion => Currency != AccountCurrency;
}

/// <summary>
/// The single place where holdings are valued in a currency. Positions are valued at native price × the FX rate of the
/// price date (native → valuation currency); cash is held in the account currency and converted only for a different
/// reporting currency. Converting for reporting never changes quantities, native prices or the stored cash balance.
/// </summary>
public sealed class PortfolioValuationService(IApplicationDbContext db, PriceQueryService prices, FxService fx, TimeProvider clock)
{
    public async Task<PortfolioValuation> ValueAsync(Portfolio portfolio, string? currency, CancellationToken ct, IReadOnlyCollection<int>? additionalAssetIds = null) =>
        (await ValueManyAsync([portfolio], currency, ct, additionalAssetIds))[0];

    /// <summary>
    /// Values several portfolios with one query each for assets and latest prices and one FX table per rate source, instead
    /// of a round of queries per portfolio (portfolio list and overview). Each result equals <see cref="ValueAsync"/> for that
    /// portfolio: a combined table only adds rates outside a portfolio's own window, and if it cannot be built (a currency
    /// without reference rates) every portfolio of that source falls back to its own table and its own error message.
    /// </summary>
    /// <param name="currency">Valuation currency for all portfolios; null values each in its own base currency.</param>
    public async Task<IReadOnlyList<PortfolioValuation>> ValueManyAsync(IReadOnlyList<Portfolio> portfolios, string? currency, CancellationToken ct,
        IReadOnlyCollection<int>? additionalAssetIds = null)
    {
        if (portfolios.Count == 0) return [];
        var app = await prices.SettingsAsync(ct);
        var plans = portfolios.Select(p =>
        {
            var held = p.Holdings.Where(h => h.Quantity > 0).ToDictionary(h => h.AssetId, h => h.Quantity);
            return new Plan(p, currency is null ? p.BaseCurrency : Currencies.Normalize(currency), held, held.Keys.Union(additionalAssetIds ?? []).ToList());
        }).ToList();
        var allIds = plans.SelectMany(p => p.Ids).Distinct().ToList();
        var assets = await db.Assets.AsNoTracking().Where(a => allIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        var latest = await prices.GetLatestPricesAsync(allIds, app.ActiveProvider, app.StalePriceDays, ct);
        var sourceSimulated = await fx.ActiveSourceIsSimulatedAsync(ct);
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

        foreach (var plan in plans)
        {
            plan.Simulated = sourceSimulated || plan.Ids.Any(id => latest.TryGetValue(id, out var l) && l.IsSimulated);
            plan.Currencies = plan.Ids.Where(assets.ContainsKey).Select(id => assets[id].Currency)
                .Append(plan.Portfolio.BaseCurrency).Append(plan.Target).Distinct().ToList();
            plan.Oldest = plan.Ids.Where(latest.ContainsKey).Select(id => latest[id].PriceDate).Append(today).Min();
        }

        // One table per rate source (simulated or reference rates) over the union of currencies and dates.
        foreach (var group in plans.Where(p => p.Currencies.Any(c => c != p.Target)).GroupBy(p => p.Simulated))
        {
            FxTable? shared = null;
            try
            {
                shared = await fx.GetTableAsync(group.SelectMany(p => p.Currencies).Distinct(), group.Min(p => p.Oldest), today, group.Key, ct);
            }
            catch (Common.ValidationException)
            {
                // Some portfolio holds a currency without rates: build each table alone so every portfolio keeps its own outcome.
            }
            foreach (var plan in group)
            {
                if (shared is not null)
                {
                    plan.Table = shared;
                    continue;
                }
                try
                {
                    plan.Table = await fx.GetTableAsync(plan.Currencies, plan.Oldest, today, plan.Simulated, ct);
                }
                catch (Common.ValidationException ex)
                {
                    plan.TableError = ex.Message;
                }
            }
        }

        return plans.Select(p => Value(p, assets, latest, today)).ToList();
    }

    private sealed class Plan(Portfolio portfolio, string target, Dictionary<int, decimal> held, List<int> ids)
    {
        public Portfolio Portfolio { get; } = portfolio;
        public string Target { get; } = target;
        public Dictionary<int, decimal> Held { get; } = held;
        public List<int> Ids { get; } = ids;
        public bool Simulated { get; set; }
        public List<string> Currencies { get; set; } = [];
        public DateOnly Oldest { get; set; }
        public FxTable? Table { get; set; }
        public string? TableError { get; set; }
    }

    private static PortfolioValuation Value(Plan plan, IReadOnlyDictionary<int, Asset> assets, IReadOnlyDictionary<int, LatestPrice> latest, DateOnly today)
    {
        var (portfolio, target, held, ids, simulated, table, tableError) =
            (plan.Portfolio, plan.Target, plan.Held, plan.Ids, plan.Simulated, plan.Table, plan.TableError);
        var problems = new List<string>();
        var warnings = new List<string>();
        var positions = new Dictionary<int, HoldingValue>();
        foreach (var id in ids.Where(assets.ContainsKey))
        {
            var asset = assets[id];
            var quantity = held.GetValueOrDefault(id);
            latest.TryGetValue(id, out var lp);
            FxQuote? quote = null;
            string? problem = null;
            decimal? unit = null;
            if (lp is null)
            {
                problem = "no price available";
                if (quantity > 0) warnings.Add($"{asset.Symbol}: no price available; excluded from market value.");
            }
            else if (asset.Currency == target) unit = lp.Price;
            else if (table is null) problem = tableError ?? $"no {asset.Currency}→{target} exchange rate";
            else if (table.TryRate(asset.Currency, target, lp.PriceDate, out quote, out var why)) unit = lp.Price * (decimal)quote!.Rate;
            else problem = $"no {asset.Currency}→{target} exchange rate for the price date {lp.PriceDate:yyyy-MM-dd}: {why}";

            if (problem is not null && lp is not null && quantity > 0)
                problems.Add($"{asset.Symbol} ({asset.Currency}) cannot be valued in {target}: {problem}.");
            positions[id] = new HoldingValue(id, asset.Symbol, asset.Currency, quantity, lp, quote, unit, problem);
        }

        FxQuote? cashFx = null;
        decimal? cash = portfolio.CashBalance;
        if (portfolio.BaseCurrency != target)
        {
            string? why = tableError ?? "no exchange rates loaded";
            if (table is not null && table.TryRate(portfolio.BaseCurrency, target, today, out cashFx, out why))
                cash = portfolio.CashBalance * (decimal)cashFx!.Rate;
            else
            {
                cash = null;
                problems.Add($"Cash ({portfolio.BaseCurrency}) cannot be shown in {target}: {why}.");
            }
        }

        var valued = positions.Values.Where(p => p.Quantity > 0 && p.Price is not null).ToList();
        decimal? marketValue = valued.Any(p => p.UnitValue is null) ? null : valued.Sum(p => p.Value!.Value);
        decimal? total = marketValue is { } mv && cash is { } c ? mv + c : null;
        return new PortfolioValuation(target, portfolio.BaseCurrency, cash ?? 0, cashFx, positions, marketValue, total, problems, warnings,
            table?.Source, simulated);
    }
}
