using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PortfolioOptimizer.Application.Common;
using PortfolioOptimizer.Application.Pilot;

namespace PortfolioOptimizer.Infrastructure.Llm;

/// <summary>
/// Runs <see cref="PilotMaintenance"/> (AMIR-77): at start-up it marks actions a restart interrupted as failed, then cleans up
/// once shortly after start and every six hours (retention, expired actions, old usage).
/// </summary>
public sealed class PilotMaintenanceWorker(IServiceScopeFactory scopes, TimeProvider clock, ILogger<PilotMaintenanceWorker> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(6);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await RunAsync(m => m.RecoverInterruptedAsync(stoppingToken), "recovery");
            await Task.Delay(TimeSpan.FromMinutes(2), clock, stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                await RunAsync(m => m.CleanUpAsync(stoppingToken), "clean-up");
                await Task.Delay(Interval, clock, stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Shutting down.
        }
    }

    private async Task RunAsync(Func<PilotMaintenance, Task> work, string what)
    {
        try
        {
            using var scope = scopes.CreateScope();
            await work(scope.ServiceProvider.GetRequiredService<PilotMaintenance>());
        }
        catch (Exception ex) when (ex is not OperationCanceledException && ExceptionFilters.IsRecoverable(ex))
        {
            logger.LogWarning(ex, "Matrix Pilot {What} failed; it runs again later.", what);
        }
    }
}
