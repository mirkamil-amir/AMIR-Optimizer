using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PortfolioOptimizer.Application.Abstractions;
using PortfolioOptimizer.Application.MarketData;

namespace PortfolioOptimizer.Infrastructure.MarketData;

/// <summary>
/// Registers the exchanges added at run time (AMIR-80) before the other hosted services start, so syncs, quotes and
/// conversions of their listings work after a restart. A database without the table yet (not migrated) is logged, not fatal.
/// </summary>
public sealed class AddedVenueLoader(IServiceScopeFactory scopes, ILogger<AddedVenueLoader> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var count = await AddedVenues.LoadAsync(scope.ServiceProvider.GetRequiredService<IApplicationDbContext>(), cancellationToken);
            if (count > 0) logger.LogInformation("Registered {Count} added exchange(s)", count);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Added exchanges could not be loaded; only the built-in exchanges are known until the next start");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
