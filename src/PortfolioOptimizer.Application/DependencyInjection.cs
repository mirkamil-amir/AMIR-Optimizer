using Microsoft.Extensions.DependencyInjection;
using PortfolioOptimizer.Application.Administration;
using PortfolioOptimizer.Application.Analytics;
using PortfolioOptimizer.Application.Backtesting;
using PortfolioOptimizer.Application.MachineLearning;
using PortfolioOptimizer.Application.MarketData;
using PortfolioOptimizer.Application.Optimization;
using PortfolioOptimizer.Application.Portfolios;
using PortfolioOptimizer.Application.Settings;
using PortfolioOptimizer.Application.Comparisons;
using PortfolioOptimizer.Application.Trading;
using PortfolioOptimizer.Application.Watchlists;
using PortfolioOptimizer.Application.News;
using PortfolioOptimizer.Optimization;
using PortfolioOptimizer.Optimization.Backtesting;
using PortfolioOptimizer.Optimization.Portfolio;
using PortfolioOptimizer.Optimization.Solvers;

namespace PortfolioOptimizer.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddSingleton(AnalyticsConventions.Default);
        services.AddSingleton<IQuadraticProgramSolver, AdmmQpSolver>();
        services.AddSingleton<IPortfolioOptimizer, MeanVarianceOptimizer>();
        services.AddSingleton<BacktestEngine>();
        services.AddSingleton(TimeProvider.System);

        services.AddScoped<PriceQueryService>();
        services.AddScoped<Fx.FxService>();
        services.AddSingleton<Fx.FxFetchThrottle>();
        services.AddSingleton<Fx.FxDownloader>();
        services.AddScoped<MarketDataService>();
        services.AddScoped<DataReadinessService>();
        services.AddScoped<SettingsService>();
        services.AddScoped<PortfolioService>();
        services.AddScoped<PortfolioTransactionService>();
        services.AddScoped<PortfolioActivityService>();
        services.AddScoped<PortfolioValuationService>();
        services.AddScoped<OptimizationService>();
        services.AddSingleton<Common.UnsavedResults>();
        services.AddScoped<TradingService>();
        services.AddScoped<PortfolioAnalyticsService>();
        services.AddScoped<RealityCheckService>();
        services.AddScoped<BacktestService>();
        services.AddScoped<AuditQueryService>();
        services.AddScoped<CatalogueService>();
        services.AddScoped<StockDiscoveryService>();
        services.AddScoped<CompanyProfileService>();
        services.AddScoped<FundamentalsService>();
        services.AddScoped<AnalystService>();
        services.AddScoped<StockLabelService>();
        services.AddScoped<QuoteRefreshService>();
        services.AddScoped<UniverseService>();
        services.AddScoped<BenchmarkService>();
        services.AddScoped<MlDataLoader>();
        services.AddScoped<MlExperimentService>();
        services.AddScoped<MlExperimentRunner>();
        services.AddSingleton<StrategyComparisonEngine>();
        services.AddScoped<StrategyComparisonService>();
        services.AddScoped<PortfolioStrategyService>();
        services.AddScoped<StrategyComparisonRunner>();
        services.AddScoped<WatchlistService>();
        services.AddScoped<Pilot.PilotToolbox>();
        services.AddScoped<Pilot.PilotActionRunner>();
        services.AddScoped<Pilot.PilotMaintenance>();
        services.AddSingleton<Pilot.PilotRuns>();
        services.AddScoped<Pilot.PilotChatService>();
        services.AddScoped<NewsService>();
        services.AddScoped<WireFeedService>();
        // The user a background job acts for (ICurrentUser outside a request; see Api/Security/Authorization.cs).
        services.AddScoped<Common.BackgroundActor>();
        return services;
    }
}
