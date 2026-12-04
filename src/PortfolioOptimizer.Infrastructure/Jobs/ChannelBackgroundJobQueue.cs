using System.Threading.Channels;
using PortfolioOptimizer.Application.Abstractions;

namespace PortfolioOptimizer.Infrastructure.Jobs;

/// <summary>One unbounded channel per <see cref="JobLane"/>; a job goes to its own lane, else the lane of its kind.</summary>
public sealed class ChannelBackgroundJobQueue : IBackgroundJobQueue
{
    private readonly Dictionary<JobLane, Channel<BackgroundJob>> _lanes = Enum.GetValues<JobLane>()
        .ToDictionary(l => l, _ => Channel.CreateUnbounded<BackgroundJob>(new UnboundedChannelOptions { SingleReader = true }));

    public ValueTask EnqueueAsync(BackgroundJob job, CancellationToken cancellationToken = default) =>
        _lanes[job.Lane ?? JobLanes.Of(job.Kind)].Writer.WriteAsync(job, cancellationToken);

    public IAsyncEnumerable<BackgroundJob> DequeueAllAsync(JobLane lane, CancellationToken cancellationToken) =>
        _lanes[lane].Reader.ReadAllAsync(cancellationToken);
}
