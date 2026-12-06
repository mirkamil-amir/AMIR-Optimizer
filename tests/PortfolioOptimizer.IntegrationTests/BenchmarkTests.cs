using System.Net;
using PortfolioOptimizer.Application.Dtos;
using PortfolioOptimizer.Domain;

namespace PortfolioOptimizer.IntegrationTests;

/// <summary>
/// Benchmarks (D-86): every index and ETF of the catalogue, never a single stock – listed with what they track and are used
/// for, enforced on the server wherever a benchmark is chosen.
/// </summary>
public sealed class BenchmarkTests(BenchmarkTests.Shared shared) : IClassFixture<BenchmarkTests.Shared>, IAsyncLifetime
{
    public sealed class Shared : SharedApi
    {
        protected override Task SeedAsync(HttpClient admin) => SyncAsync(admin, 1, "AAPL", "MSFT", "SPY", "QQQ");
    }

    private readonly ApiFactory _factory = shared.Factory;
    private HttpClient _admin = null!;
    private HttpClient _alice = null!;
    private HttpClient _bob = null!;

    public async Task InitializeAsync()
    {
        _admin = await _factory.CreateAdminSessionAsync();
        (_alice, _) = await _factory.CreateApprovedUserAsync(_admin);
        (_bob, _) = await _factory.CreateApprovedUserAsync(_admin);
    }

    public Task DisposeAsync()
    {
        _alice.Dispose();
        _bob.Dispose();
        _admin.Dispose();
        return Task.CompletedTask;
    }

    private Task<HttpResponseMessage> CreatePortfolioAsync(HttpClient client, string benchmark) =>
        client.PostJsonAsync("/api/v1/portfolios", new CreatePortfolioRequest
        {
            Name = $"Bench {benchmark}",
            InitialInvestment = 10_000m,
            BaseCurrency = "USD",
            Settings = new PortfolioSettingsDto { Universe = ["AAPL", "MSFT"], MaxWeight = 0.6, BenchmarkSymbol = benchmark },
        });

    [Fact]
    public async Task List_HasOnlyIndexesAndEtfs_WithWhatTheyTrackAndAreUsedFor()
    {
        using var anonymous = _factory.CreateSession();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/v1/benchmarks")).StatusCode);

        var list = await (await _alice.GetAsync("/api/v1/benchmarks")).ReadAsync<List<BenchmarkDto>>();
        Assert.DoesNotContain(list, b => b.AssetType == AssetType.Equity);
        Assert.Contains(list, b => b.AssetType == AssetType.Index);

        var spy = Assert.Single(list, b => b.Symbol == "SPY");
        Assert.Equal("S&P 500 – 500 large US companies", spy.Tracks);
        Assert.Contains("S&P 500", spy.BenchmarkOf);
        Assert.True(spy.IsDefault);
        Assert.True(spy.HasPrices);

        var qqq = Assert.Single(list, b => b.Symbol == "QQQ");
        Assert.Equal("NASDAQ-100 – the 100 largest non-financial companies on Nasdaq", qqq.Tracks);
        Assert.Empty(qqq.BenchmarkOf);   // a benchmark choice, not a market's benchmark

        var dax = Assert.Single(list, b => b.Symbol == "^GDAXI");
        Assert.StartsWith("DAX – the 40 largest companies", dax.Tracks);   // indexes state what they track too
        Assert.Equal(["DAX 40", "DAX 30 (historical)"], dax.BenchmarkOf);
        Assert.Empty(Assert.Single(list, b => b.Symbol == "XU030.IS").BenchmarkOf);   // BIST 30: benchmark only
        Assert.Contains(list, b => b.Symbol == "^DJI" && b.AssetType == AssetType.Index && b.Currency == "USD");
        Assert.Contains(list, b => b.Symbol == "^STOXX50E" && b.Currency == "EUR");
    }

    [Fact]
    public async Task MyPortfolios_CountsOnlyTheCallersOwnPortfolios()
    {
        Assert.Equal(HttpStatusCode.Created, (await CreatePortfolioAsync(_alice, "QQQ")).StatusCode);
        var alice = await (await _alice.GetAsync("/api/v1/benchmarks")).ReadAsync<List<BenchmarkDto>>();
        var bob = await (await _bob.GetAsync("/api/v1/benchmarks")).ReadAsync<List<BenchmarkDto>>();
        Assert.Equal(1, alice.Single(b => b.Symbol == "QQQ").MyPortfolios);
        Assert.Equal(0, bob.Single(b => b.Symbol == "QQQ").MyPortfolios);
    }

    [Fact]
    public async Task ASingleStock_IsRejectedWhereverABenchmarkIsChosen()
    {
        var created = await CreatePortfolioAsync(_alice, "AAPL");
        Assert.Equal(HttpStatusCode.BadRequest, created.StatusCode);
        Assert.Contains("single stock", await created.Content.ReadAsStringAsync());

        var portfolio = await (await CreatePortfolioAsync(_alice, "^GDAXI")).ReadAsync<PortfolioDto>();
        var update = await _alice.PutJsonAsync($"/api/v1/portfolios/{portfolio.Id}",
            new UpdatePortfolioRequest { Name = portfolio.Name, Settings = portfolio.Settings with { BenchmarkSymbol = "MSFT" } });
        Assert.Equal(HttpStatusCode.BadRequest, update.StatusCode);

        // An optimization with a stock benchmark fails before anything runs.
        var run = await _alice.PostJsonAsync($"/api/v1/portfolios/{portfolio.Id}/optimization-runs",
            new RunOptimizationRequest { Settings = portfolio.Settings with { BenchmarkSymbol = "MSFT" }, PersistSettings = false, Draft = true });
        Assert.Equal(HttpStatusCode.BadRequest, run.StatusCode);
        Assert.Contains("single stock", await run.Content.ReadAsStringAsync());

        // The default benchmark (administrators): a stock is refused, an ETF accepted.
        var settings = await (await _admin.GetAsync("/api/v1/settings")).ReadAsync<SettingsDto>();
        UpdateSettingsRequest With(string benchmark) => new()
        {
            ActiveProvider = settings.ActiveProvider, DefaultCurrency = settings.DefaultCurrency, DefaultRiskFreeRate = settings.DefaultRiskFreeRate,
            DefaultBenchmark = benchmark, StalePriceDays = settings.StalePriceDays,
        };
        Assert.Equal(HttpStatusCode.BadRequest, (await _admin.PutJsonAsync("/api/v1/settings", With("AAPL"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _admin.PutJsonAsync("/api/v1/settings", With("QQQ"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _admin.PutJsonAsync("/api/v1/settings", With(settings.DefaultBenchmark))).StatusCode);
    }

    [Fact]
    public async Task IndexNames_ResolveByTicker_SoPagesShowNamesFirst()
    {
        var found = await (await _alice.GetAsync("/api/v1/stocks?symbols=^GDAXI,^DJI&pageSize=10")).ReadAsync<PagedResult<StockListItemDto>>();
        Assert.Equal("DAX index (performance)", Assert.Single(found.Items, s => s.Symbol == "^GDAXI").Name);
        Assert.Equal("Dow Jones Industrial Average", Assert.Single(found.Items, s => s.Symbol == "^DJI").Name);
    }

    [Fact]
    public async Task AddAsset_AnEtfStatesWhatItTracks_AnIndexNeedsAKnownMarket()
    {
        var noTracks = await _admin.PostJsonAsync("/api/v1/assets", new CreateAssetRequest { Symbol = "MDY", AssetType = AssetType.Etf });
        Assert.Equal(HttpStatusCode.BadRequest, noTracks.StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await _admin.PostJsonAsync("/api/v1/assets",
            new CreateAssetRequest { Symbol = "MDY", AssetType = AssetType.Etf, Tracks = "S&P MidCap 400" })).StatusCode);
        var list = await (await _admin.GetAsync("/api/v1/benchmarks")).ReadAsync<List<BenchmarkDto>>();
        Assert.Equal("S&P MidCap 400", list.Single(b => b.Symbol == "MDY").Tracks);

        var unknownIndex = await _admin.PostJsonAsync("/api/v1/assets", new CreateAssetRequest { Symbol = "^XYZ", AssetType = AssetType.Index });
        Assert.Equal(HttpStatusCode.BadRequest, unknownIndex.StatusCode);
    }
}
