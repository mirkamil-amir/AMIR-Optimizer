namespace PortfolioOptimizer.Domain;

/// <summary>
/// An exchange added at run time (AMIR-80, D-90): Matrix Pilot met a listing on an exchange Matrix did not know, read the
/// exchange's name, currency, time zone and trading hours from the price provider's own data for that listing, and an
/// administrator confirmed it on a download card. Loaded into <c>Markets</c> on start-up next to the built-in venues; never
/// edited or replacing a built-in venue (its suffix must be new).
/// </summary>
public class AddedMarketVenue
{
    public Guid Id { get; set; }
    /// <summary>Symbol suffix with its dot (Yahoo convention), e.g. ".TW"; unique.</summary>
    public required string Suffix { get; set; }
    /// <summary>ISO 3166 alpha-2 country.</summary>
    public required string Country { get; set; }
    public required string CountryName { get; set; }
    public required string Exchange { get; set; }
    /// <summary>ISO 10383 market identifier when known, else empty.</summary>
    public string Mic { get; set; } = "";
    /// <summary>ISO 4217 trading currency, as the provider quotes the listing.</summary>
    public required string Currency { get; set; }
    /// <summary>IANA time zone of the exchange, from the provider.</summary>
    public required string TimeZoneId { get; set; }
    /// <summary>Regular session in exchange-local time, from the provider (an approximation used to label quotes).</summary>
    public TimeOnly SessionOpen { get; set; }
    public TimeOnly SessionClose { get; set; }
    /// <summary>Where the facts came from, e.g. "Yahoo (2330.TW), confirmed by an administrator".</summary>
    public required string Source { get; set; }
    public DateTime AddedAtUtc { get; set; }
    public Guid? AddedById { get; set; }
}
