using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PortfolioOptimizer.Application.Abstractions;
using PortfolioOptimizer.Application.Dtos;
using PortfolioOptimizer.Application.MarketData;
using PortfolioOptimizer.Domain;
using PortfolioOptimizer.Infrastructure.Persistence;

namespace PortfolioOptimizer.IntegrationTests;

/// <summary>
/// Performance changes must not change results: batched price queries equal the per-asset reference queries, the compact
/// data summary agrees with the full status, coverage counts are unchanged, and the news feed serves stored articles while due
/// sources refresh once in the background (failures are recorded, never served as articles).
/// </summary>
public sealed class DataAccessEfficiencyTests : IAsyncLifetime
{
    private readonly ControlledFeed _feed = new();
    private ApiFactory _factory = null!;
    private HttpClient _admin = null!;
    private HttpClient _user = null!;
    private static readonly string[] Symbols = ["AAPL", "MSFT", "SPY"];

    public async Task InitializeAsync()
    {
        _factory = await ApiFactory.CreateAsync(testServices: s => s.AddSingleton<INewsFeedProvider>(_feed));
        _admin = await _factory.CreateAdminSessionAsync();
        await _admin.SyncAndWaitAsync(new SyncRequest { Symbols = [.. Symbols], StartDate = DateOnly.FromDateTime(DateTime.UtcNow).AddYears(-1) });
        (_user, _) = await _factory.CreateApprovedUserAsync(_admin);
    }

    public async Task DisposeAsync()
    {
        _user.Dispose();
        _admin.Dispose();
        await _factory.DisposeAsync();
        await _factory.DeleteDatabaseAsync();
    }

    private async Task<T> WithScope<T>(Func<IServiceProvider, Task<T>> f)
    {
        using var scope = _factory.Services.CreateScope();
        return await f(scope.ServiceProvider);
    }

    /// <summary>Coverage straight from the prices (the reference the stored coverage must equal).</summary>
    private static async Task<List<PriceCoverage>> CoverageFromPricesAsync(AppDbContext db) =>
        (await db.HistoricalPrices.AsNoTracking()
            .GroupBy(p => new { p.AssetId, p.Source })
            .Select(g => new { g.Key.AssetId, g.Key.Source, Count = g.Count(), First = g.Min(p => p.Date), Last = g.Max(p => p.Date),
                Retrieved = g.Max(p => p.RetrievedAtUtc), Adjusted = g.Count(p => p.AdjustedClose != null) })
            .ToListAsync())
        .Select(x => new PriceCoverage { AssetId = x.AssetId, Source = x.Source, Observations = x.Count, FirstDate = x.First, LastDate = x.Last,
            LastRetrievedAtUtc = x.Retrieved, AdjustedObservations = x.Adjusted })
        .OrderBy(c => c.AssetId).ThenBy(c => c.Source).ToList();

    private static List<(int, string, int, DateOnly, DateOnly, DateTime, int)> Rows(IEnumerable<PriceCoverage> rows) =>
        rows.OrderBy(c => c.AssetId).ThenBy(c => c.Source)
            .Select(c => (c.AssetId, c.Source, c.Observations, c.FirstDate, c.LastDate, c.LastRetrievedAtUtc, c.AdjustedObservations)).ToList();

    [Fact]
    public async Task StoredCoverage_EqualsThePrices_AfterDownloads_AndIsRebuiltWhenPricesChangeOutsideTheApp()
    {
        await WithScope(async sp =>
        {
            var db = sp.GetRequiredService<AppDbContext>();
            // Kept by every upsert: the downloads of InitializeAsync.
            var reference = await CoverageFromPricesAsync(db);
            Assert.NotEmpty(reference);
            Assert.Equal(Rows(reference), Rows(await db.PriceCoverage.AsNoTracking().ToListAsync()));

            // Prices removed outside the application (SQL, like a manual TRUNCATE) – rolled back afterwards.
            await using var tx = await db.Database.BeginTransactionAsync();
            var victim = reference[0].AssetId;
            await db.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM "HistoricalPrices" WHERE "AssetId" = {victim}""");
            Assert.True(await db.PriceCoverage.AnyAsync(c => c.AssetId == victim)); // stale until rebuilt
            await sp.GetRequiredService<DatabaseInitializer>().RebuildPriceCoverageAsync(CancellationToken.None);
            Assert.False(await db.PriceCoverage.AnyAsync(c => c.AssetId == victim));
            Assert.Equal(Rows(await CoverageFromPricesAsync(db)), Rows(await db.PriceCoverage.AsNoTracking().ToListAsync()));
            await tx.RollbackAsync();
            return 0;
        });
    }

    [Fact]
    public async Task FullAndPerAssetRebuilds_RunConcurrently_WithoutCollision_AndEndCorrect()
    {
        // The full rebuild runs in the background after the start (AMIR-43) while downloads rewrite their assets' coverage;
        // the advisory lock serializes them. Without it, an asset's insert can hit the rows of the full rebuild.
        var ids = await WithScope(async sp => (await CoverageFromPricesAsync(sp.GetRequiredService<AppDbContext>())).Select(c => c.AssetId).Distinct().ToList());
        Assert.NotEmpty(ids);
        for (var round = 0; round < 10; round++)
        {
            var work = new List<Task<int>> { WithScope(sp => sp.GetRequiredService<AppDbContext>().RebuildPriceCoverageAsync(null, CancellationToken.None)) };
            work.AddRange(ids.Select(id => WithScope(sp => sp.GetRequiredService<AppDbContext>().RebuildPriceCoverageAsync([id], CancellationToken.None))));
            await Task.WhenAll(work); // throws on a unique violation
        }
        await WithScope(async sp =>
        {
            var db = sp.GetRequiredService<AppDbContext>();
            Assert.Equal(Rows(await CoverageFromPricesAsync(db)), Rows(await db.PriceCoverage.AsNoTracking().ToListAsync()));
            return 0;
        });
    }

    [Fact]
    public async Task Status_ListsJobsWithoutLogs_AndTheJobEndpointHasThem()
    {
        var status = await (await _user.GetAsync("/api/v1/market-data/status")).ReadAsync<MarketDataStatusDto>();
        var job = Assert.Single(status.RecentJobs, j => j.AssetsTotal == Symbols.Length);
        Assert.False(job.LogsIncluded);
        Assert.Empty(job.Logs);
        Assert.Null(job.PendingSymbols); // finished jobs name nothing as waiting

        var detail = await (await _user.GetAsync($"/api/v1/market-data/jobs/{job.Id}")).ReadAsync<SyncJobDto>();
        Assert.True(detail.LogsIncluded);
        Assert.Equal(Symbols.Order(), detail.Logs.Select(l => l.Symbol).Order());

        // The status coverage comes from the stored coverage and agrees with the prices.
        var reference = await WithScope(async sp => await CoverageFromPricesAsync(sp.GetRequiredService<AppDbContext>()));
        foreach (var c in status.Coverage.Where(c => c.Observations > 0))
        {
            var r = Assert.Single(reference, x => x.AssetId == c.AssetId && x.Source == status.ActiveProvider);
            Assert.Equal((r.Observations, r.FirstDate, r.LastDate, r.LastRetrievedAtUtc, r.AdjustedObservations == r.Observations),
                (c.Observations, c.FirstDate, c.LastDate, c.LastRetrievedAtUtc, c.HasAdjustedClose));
        }
    }

    [Fact]
    public async Task BatchedPriceQueries_EqualThePerAssetReference()
    {
        await WithScope(async sp =>
        {
            var db = sp.GetRequiredService<AppDbContext>();
            var prices = sp.GetRequiredService<PriceQueryService>();
            var source = (await db.Settings.SingleAsync()).ActiveProvider;
            var assets = await db.Assets.Where(a => Symbols.Contains(a.Symbol)).ToListAsync();
            var from = DateOnly.FromDateTime(DateTime.UtcNow).AddMonths(-6);

            // Series: full range, a date window, and the last N per asset (incl. a symbol without data).
            foreach (var (window, lastN) in new (DateOnly? From, int? LastN)[] { (null, null), (from, null), (null, 30), (from, 5) })
            {
                var batched = await prices.GetSeriesAsync([.. Symbols, "NOPE"], source, window, null, CancellationToken.None, lastN);
                Assert.Equal(Symbols.Length, batched.Count);
                foreach (var a in assets)
                {
                    var q = db.HistoricalPrices.Where(p => p.AssetId == a.Id && p.Source == source);
                    if (window is { } f) q = q.Where(p => p.Date >= f);
                    if (lastN is { } n) q = q.OrderByDescending(p => p.Date).Take(n);
                    var reference = (await q.ToListAsync()).OrderBy(p => p.Date).ToList();
                    var adjusted = reference.All(p => p.AdjustedClose.HasValue);
                    Assert.Equal(reference.Select(p => (p.Date, (double)(adjusted ? p.AdjustedClose!.Value : p.Close))),
                        batched[a.Symbol].Points.Select(p => (p.Date, p.Price)));
                    Assert.Equal(adjusted, batched[a.Symbol].UsesAdjustedClose);
                }
            }

            // Latest price per asset: the last stored close (or a newer quote).
            var latest = await prices.GetLatestPricesAsync(assets.Select(a => a.Id).ToList(), source, 5, CancellationToken.None);
            foreach (var a in assets)
            {
                var lastClose = await db.HistoricalPrices.Where(p => p.AssetId == a.Id && p.Source == source).OrderByDescending(p => p.Date).FirstAsync();
                Assert.True(latest[a.Id].PriceDate >= lastClose.Date);
                if (latest[a.Id].Origin == "Daily close") Assert.Equal(lastClose.Close, latest[a.Id].Price);
            }

            // The instruments with stored prices.
            var withPrices = await prices.AssetIdsWithPricesAsync(source, CancellationToken.None);
            var reference2 = (await db.HistoricalPrices.Where(p => p.Source == source).Select(p => p.AssetId).Distinct().ToListAsync()).ToHashSet();
            Assert.True(reference2.SetEquals(withPrices));
            Assert.Empty(await prices.AssetIdsWithPricesAsync("NoSuchSource", CancellationToken.None));
            return 0;
        });
    }

    [Fact]
    public async Task Summary_AgreesWithTheFullStatus_AndCoverageCountsAreUnchanged()
    {
        var status = await (await _user.GetAsync("/api/v1/market-data/status")).ReadAsync<MarketDataStatusDto>();
        var summary = await (await _user.GetAsync("/api/v1/market-data/summary")).ReadAsync<MarketDataSummaryDto>();
        var enabled = status.Coverage.Where(c => c.IsEnabled).ToList();
        Assert.Equal(enabled.Count(c => c.Freshness == DataFreshness.Fresh), summary.Fresh);
        Assert.Equal(enabled.Count(c => c.Freshness == DataFreshness.Stale), summary.Stale);
        Assert.Equal(enabled.Count(c => c.Freshness == DataFreshness.Missing), summary.Missing);
        Assert.Equal(enabled.Max(c => c.LastRetrievedAtUtc), summary.LastRetrievedAtUtc);
        Assert.Equal(status.ActiveProvider, summary.ActiveProvider);
        Assert.False(summary.SyncRunning);

        // Reference counts computed directly from the tables.
        var (withPrices, members, stocks) = await WithScope(async sp =>
        {
            var db = sp.GetRequiredService<AppDbContext>();
            var source = (await db.Settings.SingleAsync()).ActiveProvider;
            var ids = (await db.HistoricalPrices.Where(p => p.Source == source).Select(p => p.AssetId).Distinct().ToListAsync()).ToHashSet();
            var m = await db.IndexMemberships.Select(x => new { x.IndexCode, x.AssetId }).ToListAsync();
            var nonIndex = await db.Assets.Where(a => a.AssetType != AssetType.Index).Select(a => a.Id).ToListAsync();
            return (ids, m.ToLookup(x => x.IndexCode, x => x.AssetId), nonIndex);
        });
        Assert.NotEmpty(withPrices);
        var markets = await (await _user.GetAsync("/api/v1/markets")).ReadAsync<List<MarketDto>>();
        foreach (var index in markets.SelectMany(m => m.Indices))
        {
            Assert.Equal(members[index.Code].Count(), index.Members);
            Assert.Equal(members[index.Code].Count(withPrices.Contains), index.MembersWithPriceHistory);
        }
        var sectors = await (await _user.GetAsync("/api/v1/sectors")).ReadAsync<List<SectorDto>>();
        Assert.Equal(stocks.Count, sectors.Sum(s => s.StockCount));
        Assert.Equal(stocks.Count(withPrices.Contains), sectors.Sum(s => s.WithPriceData));
        var filtered = await (await _user.GetAsync("/api/v1/stocks?withPrices=true&pageSize=200")).ReadAsync<PagedResult<StockListItemDto>>();
        Assert.Equal(stocks.Count(withPrices.Contains), filtered.TotalCount);
    }

    [Fact]
    public async Task OldDownloadLogs_AreRemoved_ExceptEveryInstrumentsLatest()
    {
        var (removed, left) = await WithScope(async sp =>
        {
            var db = sp.GetRequiredService<AppDbContext>();
            var source = (await db.Settings.SingleAsync()).ActiveProvider;
            var aapl = await db.Assets.SingleAsync(a => a.Symbol == "AAPL");
            var old = DateTime.UtcNow.AddDays(-(MarketDataService.SyncLogRetentionDays + 10));
            // AAPL: two old logs behind the setup's recent one. Another source's old log is its instrument's latest there: kept.
            db.SyncLogs.AddRange(
                new DataSyncLog { AssetId = aapl.Id, Symbol = "AAPL", Source = source, Success = true, Message = "old 1", CompletedAtUtc = old },
                new DataSyncLog { AssetId = aapl.Id, Symbol = "AAPL", Source = source, Success = true, Message = "old 2", CompletedAtUtc = old.AddDays(1) },
                new DataSyncLog { AssetId = aapl.Id, Symbol = "AAPL", Source = "OtherSource", Success = false, Message = "only one", CompletedAtUtc = old });
            await db.SaveChangesAsync();
            var removed = await sp.GetRequiredService<MarketDataService>().PruneSyncLogsAsync(CancellationToken.None);
            return (removed, await db.SyncLogs.AsNoTracking().Where(l => l.AssetId == aapl.Id).Select(l => l.Message).ToListAsync());
        });
        Assert.Equal(2, removed);
        Assert.DoesNotContain("old 1", left);
        Assert.DoesNotContain("old 2", left);
        Assert.Contains("only one", left);
        Assert.True(left.Count >= 2); // the setup's recent log stays

        var status = await (await _admin.GetAsync("/api/v1/market-data/status")).ReadAsync<MarketDataStatusDto>();
        Assert.All(status.Coverage.Where(c => Symbols.Contains(c.Symbol)), c => Assert.True(c.LastSyncSuccess));
    }

    [Fact]
    public async Task Status_ShowsEveryInstrumentsLatestDownload_EvenBehindManyNewerLogs()
    {
        // After the setup's downloads, MSFT's next download failed, then 600 newer downloads of AAPL were logged (the page once read only the newest 500
        // log rows overall, so MSFT showed no result).
        await WithScope(async sp =>
        {
            var db = sp.GetRequiredService<AppDbContext>();
            var source = (await db.Settings.SingleAsync()).ActiveProvider;
            var aapl = await db.Assets.SingleAsync(a => a.Symbol == "AAPL");
            var msft = await db.Assets.SingleAsync(a => a.Symbol == "MSFT");
            var now = DateTime.UtcNow;
            db.SyncLogs.Add(new DataSyncLog { AssetId = msft.Id, Symbol = msft.Symbol, Source = source, Success = false, Message = "Provider error: test", CompletedAtUtc = now.AddMinutes(1) });
            db.SyncLogs.AddRange(Enumerable.Range(0, 600).Select(i => new DataSyncLog
            {
                AssetId = aapl.Id, Symbol = aapl.Symbol, Source = source, Success = true, Message = "Already up to date.", CompletedAtUtc = now.AddMinutes(2).AddSeconds(i),
            }));
            await db.SaveChangesAsync();
            return 0;
        });

        var status = await (await _admin.GetAsync("/api/v1/market-data/status")).ReadAsync<MarketDataStatusDto>();
        var msftRow = status.Coverage.Single(c => c.Symbol == "MSFT");
        Assert.False(msftRow.LastSyncSuccess);
        Assert.Equal("Provider error: test", msftRow.LastSyncMessage);
        Assert.True(status.Coverage.Single(c => c.Symbol == "AAPL").LastSyncSuccess);
        Assert.True(status.Coverage.Single(c => c.Symbol == "SPY").LastSyncSuccess);
    }

    [Fact]
    public async Task News_DueSourcesRefreshInTheBackground_OnceForConcurrentViewers()
    {
        // First visit: never fetched – fetched in the request (there is nothing stored to show yet).
        _feed.Delay = TimeSpan.FromSeconds(1);
        var first = await (await _user.GetAsync("/api/v1/news?scope=Macro")).ReadAsync<NewsFeedDto>();
        Assert.Equal(1, _feed.Calls);
        Assert.Contains(first.Items, i => i.Headline.StartsWith("Controlled feed article 1"));

        // Make the source due; a slow provider must no longer delay the page.
        _feed.Delay = TimeSpan.FromSeconds(4);
        await MakeDueAsync();
        var sw = Stopwatch.StartNew();
        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => _user.GetAsync("/api/v1/news?scope=Macro")));
        var elapsed = sw.Elapsed;
        var feeds = await Task.WhenAll(responses.Select(r => r.ReadAsync<NewsFeedDto>()));
        Assert.True(elapsed < TimeSpan.FromSeconds(3), $"5 concurrent views took {elapsed.TotalMilliseconds:0} ms (provider delay 4 s)");
        Assert.All(feeds, f => Assert.Contains(f.Items, i => i.Headline.StartsWith("Controlled feed article 1")));
        Assert.Contains(feeds, f => f.Refreshing);

        // Exactly one background fetch for all viewers; afterwards the new article is served and the flag clears.
        await WaitUntilAsync(async () => !(await (await _user.GetAsync("/api/v1/news?scope=Macro")).ReadAsync<NewsFeedDto>()).Refreshing);
        Assert.Equal(2, _feed.Calls);
        var after = await (await _user.GetAsync("/api/v1/news?scope=Macro")).ReadAsync<NewsFeedDto>();
        Assert.Contains(after.Items, i => i.Headline.StartsWith("Controlled feed article 2"));
    }

    [Fact]
    public async Task News_ABackgroundFailure_IsRecorded_AndNeverServedAsArticles()
    {
        _feed.Delay = TimeSpan.Zero;
        await _user.GetAsync("/api/v1/news?scope=Macro");
        var before = await (await _user.GetAsync("/api/v1/news?scope=Macro")).ReadAsync<NewsFeedDto>();
        _feed.Fail = true;
        await MakeDueAsync();
        await _user.GetAsync("/api/v1/news?scope=Macro");
        await WaitUntilAsync(async () =>
        {
            var f = await (await _user.GetAsync("/api/v1/news?scope=Macro")).ReadAsync<NewsFeedDto>();
            return !f.Refreshing && f.Sources.Any(s => s.Provider == ControlledFeed.Name && s.LastError is not null);
        });
        var after = await (await _user.GetAsync("/api/v1/news?scope=Macro")).ReadAsync<NewsFeedDto>();
        Assert.Equal(before.TotalCount, after.TotalCount);
        Assert.Contains("controlled failure", after.Sources.Single(s => s.Provider == ControlledFeed.Name).LastError);
    }

    private Task MakeDueAsync() => WithScope(async sp =>
    {
        var db = sp.GetRequiredService<AppDbContext>();
        return await db.NewsFetchStates.Where(s => s.Provider == ControlledFeed.Name)
            .ExecuteUpdateAsync(u => u.SetProperty(s => s.LastAttemptUtc, DateTime.UtcNow.AddHours(-2)));
    });

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        var sw = Stopwatch.StartNew();
        while (!await condition())
        {
            if (sw.Elapsed > TimeSpan.FromSeconds(30)) throw new TimeoutException("Background news refresh did not finish.");
            await Task.Delay(200);
        }
    }

    /// <summary>A feed whose latency and failure are controlled by the test; counts its calls.</summary>
    private sealed class ControlledFeed : INewsFeedProvider
    {
        public const string Name = "ControlledFeed";
        private int _calls;
        public int Calls => Volatile.Read(ref _calls);
        public TimeSpan Delay { get; set; }
        public bool Fail { get; set; }

        public NewsProviderDescriptor Descriptor { get; } = new(Name, "Controlled test feed", true, true, "Test double.", "Synthetic data – not real news.");

        public IReadOnlyList<NewsFeed> Feeds { get; } =
            [new("controlled", "Controlled Bank", "https://example.invalid/controlled", "US", NewsCategory.CentralBank, true, "Synthetic data – not real news.")];

        public async Task<IReadOnlyList<ProviderArticle>> GetFeedAsync(NewsFeed feed, CancellationToken ct)
        {
            var n = Interlocked.Increment(ref _calls);
            await Task.Delay(Delay, ct);
            if (Fail) throw new NewsProviderException(Name, "controlled failure");
            var now = DateTime.UtcNow;
            return Enumerable.Range(1, n).Select(i => new ProviderArticle(Name, $"controlled-{i}", $"https://example.invalid/controlled/{i}",
                $"Controlled feed article {i} on interest rates", "Controlled Bank", now.AddMinutes(-i), "Synthetic summary.", null, [],
                IsOfficial: true, Region: "US", SourceCategory: NewsCategory.CentralBank, IsSimulated: true)).ToList();
        }
    }
}
