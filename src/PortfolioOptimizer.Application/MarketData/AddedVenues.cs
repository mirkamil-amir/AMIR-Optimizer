using Microsoft.EntityFrameworkCore;
using PortfolioOptimizer.Application.Abstractions;
using PortfolioOptimizer.Domain;

namespace PortfolioOptimizer.Application.MarketData;

/// <summary>Exchanges added at run time (AMIR-80, D-90): stored in AddedMarketVenues and registered in <see cref="Markets"/>.</summary>
public static class AddedVenues
{
    public static MarketVenue ToVenue(AddedMarketVenue v) =>
        new(v.Country, v.CountryName, v.Exchange, v.Mic, v.Currency, v.Suffix, null, v.TimeZoneId, v.SessionOpen, v.SessionClose, v.Source);

    /// <summary>Registers every stored added venue (on start-up; harmless to repeat).</summary>
    public static async Task<int> LoadAsync(IApplicationDbContext db, CancellationToken ct)
    {
        var rows = await db.AddedMarketVenues.AsNoTracking().OrderBy(v => v.AddedAtUtc).ToListAsync(ct);
        Markets.Register(rows.Select(ToVenue));
        return rows.Count;
    }
}
