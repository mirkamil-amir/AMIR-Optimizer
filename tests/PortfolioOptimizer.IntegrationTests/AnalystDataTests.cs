using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PortfolioOptimizer.Application.Dtos;
using PortfolioOptimizer.Application.MarketData;
using PortfolioOptimizer.Domain;
using PortfolioOptimizer.Infrastructure.MarketData;
using PortfolioOptimizer.Infrastructure.Persistence;

namespace PortfolioOptimizer.IntegrationTests;

/// <summary>Analyst data (AMIR-59, D-70): request → background fetch (simulated provider) → stored latest snapshot, daily refresh, rating changes kept once.</summary>
public sealed class AnalystDataTests : IAsyncLifetime
{
    private ApiFactory _factory = null!;
    private HttpClient _admin = null!;
    private HttpClient _user = null!;

    public async Task InitializeAsync()
    {
        _factory = await ApiFactory.CreateAsync();
        _admin = await _factory.CreateAdminSessionAsync();
        (_user, _) = await _factory.CreateApprovedUserAsync(_admin);
    }

    public async Task DisposeAsync()
    {
        _user.Dispose();
        _admin.Dispose();
        await _factory.DisposeAsync();
        await _factory.DeleteDatabaseAsync();
    }

    private async Task<StockAnalystDto> Get(string symbol) =>
        await (await _user.GetAsync($"/api/v1/stocks/{symbol}/analyst")).ReadAsync<StockAnalystDto>();

    /// <summary>Asks again until the stock is no longer pending (the worker fetches in the background).</summary>
    private async Task<StockAnalystDto> Settled(string symbol)
    {
        for (var i = 0; i < 100; i++)
        {
            var r = await Get(symbol);
            if (r.Status != "Pending") return r;
            await Task.Delay(100);
        }
        throw new TimeoutException("Analyst data stayed pending.");
    }

    [Fact]
    public async Task Stock_IsFetchedInTheBackground_ThenServedFromStorage_WithTheDisclaimer()
    {
        Assert.Contains((await Get("AAPL")).Status, new[] { "Pending", "Available" });
        var a = await Settled("AAPL");
        Assert.Equal("Available", a.Status);
        Assert.True(a.IsSimulated);
        Assert.Contains("not a recommendation by Matrix", a.Disclaimer);

        // Only the latest month's counts; their total is the number of analysts the simulated source reports.
        var r = a.Ratings!;
        Assert.Equal(new DateOnly(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1), r.Month);
        Assert.Equal(r.Total, a.Consensus!.AnalystCount);
        Assert.InRange(a.Consensus.Mean!.Value, 1, 5);
        Assert.Equal("USD", a.Targets!.Currency);
        Assert.True(a.Targets.Low < a.Targets.Mean && a.Targets.Mean < a.Targets.High);
        Assert.Equal(3, a.TotalChanges);
        Assert.Equal(["Simulated Research", "Example Securities", "Sample Capital"], a.Changes.Select(c => c.Firm)); // newest first
        Assert.Equal("up", a.Changes[0].Action);
        Assert.Null(a.Changes[2].PriorPriceTarget);

        var mock = _factory.Services.GetRequiredService<MockAnalystProvider>();
        var calls = mock.Calls;
        await Get("AAPL");
        await Get("aapl");
        Assert.Equal(calls, mock.Calls); // fresh data: no further provider request
    }

    [Fact]
    public async Task Missing_Failing_Etf_AndUnknown_AreReportedHonestly()
    {
        (await _admin.PostJsonAsync("/api/v1/admin/catalogue/universes/ANATEST", new ImportUniverseRequest
        {
            Csv = "symbol,name,country,currency,sector\nMISSINGQ,Missing Co,US,USD,Industrials\nFAILQ,Failing Co,US,USD,Industrials",
            Name = "Analyst test", Country = "US", Currency = "USD", Source = "integration test",
        })).EnsureStatus(HttpStatusCode.OK);

        var missing = await Settled("MISSINGQ");
        Assert.Equal("NotFound", missing.Status);
        Assert.Null(missing.Ratings);

        var failing = await Settled("FAILQ");
        Assert.Equal("Error", failing.Status);
        Assert.Contains("retried", failing.Message);

        Assert.Equal("NotApplicable", (await Get("SPY")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await _user.GetAsync("/api/v1/stocks/NOPE123/analyst")).StatusCode);
    }

    [Fact]
    public async Task StoredPlaceholder_WithoutAnalysts_IsReportedAsUnavailable()
    {
        // 4IG.BD before AMIR-61: stored as available with only the source's placeholder label "strong_buy".
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var assetId = await db.Assets.Where(a => a.Symbol == "MSFT").Select(a => a.Id).SingleAsync();
            var now = DateTime.UtcNow;
            db.AnalystSnapshots.Add(new AnalystSnapshot
            {
                AssetId = assetId, Source = _factory.Services.GetRequiredService<MockAnalystProvider>().Name,
                Status = FundamentalsFetchStatus.Available, AttemptedAtUtc = now, RetrievedAtUtc = now,
                RecommendationKey = "strong_buy", TargetCurrency = "USD",
            });
            await db.SaveChangesAsync();
        }
        var r = await Get("MSFT");
        Assert.Equal("NotFound", r.Status);
        Assert.Null(r.Consensus);
        Assert.Contains("no analyst coverage", r.Message);
    }

    [Fact]
    public async Task DailyRefresh_ReplacesTheSnapshot_AndInsertsRatingChangesOnlyOnce()
    {
        Assert.Equal("Available", (await Settled("MSFT")).Status);
        var mock = _factory.Services.GetRequiredService<MockAnalystProvider>();
        int assetId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            assetId = await db.Assets.Where(a => a.Symbol == "MSFT").Select(a => a.Id).SingleAsync();
            var snap = await db.AnalystSnapshots.SingleAsync(s => s.AssetId == assetId);
            // A day old, with outdated counts: the refresh replaces them.
            snap.AttemptedAtUtc = DateTime.UtcNow.AddDays(-1).AddMinutes(-1);
            snap.RetrievedAtUtc = snap.AttemptedAtUtc;
            snap.StrongBuy = 99;
            await db.SaveChangesAsync();
        }
        var calls = mock.Calls;
        using (var scope = _factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<AnalystService>().RefreshAsync(assetId, CancellationToken.None);
        Assert.Equal(calls + 1, mock.Calls);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var snap = await db.AnalystSnapshots.SingleAsync(s => s.AssetId == assetId);
            Assert.NotEqual(99, snap.StrongBuy);
            Assert.True(snap.RetrievedAtUtc > DateTime.UtcNow.AddMinutes(-5));
            Assert.Equal(3, await db.AnalystRatingChanges.CountAsync(c => c.AssetId == assetId)); // the same three events, not six
        }

        // Not due again within the day: no further request; the scheduled refresh skips it too.
        using (var scope = _factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<AnalystService>().RefreshAsync(assetId, CancellationToken.None);
        Assert.Equal(calls + 1, mock.Calls);
    }

    [Fact]
    public async Task ScheduledRefresh_QueuesEveryCompanyWithoutAnalystData()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var companies = await db.Assets.CountAsync(a => a.AssetType == AssetType.Equity);
        Assert.True(companies > 0);
        var queued = await scope.ServiceProvider.GetRequiredService<AnalystService>().ScheduleDueAsync(CancellationToken.None);
        Assert.InRange(queued, 1, companies);
    }

    [Fact]
    public async Task RequiresSignIn()
    {
        using var anonymous = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/v1/stocks/AAPL/analyst")).StatusCode);
    }
}
