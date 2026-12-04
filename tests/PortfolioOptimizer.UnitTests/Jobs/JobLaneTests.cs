using PortfolioOptimizer.Application.Abstractions;
using PortfolioOptimizer.Infrastructure.Jobs;

namespace PortfolioOptimizer.UnitTests.Jobs;

/// <summary>The worker's lanes (owner, 2026-12-04): downloads, ML training and analyses no longer wait for each other.</summary>
public class JobLaneTests
{
    [Theory]
    [InlineData(BackgroundJobKind.MarketDataSync, JobLane.Data)]
    [InlineData(BackgroundJobKind.QuoteRefresh, JobLane.Data)]
    [InlineData(BackgroundJobKind.MlExperiment, JobLane.Training)]
    [InlineData(BackgroundJobKind.Backtest, JobLane.Analysis)]
    [InlineData(BackgroundJobKind.StrategyComparison, JobLane.Analysis)]
    public void EveryKind_HasItsLane(BackgroundJobKind kind, JobLane lane) => Assert.Equal(lane, JobLanes.Of(kind));

    [Fact]
    public void EveryKind_IsMapped() =>
        Assert.All(Enum.GetValues<BackgroundJobKind>(), k => Assert.True(Enum.IsDefined(JobLanes.Of(k))));

    [Fact]
    public async Task ABacktest_IsServedWhileADownloadWaits_AndEachLaneKeepsItsOrder()
    {
        var queue = new ChannelBackgroundJobQueue();
        var sync = new BackgroundJob(BackgroundJobKind.MarketDataSync, Guid.NewGuid());
        var first = new BackgroundJob(BackgroundJobKind.Backtest, Guid.NewGuid());
        var second = new BackgroundJob(BackgroundJobKind.StrategyComparison, Guid.NewGuid());
        await queue.EnqueueAsync(sync);
        await queue.EnqueueAsync(first);
        await queue.EnqueueAsync(second);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        // Nobody reads the data lane: the analyses come out anyway, in the order they were queued.
        var analyses = queue.DequeueAllAsync(JobLane.Analysis, timeout.Token).GetAsyncEnumerator(timeout.Token);
        Assert.True(await analyses.MoveNextAsync());
        Assert.Equal(first, analyses.Current);
        Assert.True(await analyses.MoveNextAsync());
        Assert.Equal(second, analyses.Current);

        var data = queue.DequeueAllAsync(JobLane.Data, timeout.Token).GetAsyncEnumerator(timeout.Token);
        Assert.True(await data.MoveNextAsync());
        Assert.Equal(sync, data.Current);
    }

    [Fact]
    public async Task AnAnalysisThatQueuedItsOwnDownload_RunsRightAfterIt()
    {
        var queue = new ChannelBackgroundJobQueue();
        var sync = new BackgroundJob(BackgroundJobKind.MarketDataSync, Guid.NewGuid());
        var training = new BackgroundJob(BackgroundJobKind.MlExperiment, Guid.NewGuid(), JobLane.Data);
        await queue.EnqueueAsync(sync);
        await queue.EnqueueAsync(training);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var data = queue.DequeueAllAsync(JobLane.Data, timeout.Token).GetAsyncEnumerator(timeout.Token);
        Assert.True(await data.MoveNextAsync());
        Assert.Equal(sync, data.Current);
        Assert.True(await data.MoveNextAsync());
        Assert.Equal(training, data.Current);
    }
}
