using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Options;
using PortfolioOptimizer.Application.Abstractions;
using PortfolioOptimizer.Application.MarketData;

namespace PortfolioOptimizer.Infrastructure.MarketData;

public sealed class YahooAnalystOptions
{
    public const string Section = "MarketData:Analyst:Yahoo";

    public bool Enabled { get; set; } = true;
    public string BaseUrl { get; set; } = "https://query2.finance.yahoo.com";
    /// <summary>Page that sets the session cookie the crumb belongs to (it answers 404, the cookie is what counts).</summary>
    public string CookieUrl { get; set; } = "https://fc.yahoo.com/";
    public string UserAgent { get; set; } = "Mozilla/5.0 (compatible; PortfolioOptimizer/1.0; personal research)";
    /// <summary>Spacing between request starts: 2 listings per second, ~20 minutes for the daily refresh of ~2,300 companies.</summary>
    public int MinRequestIntervalMs { get; set; } = 500;
    public int TimeoutSeconds { get; set; } = 20;
}

public sealed class MockAnalystOptions
{
    public const string Section = "MarketData:Analyst:Mock";
    public bool Enabled { get; set; }
}

/// <summary>
/// Session of the Yahoo quote-summary API: a cookie from <see cref="YahooAnalystOptions.CookieUrl"/> and the "crumb" issued
/// for it, kept for a few hours and shared by every request (a singleton: the HTTP handlers are rotated, so cookies are
/// sent by hand). Never logged or returned.
/// </summary>
public sealed class YahooCrumbSession
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(6);
    private readonly SemaphoreSlim _lock = new(1, 1);
    private (string Cookie, string Crumb, DateTime At)? _current;

    public async Task<(string Cookie, string Crumb)> GetAsync(Func<CancellationToken, Task<(string Cookie, string Crumb)>> create, DateTime now, CancellationToken ct)
    {
        await _lock.WaitAsync(ct);
        try
        {
            if (_current is { } c && now - c.At < Lifetime) return (c.Cookie, c.Crumb);
            var (cookie, crumb) = await create(ct);
            _current = (cookie, crumb, now);
            return (cookie, crumb);
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>Forgets the session after the source rejected its crumb.</summary>
    public void Invalidate() => _current = null;
}

/// <summary>
/// Yahoo Finance quote summary (<c>/v10/finance/quoteSummary/{symbol}</c>, modules recommendationTrend, financialData,
/// upgradeDowngradeHistory, price): the current month's rating counts, the consensus with the number of analysts, price
/// targets and rating changes by named firms (US listings mostly; others have none). One request per listing.
/// Unofficial and undocumented like the chart API (personal, non-commercial use per Yahoo's terms); it needs a session
/// cookie and crumb (<see cref="YahooCrumbSession"/>).
/// </summary>
public sealed class YahooAnalystProvider(HttpClient http, IOptions<YahooAnalystOptions> options, YahooCrumbSession session, TimeProvider clock)
    : IAnalystDataProvider
{
    public const string ProviderName = "Yahoo";
    private const string Modules = "recommendationTrend,financialData,upgradeDowngradeHistory,price";

    public string Name => ProviderName;
    public string SourceName => "Yahoo Finance (unofficial quote-summary API)";
    public bool IsConfigured => options.Value.Enabled;
    public bool IsSimulated => false;

    public async Task<ProviderAnalystData> GetAsync(string symbol, CancellationToken ct)
    {
        using var doc = await GetQuoteSummaryAsync(symbol, Modules, ct);
        return Parse(doc.RootElement, symbol);
    }

    /// <summary>
    /// One quote-summary request for the given modules (shared with the company descriptions, AMIR-62: same session, same
    /// throttle). A rejected crumb is renewed once; HTTP 404 is returned as the body (it carries the "Not Found" error).
    /// </summary>
    public async Task<JsonDocument> GetQuoteSummaryAsync(string symbol, string modules, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            var (cookie, crumb) = await session.GetAsync(CreateSessionAsync, clock.GetUtcNow().UtcDateTime, ct);
            var url = $"/v10/finance/quoteSummary/{Uri.EscapeDataString(SymbolMapper.ForYahoo(symbol))}?modules={modules}&crumb={Uri.EscapeDataString(crumb)}";
            using var response = await SendAsync(url, cookie, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden && attempt == 0)
            {
                session.Invalidate(); // crumb expired: one new session, then give up
                continue;
            }
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
                throw new AnalystDataProviderException(ProviderName, "Rate limited (HTTP 429). Try again later.", isRateLimit: true);
            if (response.StatusCode != HttpStatusCode.NotFound && !response.IsSuccessStatusCode)
                throw new AnalystDataProviderException(ProviderName, $"HTTP {(int)response.StatusCode}.");
            try
            {
                return JsonDocument.Parse(body);
            }
            catch (JsonException ex)
            {
                throw new AnalystDataProviderException(ProviderName, "Response is not valid JSON (the endpoint may have changed).", inner: ex);
            }
        }
    }

    private async Task<(string Cookie, string Crumb)> CreateSessionAsync(CancellationToken ct)
    {
        string cookie;
        using (var response = await SendAsync(options.Value.CookieUrl, null, ct))
        {
            cookie = response.Headers.TryGetValues("Set-Cookie", out var values)
                ? string.Join("; ", values.Select(v => v.Split(';', 2)[0].Trim()).Where(v => v.Contains('=')))
                : "";
        }
        if (cookie.Length == 0) throw new AnalystDataProviderException(ProviderName, "No session cookie (the sign-in flow may have changed).");
        using var crumbResponse = await SendAsync("/v1/test/getcrumb", cookie, ct);
        var crumb = (await crumbResponse.Content.ReadAsStringAsync(ct)).Trim();
        if (crumbResponse.StatusCode == HttpStatusCode.TooManyRequests)
            throw new AnalystDataProviderException(ProviderName, "Rate limited while starting a session (HTTP 429).", isRateLimit: true);
        if (!crumbResponse.IsSuccessStatusCode || crumb.Length is 0 or > 64 || crumb.Contains('<') || crumb.Contains('{'))
            throw new AnalystDataProviderException(ProviderName, $"No session crumb (HTTP {(int)crumbResponse.StatusCode}).");
        return (cookie, crumb);
    }

    private async Task<HttpResponseMessage> SendAsync(string url, string? cookie, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd(options.Value.UserAgent);
        if (cookie is not null) request.Headers.TryAddWithoutValidation("Cookie", cookie);
        try
        {
            return await http.SendAsync(request, ct);
        }
        catch (HttpRequestException ex)
        {
            throw new AnalystDataProviderException(ProviderName, $"Request failed: {ex.Message}", inner: ex);
        }
    }

    /// <summary>
    /// Parses a quote-summary response: the rating counts of the current month ("0m"), or of the latest earlier month with
    /// ratings ("-1m" … "-3m") when the current one has none (AMIR-61); consensus and targets from financialData (a
    /// consensus label without an average is the source's placeholder for "no analysts" and is dropped), rating changes from upgradeDowngradeHistory (a price target of 0 means none). Prices are in the
    /// quote currency of the price module, converted to major units (pence → pounds); without it, the listing's currency.
    /// </summary>
    public static ProviderAnalystData Parse(JsonElement root, string symbol)
    {
        if (!root.TryGetProperty("quoteSummary", out var qs) || qs.ValueKind != JsonValueKind.Object)
            throw new AnalystDataProviderException(ProviderName, "Unexpected response shape (no 'quoteSummary').");
        if (qs.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.Object)
        {
            var code = Str(err, "code");
            if (string.Equals(code, "Not Found", StringComparison.OrdinalIgnoreCase))
                return ProviderAnalystData.None("the source does not know this listing.");
            throw new AnalystDataProviderException(ProviderName, Str(err, "description") ?? code ?? "Unknown provider error.");
        }
        if (!qs.TryGetProperty("result", out var results) || results.ValueKind != JsonValueKind.Array || results.GetArrayLength() == 0)
            return ProviderAnalystData.None("the source has no analyst data for this listing.");
        var r = results[0];

        var quoteCurrency = r.TryGetProperty("price", out var price) ? Str(price, "currency") : null;
        var (currency, divisor) = quoteCurrency is not null ? CurrencyUnits.Normalize(quoteCurrency) : (Markets.ListingCurrency(symbol), 1m);
        decimal? Money(JsonElement parent, string name) => Raw(parent, name) is { } v && v > 0 ? (decimal)v / divisor : null;

        ProviderRatingCounts? ratings = null;
        if (r.TryGetProperty("recommendationTrend", out var rt) && rt.TryGetProperty("trend", out var trend) && trend.ValueKind == JsonValueKind.Array)
        {
            foreach (var t in trend.EnumerateArray())
            {
                // "0m", "-1m", … : months before the current one.
                if (Str(t, "period") is not { } period || !period.EndsWith('m')
                    || !int.TryParse(period[..^1], System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out var offset)
                    || offset > 0) continue;
                var counts = new ProviderRatingCounts(Int(t, "strongBuy"), Int(t, "buy"), Int(t, "hold"), Int(t, "sell"), Int(t, "strongSell"), -offset);
                if (counts.Total > 0 && (ratings is null || counts.MonthsAgo < ratings.MonthsAgo)) ratings = counts;
            }
        }

        double? mean = null;
        string? key = null;
        int? analysts = null;
        decimal? tMean = null, tMedian = null, tLow = null, tHigh = null;
        if (r.TryGetProperty("financialData", out var fd) && fd.ValueKind == JsonValueKind.Object)
        {
            mean = Raw(fd, "recommendationMean") is { } m and > 0 ? m : null;
            // Without an average the label is a placeholder (e.g. "strong_buy" with mean 0 and no analysts).
            key = mean is not null && Str(fd, "recommendationKey") is { } k && k != "none" ? k : null;
            analysts = Raw(fd, "numberOfAnalystOpinions") is { } n and > 0 ? (int)n : null;
            (tMean, tMedian, tLow, tHigh) = (Money(fd, "targetMeanPrice"), Money(fd, "targetMedianPrice"), Money(fd, "targetLowPrice"), Money(fd, "targetHighPrice"));
        }

        var changes = new List<ProviderRatingChange>();
        if (r.TryGetProperty("upgradeDowngradeHistory", out var ud) && ud.TryGetProperty("history", out var hist) && hist.ValueKind == JsonValueKind.Array)
        {
            foreach (var h in hist.EnumerateArray())
            {
                if (Str(h, "firm") is not { Length: > 0 } firm || !h.TryGetProperty("epochGradeDate", out var e) || !e.TryGetInt64(out var epoch)) continue;
                decimal? Target(string name) => h.TryGetProperty(name, out var p) && p.TryGetDouble(out var v) && v > 0 ? (decimal)v / divisor : null;
                changes.Add(new ProviderRatingChange(DateTimeOffset.FromUnixTimeSeconds(epoch).UtcDateTime, firm,
                    Blank(Str(h, "fromGrade")), Blank(Str(h, "toGrade")), Blank(Str(h, "action")), Blank(Str(h, "priceTargetAction")),
                    Target("currentPriceTarget"), Target("priorPriceTarget")));
            }
        }

        var found = ratings is not null || mean is not null || key is not null || tMean is not null || tLow is not null || tHigh is not null || changes.Count > 0;
        return found
            ? new ProviderAnalystData(true, ratings, mean, key, analysts, tMean, tMedian, tLow, tHigh, currency, changes)
            : ProviderAnalystData.None("the source has no analyst data for this listing.");
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static int Int(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.TryGetInt32(out var i) ? Math.Max(0, i) : 0;

    /// <summary>A number given as <c>{"raw": 1.2, "fmt": "1.20"}</c> or plain; null when absent or not finite.</summary>
    private static double? Raw(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Object && v.TryGetProperty("raw", out var raw)) v = raw;
        return v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) && double.IsFinite(d) ? d : null;
    }
}

/// <summary>
/// Deterministic simulated analyst data for tests and the e2e stack only (never enabled in development or production).
/// Symbols containing "FAIL" throw, "MISSING" have none; US symbols (no suffix) also get three rating changes.
/// </summary>
public sealed class MockAnalystProvider(IOptions<MockAnalystOptions> options) : IAnalystDataProvider
{
    private int _calls;

    public string Name => "MockAnalyst";
    public string SourceName => "Simulated analyst data (tests only)";
    public bool IsConfigured => options.Value.Enabled;
    public bool IsSimulated => true;
    public int Calls => _calls;

    public Task<ProviderAnalystData> GetAsync(string symbol, CancellationToken ct)
    {
        Interlocked.Increment(ref _calls);
        if (symbol.Contains("FAIL", StringComparison.OrdinalIgnoreCase)) throw new AnalystDataProviderException(Name, "Simulated provider failure.");
        if (symbol.Contains("MISSING", StringComparison.OrdinalIgnoreCase)) return Task.FromResult(ProviderAnalystData.None("Simulated: no analyst data."));
        var seed = symbol.Sum(c => c);
        var counts = new ProviderRatingCounts(2 + seed % 5, 6 + seed % 7, 5 + seed % 4, seed % 3, seed % 2);
        var total = counts.StrongBuy + counts.Buy + counts.Hold + counts.Sell + counts.StrongSell;
        var mean = (1.0 * counts.StrongBuy + 2.0 * counts.Buy + 3.0 * counts.Hold + 4.0 * counts.Sell + 5.0 * counts.StrongSell) / total;
        var key = mean < 1.5 ? "strong_buy" : mean < 2.5 ? "buy" : mean < 3.5 ? "hold" : "underperform";
        var basis = 50m + seed % 200;
        var changes = symbol.Contains('.') ? [] : new List<ProviderRatingChange>
        {
            new(new DateTime(2026, 11, 20, 12, 0, 0, DateTimeKind.Utc), "Simulated Research", "Hold", "Buy", "up", "Raises", basis * 1.2m, basis * 1.1m),
            new(new DateTime(2026, 10, 5, 12, 0, 0, DateTimeKind.Utc), "Example Securities", "Buy", "Buy", "main", "Maintains", basis * 1.15m, basis * 1.15m),
            new(new DateTime(2026, 8, 1, 12, 0, 0, DateTimeKind.Utc), "Sample Capital", null, "Hold", "init", "Announces", basis, null),
        };
        return Task.FromResult(new ProviderAnalystData(true, counts, Math.Round(mean, 4), key, total,
            basis * 1.1m, basis * 1.08m, basis * 0.8m, basis * 1.4m, Markets.ListingCurrency(symbol), changes));
    }
}
