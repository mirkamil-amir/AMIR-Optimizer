using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PortfolioOptimizer.Application.Common;
using PortfolioOptimizer.Application.MarketData;

namespace PortfolioOptimizer.Infrastructure.MarketData;

public sealed class ScheduledStockLabelOptions
{
    public const string Section = "MarketData:Labels:ScheduledRefresh";

    /// <summary>Recompute every company's labels in the background (off in tests and on the e2e stack).</summary>
    public bool Enabled { get; set; } = true;
    /// <summary>Wait after start, so start-up work and the first fundamentals refresh go first.</summary>
    public int InitialDelaySeconds { get; set; } = 300;
    /// <summary>How often to recompute (prices and valuation figures change daily).</summary>
    public int IntervalHours { get; set; } = 12;
}

/// <summary>
/// Recomputes the stock labels (AMIR-65, <see cref="StockLabelService.RecomputeAsync"/>) shortly after start and then every
/// <see cref="ScheduledStockLabelOptions.IntervalHours"/> hours from the stored prices and company figures. A failed run
/// keeps the previous labels.
/// </summary>
public sealed class ScheduledStockLabelRefresh(IServiceScopeFactory scopes, IOptions<ScheduledStockLabelOptions> options,
    TimeProvider clock, ILogger<ScheduledStockLabelRefresh> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var o = options.Value;
        if (!o.Enabled) return;
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(Math.Max(0, o.InitialDelaySeconds)), clock, stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    await scope.ServiceProvider.GetRequiredService<StockLabelService>().RecomputeAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException && ExceptionFilters.IsRecoverable(ex))
                {
                    logger.LogWarning(ex, "Scheduled stock label computation failed; the previous labels stay.");
                }
                await Task.Delay(TimeSpan.FromHours(Math.Max(1, o.IntervalHours)), clock, stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Shutting down.
        }
    }
}
