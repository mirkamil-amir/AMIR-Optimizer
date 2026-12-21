using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PortfolioOptimizer.Application.Abstractions;
using PortfolioOptimizer.Application.Dtos;
using PortfolioOptimizer.Application.MarketData;
using PortfolioOptimizer.Domain;
using ValidationException = PortfolioOptimizer.Application.Common.ValidationException;

namespace PortfolioOptimizer.Application.Pilot;

/// <summary>A listing Pilot found (on the web) that is not in the catalogue yet, checked against the price provider.</summary>
internal sealed record NewListing(string Symbol, string Name, string Sector, string Country, string Exchange, string Mic, string Currency, string Source);

/// <summary>An exchange Matrix does not know yet (AMIR-80), as the price provider describes it; added when the card is confirmed.</summary>
internal sealed record NewVenue(string Suffix, string Country, string CountryName, string Exchange, string Mic, string Currency, string TimeZoneId,
    TimeOnly Open, TimeOnly Close, string Source);

/// <summary>Download prices for catalogue stocks and (administrators) add new exchanges and listings first.</summary>
internal sealed record DownloadPricesPayload(List<string> Symbols, List<NewListing> NewListings, List<NewVenue>? NewVenues = null);

/// <summary>
/// Matrix Pilot's data tools (AMIR-79, D-89): prepare a price download – Atlas's download through the same
/// <see cref="MarketDataService"/> – for stocks of the catalogue and, for administrators, listings found on the web that Matrix
/// does not have yet. A new listing is checked before the card is shown: its venue from the symbol suffix, a real quote from
/// the active price provider in the venue's currency. Nothing is added or downloaded until the owner presses the button.
/// </summary>
public sealed partial class PilotToolbox
{
    private static readonly Regex SymbolPattern = new(@"^[A-Z0-9][A-Z0-9\-]{0,14}(\.[A-Z]{1,3})?$", RegexOptions.CultureInvariant);

    private List<PilotTool> DataTools() =>
    [
        new("download_prices", "Prepare: download prices",
            $"Prepares downloading daily price history (Atlas's download) for up to {MarketDataService.UserSyncSymbolLimit} stocks: catalogue " +
            "stocks with missing or short history (symbols), and – administrators only – listings Matrix does not have yet (newListings: " +
            "the exact Yahoo-style symbol, e.g. NVDA, ASML.AS, 6758.T, and the company name with the web page it came from). Matrix " +
            "checks each new listing with the price provider before the card is shown. A listing on an exchange Matrix does not cover yet " +
            "(e.g. 2330.TW) adds that exchange too: give its country (ISO code, e.g. TW); Matrix reads the exchange's name, currency, time " +
            "zone and trading hours from the price provider and checks that exchange rates exist for the currency. Runs only after the " +
            "owner confirms it; the download then runs in the background (check_download).",
            Schema(new
            {
                type = "object", additionalProperties = false,
                properties = new
                {
                    symbols = new { type = "array", items = new { type = "string" }, description = "Catalogue symbols to download history for." },
                    newListings = new
                    {
                        type = "array",
                        items = new
                        {
                            type = "object", required = new[] { "symbol", "name" }, additionalProperties = false,
                            properties = new
                            {
                                symbol = new { type = "string" }, name = new { type = "string", maxLength = 120 },
                                sector = new { type = "string", description = "A sector name from list_markets, if known." },
                                source = new { type = "string", description = "URL of the page the name and ticker came from; leave it out when the owner named the stock in the chat." },
                                country = new { type = "string", description = "ISO 3166 country code of the exchange (needed when Matrix does not cover the exchange yet), e.g. EG." },
                                mic = new { type = "string", description = "ISO 10383 market identifier of a new exchange, if known from the source, e.g. XCAI." },
                            },
                        },
                    },
                },
            }), PilotToolKind.Act, PrepareDownloadAsync),
        new("check_download", "Read a price download",
            "A price download started by a confirmed download card: status, how many stocks are done or failed, and the period.",
            Schema(new
            {
                type = "object", required = new[] { "jobId" }, additionalProperties = false,
                properties = new { jobId = new { type = "string" } },
            }), PilotToolKind.Read, CheckDownloadAsync),
    ];

    private async Task<object> PrepareDownloadAsync(JsonElement args, CancellationToken ct)
    {
        var symbols = (StrList(args, "symbols") ?? []).Select(Asset.NormalizeSymbol).Distinct().ToList();
        var asked = new List<(string Symbol, string Name, string? Sector, string Source, string? Country, string? Mic)>();
        if (args.TryGetProperty("newListings", out var nl) && nl.ValueKind == JsonValueKind.Array)
            foreach (var o in nl.EnumerateArray())
                asked.Add((Asset.NormalizeSymbol(RequireStr(o, "symbol")), RequireStr(o, "name").Trim(), Str(o, "sector")?.Trim(),
                    Str(o, "source")?.Trim() is { Length: > 0 } src ? src : NamedInChat,
                    Str(o, "country")?.Trim().ToUpperInvariant(), Str(o, "mic")?.Trim().ToUpperInvariant()));
        var all = symbols.Concat(asked.Select(a => a.Symbol)).Distinct().ToList();
        if (all.Count == 0) throw new ValidationException("symbols", "Name at least one stock.");
        if (all.Count > MarketDataService.UserSyncSymbolLimit)
            throw new ValidationException("symbols", $"At most {MarketDataService.UserSyncSymbolLimit} stocks per download; split the list.");

        var known = await _db.Assets.AsNoTracking().Where(a => all.Contains(a.Symbol)).Select(a => new { a.Id, a.Symbol, a.Name }).ToListAsync(ct);
        var unknown = symbols.Except(known.Select(k => k.Symbol)).ToList();
        if (unknown.Count > 0)
            throw new ValidationException("symbols", $"Not in the catalogue: {string.Join(", ", unknown)}. Call download_prices again with them as newListings " +
                "(symbol and company name; the country code too when the exchange is new to Matrix, e.g. EG; a source page only if you have one) – " +
                "do not ask the owner first.");

        // A code typed with its country's other suffix (8299.TW for the Taipei Exchange's 8299.TWO) that the catalogue has.
        var moved = new List<string>();
        var siblings = asked.Where(a => known.All(k => k.Symbol != a.Symbol))
            .SelectMany(a => Markets.SiblingSymbols(a.Symbol).Select(s => (Asked: a.Symbol, Sibling: s))).ToList();
        if (siblings.Count > 0)
        {
            var candidates = siblings.Select(s => s.Sibling).ToList();
            var held = await _db.Assets.AsNoTracking().Where(a => candidates.Contains(a.Symbol)).Select(a => new { a.Id, a.Symbol, a.Name }).ToListAsync(ct);
            foreach (var (askedSymbol, sibling) in siblings)
                if (held.FirstOrDefault(h => h.Symbol == sibling) is { } h && known.All(k => k.Symbol != askedSymbol))
                {
                    if (known.All(k => k.Id != h.Id)) known.Add(h);
                    moved.Add($"{askedSymbol} is {h.Symbol} ({Markets.ForSymbol(h.Symbol).Exchange})");
                }
        }

        // New listings: administrators only (the catalogue is shared), each checked with the price provider now.
        var fresh = asked.Where(a => known.All(k => k.Symbol != a.Symbol) && !moved.Any(m => m.StartsWith(a.Symbol + " is "))).ToList();
        var namesFrom = new List<string>();
        var listings = new List<NewListing>();
        var newVenues = new List<NewVenue>();
        var simulated = false;
        var rejected = new List<string>();
        if (fresh.Count > 0)
        {
            if (!_user.IsAdministrator)
                throw new ValidationException("newListings", "Only administrators can add stocks to Matrix's catalogue. Ask an administrator, or use stocks Matrix has.");
            var settings = await _prices.SettingsAsync(ct);
            var provider = _priceProviders.Get(settings.ActiveProvider);
            var sectors = await _db.Assets.AsNoTracking().Where(a => a.Sector != null).Select(a => a.Sector!).Distinct().ToListAsync(ct);
            simulated = provider.Descriptor.IsSimulated;
            var venues = new List<NewVenue>();
            foreach (var f in fresh)
            {
                if (!SymbolPattern.IsMatch(f.Symbol)) { rejected.Add($"{f.Symbol}: not a symbol Matrix can use"); continue; }
                if (!provider.Supports(f.Symbol)) { rejected.Add($"{f.Symbol}: the price provider does not cover it"); continue; }
                string currency, country, exchange, mic;
                var symbol = f.Symbol;
                if (Markets.KnownVenue(f.Symbol) is { } typed)
                {
                    var venue = typed;
                    var quote = await QuoteAsync(provider, symbol, ct);
                    // No price under the suffix typed: the same code on the country's other exchange (8299.TW → 8299.TWO).
                    if (quote is not { Price: > 0 })
                        foreach (var sibling in Markets.SiblingSymbols(f.Symbol))
                        {
                            if (listings.Any(l => l.Symbol == sibling) || known.Any(k => k.Symbol == sibling)) break;
                            if (await QuoteAsync(provider, sibling, ct) is not { Price: > 0 } found) continue;
                            (symbol, quote, venue) = (sibling, found, Markets.ForSymbol(sibling));
                            moved.Add($"{f.Symbol} is {sibling} ({venue.Exchange})");
                            break;
                        }
                    if (listings.Any(l => l.Symbol == symbol) || known.Any(k => k.Symbol == symbol)) continue; // named twice
                    currency = Markets.ListingCurrency(symbol);
                    (country, exchange, mic) = (venue.Country, venue.Exchange, venue.Mic);
                    if (quote is not { Price: > 0 })
                    {
                        var others = Markets.SiblingSymbols(f.Symbol);
                        rejected.Add($"{f.Symbol}: the price provider has no price for it{(others.Count > 0 ? $" (nor as {string.Join(" or ", others)})" : "")}");
                        continue;
                    }
                    if (!string.Equals(quote.Currency, currency, StringComparison.OrdinalIgnoreCase))
                    { rejected.Add($"{symbol}: priced in {quote.Currency}, but {venue.Exchange} lists in {currency}"); continue; }
                }
                else if (await NewVenueAsync(provider, f.Symbol, f.Country, f.Mic, simulated, venues, ct) is { } problem)
                { rejected.Add($"{f.Symbol}: {problem}"); continue; }
                else
                {
                    var added = venues.Single(v => string.Equals(v.Suffix, SuffixOf(f.Symbol), StringComparison.OrdinalIgnoreCase));
                    (currency, country, exchange, mic) = (added.Currency, added.Country, added.Exchange, added.Mic);
                }
                var sector = f.Sector is { } s && sectors.Contains(s) ? s : StockDiscoveryService.UnclassifiedSector;
                var name = f.Name.Length <= 120 ? f.Name : f.Name[..120];
                listings.Add(new NewListing(symbol, name, sector, country, exchange, mic, currency,
                    $"Matrix Pilot, confirmed by an administrator; name from {(f.Source.Length <= 200 ? f.Source : f.Source[..200])}"));
                namesFrom.Add(f.Source);
            }
            // Only exchanges a listing still needs (one whose listings were all refused later is not added).
            newVenues.AddRange(venues.Where(v => listings.Any(l => string.Equals(SuffixOf(l.Symbol), v.Suffix, StringComparison.OrdinalIgnoreCase))));
            if (listings.Count == 0 && known.Count == 0)
                throw new ValidationException("newListings", $"Nothing to download: {string.Join("; ", rejected)}.");
        }

        var ids = known.Select(k => k.Id).ToList();
        var days = await _db.PriceCoverage.AsNoTracking().Where(c => ids.Contains(c.AssetId)).GroupBy(c => c.AssetId)
            .Select(g => new { g.Key, Days = g.Max(c => c.Observations) }).ToDictionaryAsync(x => x.Key, x => x.Days, ct);
        var today = DateOnly.FromDateTime(_clock.GetUtcNow().UtcDateTime);
        var facts = new List<PilotActionFactDto>();
        if (known.Count > 0)
            facts.Add(new($"From the catalogue ({known.Count})", string.Join(", ", known.Select(k => $"{k.Name} ({k.Symbol}) {days.GetValueOrDefault(k.Id)} days stored"))));
        if (listings.Count > 0)
            facts.Add(new($"New to the catalogue ({listings.Count})", string.Join(", ", listings.Select(l => $"{l.Name} ({l.Symbol}) – {l.Exchange}, {l.Currency}, {l.Sector}"))));
        if (listings.Count > 0)
            facts.Add(new("Names from", string.Join(", ", namesFrom.Distinct())));
        foreach (var v in newVenues)
        {
            facts.Add(new($"New exchange {v.Suffix}", $"{v.Exchange}, {v.CountryName} – {v.Currency}, {v.TimeZoneId}, trading {v.Open:HH\\:mm}–{v.Close:HH\\:mm} local time (from the price provider)"));
            if (!simulated && _fx.SourceFor(v.Currency, false)?.Name != Fx.FxSources.Ecb)
                facts.Add(new($"Currency {v.Currency}", $"The ECB publishes no {v.Currency} reference rate: daily EUR/{v.Currency} market closes from Yahoo Finance will be used, and labelled so."));
        }
        if (moved.Count > 0) facts.Add(new("Found on the other exchange", string.Join("; ", moved)));
        if (rejected.Count > 0) facts.Add(new("Not added", string.Join("; ", rejected)));
        facts.Add(new("Period", $"daily prices from {PriceHistory.DefaultDownloadStart(today):yyyy-MM-dd} (only missing dates)"));
        var count = known.Count + listings.Count;
        var result = await PrepareAsync(PilotActionKind.DownloadPrices, $"Download prices for {count} stock{(count == 1 ? "" : "s")}",
            new DownloadPricesPayload([.. known.Select(k => k.Symbol)], listings, newVenues), facts, [],
            (newVenues.Count > 0 ? "New exchanges are added to Matrix for everyone, with their currency. " : "") +
            (listings.Count > 0 ? "New listings are added to the shared catalogue and tracked. " : "") +
            "The download runs in the background and uses the price provider's daily quota; prices are stored as the provider supplies them.", ct);
        if (rejected.Count == 0 && moved.Count == 0) return result;
        return new { prepared = result, foundOnTheOtherExchange = moved, notAdded = rejected,
            note = "Tell the owner which codes were found on the other exchange of their country and which Matrix could not verify." };
    }

    /// <summary>The source of a listing the owner named in the chat (no web page, AMIR-80).</summary>
    private const string NamedInChat = "the owner's chat message";

    /// <summary>The provider's latest quote, or null when it has none or does not answer within 15 seconds.</summary>
    private static async Task<MarketQuote?> QuoteAsync(IMarketDataProvider provider, string symbol, CancellationToken ct)
    {
        try
        {
            using var t = CancellationTokenSource.CreateLinkedTokenSource(ct);
            t.CancelAfter(TimeSpan.FromSeconds(15));
            return await provider.GetLatestQuoteAsync(symbol, t.Token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested) { return null; }
    }

    private static string SuffixOf(string symbol)
    {
        var dot = symbol.LastIndexOf('.');
        return dot > 0 ? symbol[dot..].ToUpperInvariant() : "";
    }

    /// <summary>
    /// Checks an exchange Matrix does not cover yet (AMIR-80, D-90) from the price provider's own description of the listing –
    /// currency, time zone, trading hours, a price – plus the country Pilot gives and that exchange rates exist for the currency;
    /// adds it to <paramref name="venues"/> or says why not. Nothing is stored here: the card does that when it is confirmed.
    /// </summary>
    private async Task<string?> NewVenueAsync(IMarketDataProvider provider, string symbol, string? country, string? mic, bool simulated,
        List<NewVenue> venues, CancellationToken ct)
    {
        var suffix = SuffixOf(symbol);
        if (suffix.Length < 2) return "not a listing Matrix can place on an exchange";
        ListingFacts? facts;
        try
        {
            using var t = CancellationTokenSource.CreateLinkedTokenSource(ct);
            t.CancelAfter(TimeSpan.FromSeconds(15));
            facts = await provider.DescribeListingAsync(symbol, t.Token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested) { facts = null; }
        if (facts is null) return $"Matrix does not cover the exchange {suffix}, and the price provider could not describe it";
        if (facts.Price is not > 0) return "the price provider has no price for it";
        if (facts.InstrumentType is { } type && type is not ("EQUITY" or "ETF")) return $"the price provider lists it as {type}, not a stock or ETF";
        if (!Currencies.IsIsoCode(facts.Currency)) return $"the price provider quotes it in {facts.Currency}, not an ISO currency";
        if (venues.FirstOrDefault(v => v.Suffix == suffix) is { } same)
            return same.Currency == facts.Currency && same.TimeZoneId == facts.TimeZoneId ? null
                : $"the price provider describes it differently from the other {same.Exchange} listing ({facts.Currency}, {facts.TimeZoneId})";
        if (country is not { Length: 2 } || !country.All(char.IsAsciiLetterUpper))
            return $"Matrix does not cover the exchange {suffix} yet; give the country (ISO code, e.g. TW) to add it";
        var countryName = Markets.Venues.FirstOrDefault(v => v.Country == country)?.CountryName;
        countryName ??= Countries.NameOf(country);
        if (countryName is null) return $"{country} is not a country code Matrix knows";
        if (await _fx.NewCurrencyProblemAsync(facts.Currency, simulated, ct) is { } fxProblem) return fxProblem;
        // Yahoo names some exchanges only by their country ("Taiwan"): the provider's code is added ("Taiwan (TAI)").
        var full = string.Equals(facts.ExchangeName, facts.ExchangeCode, StringComparison.OrdinalIgnoreCase) ? facts.ExchangeName : $"{facts.ExchangeName} ({facts.ExchangeCode})";
        var exchange = full.Length <= 120 ? full : full[..120];
        venues.Add(new NewVenue(suffix, country, countryName, exchange, mic is { Length: 4 } m && m.All(char.IsAsciiLetterOrDigit) ? m : "",
            facts.Currency, facts.TimeZoneId, facts.Open, facts.Close,
            $"{provider.Descriptor.DisplayName} description of {symbol}{(simulated ? " (simulated)" : "")}; country from Matrix Pilot; confirmed by an administrator"));
        return null;
    }

    private async Task<object> CheckDownloadAsync(JsonElement args, CancellationToken ct)
    {
        var job = await _marketData.GetJobAsync(RequireGuid(args, "jobId"), ct);
        return new
        {
            job.Id, job.Status, job.StartDate, job.EndDate, stocks = job.AssetsTotal, done = job.AssetsCompleted, failed = job.AssetsFailed,
            job.Message, job.CompletedAtUtc,
        };
    }
}
