namespace PortfolioOptimizer.Application.Abstractions;

public enum BackgroundJobKind { MarketDataSync, Backtest, MlExperiment, StrategyComparison, QuoteRefresh }

/// <param name="Lane">Overrides the lane of the kind: an analysis that queued a download of its own runs in the data lane, right
/// after that download, so it finds the prices (D-78).</param>
public sealed record BackgroundJob(BackgroundJobKind Kind, Guid Id, JobLane? Lane = null);

/// <summary>
/// Lanes of the background worker (owner, 2026-12-04): each lane runs its jobs one at a time and in order, the lanes run side
/// by side. Downloads never hold up an analysis – a backtest, comparison or ML run uses the prices stored when it starts
/// (as it always did) – and a long ML training never holds up a backtest.
/// </summary>
public enum JobLane
{
    /// <summary>Price downloads and quote refreshes (writes shared market data).</summary>
    Data,
    /// <summary>ML Optimizations (training can take minutes).</summary>
    Training,
    /// <summary>Backtests and strategy comparisons.</summary>
    Analysis,
}

public static class JobLanes
{
    public static JobLane Of(BackgroundJobKind kind) => kind switch
    {
        BackgroundJobKind.MarketDataSync or BackgroundJobKind.QuoteRefresh => JobLane.Data,
        BackgroundJobKind.MlExperiment => JobLane.Training,
        BackgroundJobKind.Backtest or BackgroundJobKind.StrategyComparison => JobLane.Analysis,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Every job kind needs a lane."),
    };
}

/// <summary>In-process queue for long-running work (data imports, backtests) so HTTP requests return immediately; one queue per <see cref="JobLane"/>.</summary>
public interface IBackgroundJobQueue
{
    ValueTask EnqueueAsync(BackgroundJob job, CancellationToken cancellationToken = default);

    /// <summary>The jobs of one lane, in the order they were queued.</summary>
    IAsyncEnumerable<BackgroundJob> DequeueAllAsync(JobLane lane, CancellationToken cancellationToken);
}

/// <summary>
/// Queue of Matrix Pilot decision cycles. Separate from <see cref="IBackgroundJobQueue"/> so that a cycle waiting minutes for
/// model answers never holds up imports, backtests or ML runs (and vice versa).
/// </summary>
public interface IPilotCycleQueue
{
    ValueTask EnqueueAsync(Guid cycleId, CancellationToken cancellationToken = default);

    IAsyncEnumerable<Guid> DequeueAllAsync(CancellationToken cancellationToken);
}
