using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PortfolioOptimizer.Application.Common;
using PortfolioOptimizer.Application.Dtos;
using PortfolioOptimizer.Application.MarketData;
using PortfolioOptimizer.Domain;
using PortfolioOptimizer.Infrastructure.Persistence;

namespace PortfolioOptimizer.IntegrationTests;

/// <summary>
/// Stock labels (AMIR-65): stored figures and prices of a test market → recomputation → label counts, list filter, the
/// labels of one stock, and authorization.
/// </summary>
public sealed class StockLabelTests : IAsyncLifetime
{
    private const string Market = "XT";
    private ApiFactory _factory = null!;
    private HttpClient _admin = null!;
    private HttpClient _user = null!;

    public async Task InitializeAsync()
    {
        _factory = await ApiFactory.CreateAsync();
        _admin = await _factory.CreateAdminSessionAsync();
        (_user, _) = await _factory.CreateApprovedUserAsync(_admin);
        await SeedAsync();
    }

    public async Task DisposeAsync()
    {
        _user.Dispose();
        _admin.Dispose();
        await _factory.DisposeAsync();
        await _factory.DeleteDatabaseAsync();
    }

    /// <summary>
    /// Twelve companies of market XT: a higher number is larger, cheaper (lower P/B and P/E), pays more dividends and has a
    /// stronger, more volatile price; XT1 pays no dividend. Figures in USD (converted to EUR with simulated rates).
    /// </summary>
    private async Task SeedAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var now = DateTime.UtcNow;
        for (var i = 1; i <= 12; i++)
        {
            var asset = new Asset { Symbol = $"XT{i}", Name = $"Test company {i}", Country = Market, Currency = "USD", Sector = i % 2 == 0 ? "Utilities" : "Information Technology" };
            db.Assets.Add(asset);
            await db.SaveChangesAsync();
            FundamentalFact Fact(string concept, string period, DateOnly end, decimal value, string? ccy = "USD") => new()
            {
                AssetId = asset.Id, Source = "MockFundamentals", Concept = concept, PeriodType = period, PeriodEnd = end, Value = value,
                Currency = ccy, RetrievedAtUtc = now, FirstSeenAtUtc = now,
            };
            var y0 = today.AddDays(-200);
            db.FundamentalFacts.AddRange(
                Fact("MarketCap", "TTM", today.AddDays(-5), i * 1_000_000_000m),
                Fact("PbRatio", "TTM", today.AddDays(-5), 13 - i, null),
                Fact("PeRatio", "TTM", today.AddDays(-5), 26m - 2m * i, null),
                Fact("CashDividendsPaid", "TTM", today.AddDays(-60), i == 1 ? 0 : -(decimal)i * i * 10_000_000m),
                Fact("NetIncome", "FY", y0, 100_000_000m), Fact("NetIncome", "FY", y0.AddDays(-365), 90_000_000m),
                Fact("NetIncome", "FY", y0.AddDays(-730), 80_000_000m),
                Fact("StockholdersEquity", "FY", y0, 1_000_000_000m), Fact("StockholdersEquity", "FY", y0.AddDays(-365), 1_000_000_000m),
                Fact("TotalDebt", "FY", y0, i * 100_000_000m));
            for (var d = 0; d < 260; d++)
            {
                var close = 100 * Math.Exp(d * 0.001 * i) * (d % 2 == 0 ? 1 : 1 + 0.002 * i);
                db.HistoricalPrices.Add(new HistoricalPrice
                {
                    AssetId = asset.Id, Date = today.AddDays(d - 259), Close = (decimal)close, AdjustedClose = (decimal)close,
                    Source = "Mock", IsSimulated = true, RetrievedAtUtc = now,
                });
            }
        }
        await db.SaveChangesAsync();
    }

    private async Task<T> Get<T>(HttpClient client, string url) => await (await client.GetAsync(url)).EnsureStatus(HttpStatusCode.OK).ReadAsync<T>();

    private async Task<List<string>> Symbols(string labels) =>
        (await Get<PagedResult<StockListItemDto>>(_user, $"/api/v1/stocks?country={Market}&pageSize=50&{labels}")).Items.Select(s => s.Symbol).Order().ToList();

    [Fact]
    public async Task Recompute_LabelsTheMarket_FilterCountsAndStockPage()
    {
        var before = await Get<StockLabelsDto>(_user, "/api/v1/stocks/XT12/labels");
        Assert.Equal("NotComputed", before.Status);

        var run = await (await _admin.PostAsync("/api/v1/admin/stock-labels/recompute", null)).EnsureStatus(HttpStatusCode.OK).ReadAsync<StockLabelRunResult>();
        Assert.True(run.Companies >= 12);

        // Style: P/B and P/E fall with the number; percentile (rank − 1) / 11 ≥ 0.7 → XT9–XT12 Value, ≤ 0.3 → XT1–XT4 Growth.
        Assert.Equal(["XT10", "XT11", "XT12", "XT9"], await Symbols("label=Value"));
        Assert.Equal(["XT1", "XT2", "XT3", "XT4"], await Symbols("label=growth"));
        // Momentum and volatility rise with the number.
        Assert.Equal(["XT10", "XT11", "XT12", "XT9"], await Symbols("label=High%20momentum"));
        Assert.Equal(["XT1", "XT2", "XT3", "XT4"], await Symbols("label=Low%20volatility"));
        Assert.Equal(["XT1"], await Symbols("label=No%20dividend"));
        // Any label of a dimension, and every dimension: (Value or Growth) and Defensive (even numbers: Utilities).
        Assert.Equal(["XT10", "XT12", "XT2", "XT4"], await Symbols("label=Value&label=Growth&label=Defensive"));
        // Size: caps 1…12 bn of 78 bn; larger companies' share < 70 % → Large: XT12…XT7 (before XT7: 50/78, before XT6: 57/78).
        var large = await Symbols("label=Large%20cap");
        Assert.Equal(["XT10", "XT11", "XT12", "XT7", "XT8", "XT9"], large);
        // Blue chips: large and profitable in three years.
        Assert.Equal(large, await Symbols("label=Blue%20chip"));

        var summary = await Get<StockLabelSummaryDto>(_user, $"/api/v1/stocks/labels?country={Market}");
        Assert.NotNull(summary.ComputedAtUtc);
        Assert.Equal(4, summary.Labels.Single(l => l.Label == "Value").Count);
        Assert.Equal(6, summary.Labels.Single(l => l.Label == "Defensive").Count);
        Assert.Equal(StockLabelCatalog.Dimensions.Sum(d => d.Labels.Count), summary.Labels.Count);

        var page = await Get<PagedResult<StockListItemDto>>(_user, $"/api/v1/stocks?country={Market}&search=XT12");
        var xt12Labels = page.Items.Single(s => s.Symbol == "XT12").Labels!;
        Assert.Equal("Value", xt12Labels[0]); // dimension order: Style first
        Assert.Contains("Large cap", xt12Labels);
        Assert.Contains("Defensive", xt12Labels);

        var stock = await Get<StockLabelsDto>(_user, "/api/v1/stocks/xt12/labels");
        Assert.Equal("Available", stock.Status);
        Assert.Equal(8, stock.Dimensions.Count);
        var style = stock.Dimensions.Single(d => d.Dimension == "Style");
        Assert.Equal("Value", style.Label);
        Assert.Equal(Market, style.PeerGroup);
        Assert.Equal(12, style.PeerCount);
        Assert.Equal(1, style.Percentile!.Value, 9);
        Assert.Contains("XT", style.Explanation);
        Assert.True(stock.Dimensions.Single(d => d.Dimension == "Momentum").IsSimulated);
        var dividend = stock.Dimensions.Single(d => d.Dimension == "Dividend");
        Assert.Equal("High dividend", dividend.Label);
        Assert.True(dividend.Value > 0); // 1.44 bn USD ÷ 12 bn USD, both converted to EUR at their dates

        // Cross-filtered counts: each group applies the other filters but not its own ticks.
        int Count(IReadOnlyList<FacetCountDto> list, string key) => list.SingleOrDefault(x => x.Key == key)?.Count ?? 0;
        var value = await Get<StockFacetsDto>(_user, $"/api/v1/stocks/facets?country={Market}&label=Value");
        Assert.Equal(4, value.Total);                                  // XT9–XT12
        Assert.Equal(2, Count(value.Sectors, "Utilities"));            // XT10, XT12
        Assert.Equal(2, Count(value.Sectors, "Information Technology"));
        Assert.Equal(4, Count(value.Labels, "Growth"));                // own dimension ignores the Value tick
        Assert.Equal(4, Count(value.Labels, "Large cap"));             // other dimensions apply it: XT9–XT12 are all large
        Assert.Equal(0, Count(value.Labels, "Mid cap"));
        Assert.Equal(4, Count(value.Markets, Market));                 // markets apply the label, not the market tick
        Assert.Equal(4, value.MarketTotal);
        var utilities = await Get<StockFacetsDto>(_user, $"/api/v1/stocks/facets?country={Market}&sector=Utilities");
        Assert.Equal(6, utilities.Total);
        Assert.Equal(6, Count(utilities.Sectors, "Information Technology")); // own group ignores the sector tick
        Assert.Equal(2, Count(utilities.Labels, "Value"));             // XT10, XT12
        Assert.Equal(6, Count(utilities.Markets, Market));
        var listed = await Get<PagedResult<StockListItemDto>>(_user, $"/api/v1/stocks?country={Market}&sector=Utilities&label=Value");
        Assert.Equal((await Get<StockFacetsDto>(_user, $"/api/v1/stocks/facets?country={Market}&sector=Utilities&label=Value")).Total, listed.TotalCount);

        // Recomputing replaces the labels (one row per company and dimension).
        await (await _admin.PostAsync("/api/v1/admin/stock-labels/recompute", null)).EnsureStatus(HttpStatusCode.OK).ReadAsync<StockLabelRunResult>();
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var id = await db.Assets.Where(a => a.Symbol == "XT12").Select(a => a.Id).SingleAsync();
        Assert.Equal(8, await db.StockClassifications.CountAsync(c => c.AssetId == id));
    }

    [Fact]
    public async Task UnknownLabel_Etf_UnknownStock_AndAuthorization()
    {
        (await _user.GetAsync($"/api/v1/stocks?label=Cheap")).EnsureStatus(HttpStatusCode.BadRequest);
        (await _user.GetAsync("/api/v1/stocks/NOSUCHSTOCK/labels")).EnsureStatus(HttpStatusCode.NotFound);
        (await _user.PostAsync("/api/v1/admin/stock-labels/recompute", null)).EnsureStatus(HttpStatusCode.Forbidden);
        using var anonymous = _factory.CreateSession();
        (await anonymous.GetAsync("/api/v1/stocks/labels")).EnsureStatus(HttpStatusCode.Unauthorized);
        (await anonymous.GetAsync("/api/v1/stocks/XT1/labels")).EnsureStatus(HttpStatusCode.Unauthorized);

        using var scope = _factory.Services.CreateScope();
        var etf = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Assets.Where(a => a.AssetType == AssetType.Etf).Select(a => a.Symbol).FirstOrDefaultAsync();
        if (etf is not null) Assert.Equal("NotApplicable", (await Get<StockLabelsDto>(_user, $"/api/v1/stocks/{etf}/labels")).Status);
    }
}
