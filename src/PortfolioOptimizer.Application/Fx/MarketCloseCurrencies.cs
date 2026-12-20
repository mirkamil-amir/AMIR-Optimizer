using PortfolioOptimizer.Application.MarketData;

namespace PortfolioOptimizer.Application.Fx;

/// <summary>
/// Currencies of Matrix's exchanges that have no ECB reference rate (AMIR-80, D-90), e.g. TWD once the Taiwan exchange was
/// added. They are converted with daily EUR/xxx market closes from the price provider (<see cref="FxSources.MarketCloses"/>),
/// labelled as such – never presented as reference rates. Computed from the venues, so a new exchange brings its currency.
/// </summary>
public static class MarketCloseCurrencies
{
    public static IReadOnlySet<string> Of(IReadOnlySet<string> referenceCurrencies, IReadOnlyDictionary<string, DateOnly> discontinued) =>
        Markets.Venues.Select(v => v.Currency).Concat(Markets.ForeignCurrencyListings.Values)
            .Select(c => c.ToUpperInvariant())
            .Where(c => c.Length == 3 && c != FxTable.Pivot && !referenceCurrencies.Contains(c) && !discontinued.ContainsKey(c))
            .ToHashSet();
}
