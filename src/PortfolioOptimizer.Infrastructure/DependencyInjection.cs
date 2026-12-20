using PortfolioOptimizer.Application.MarketData;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Polly;
using PortfolioOptimizer.Application.Abstractions;
using PortfolioOptimizer.Application.Common;
using PortfolioOptimizer.Application.MachineLearning;
using PortfolioOptimizer.Infrastructure.Identity;
using PortfolioOptimizer.Infrastructure.ModelArtifacts;
using PortfolioOptimizer.Infrastructure.Jobs;
using PortfolioOptimizer.Infrastructure.MarketData;
using PortfolioOptimizer.Infrastructure.News;
using PortfolioOptimizer.Infrastructure.Fx;
using PortfolioOptimizer.Infrastructure.Llm;
using PortfolioOptimizer.Application.News;
using PortfolioOptimizer.Infrastructure.Persistence;

namespace PortfolioOptimizer.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<MarketDataOptions>(configuration.GetSection(MarketDataOptions.Section));
        services.Configure<QuoteRefreshOptions>(configuration.GetSection(QuoteRefreshOptions.Section));
        services.Configure<YahooFinanceOptions>(configuration.GetSection(YahooFinanceOptions.Section));
        services.Configure<AlphaVantageOptions>(configuration.GetSection(AlphaVantageOptions.Section));
        services.Configure<MockProviderOptions>(configuration.GetSection(MockProviderOptions.Section));
        services.Configure<SeedOptions>(configuration.GetSection(SeedOptions.Section));
        services.Configure<MachineLearningOptions>(configuration.GetSection(MachineLearningOptions.Section));
        services.Configure<ModelArtifactOptions>(configuration.GetSection(ModelArtifactOptions.Section));
        services.AddSingleton<IModelArtifactStore, LocalModelArtifactStore>();

        services.Configure<DatabaseOptions>(configuration.GetSection(DatabaseOptions.Section));
        var connectionString = configuration.GetConnectionString(DatabaseOptions.ConnectionStringName);
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException(
                $"Connection string '{DatabaseOptions.ConnectionStringName}' is not configured. Set ConnectionStrings__{DatabaseOptions.ConnectionStringName} " +
                "(e.g. Host=localhost;Port=5432;Database=portfolio;Username=portfolio_app;Password=...).");
        var commandTimeout = configuration.GetValue($"{DatabaseOptions.Section}:CommandTimeoutSeconds", 60);
        services.AddDbContext<AppDbContext>(o => o.UseNpgsql(connectionString, sql => sql.CommandTimeout(commandTimeout)));
        services.AddScoped<IApplicationDbContext>(sp => sp.GetRequiredService<AppDbContext>());
        services.AddScoped<DatabaseInitializer>();
        services.AddScoped<UniverseSeeder>();
        services.Configure<UniverseOptions>(configuration.GetSection(UniverseOptions.Section));
        services.AddScoped<TestDataPurger>();
        AddIdentity(services, configuration);

        AddProviderClient<YahooFinanceProvider, YahooFinanceOptions>(services, (o, c) =>
        {
            c.BaseAddress = new Uri(o.BaseUrl);
            c.Timeout = Timeout.InfiniteTimeSpan; // governed by the resilience pipeline
        }, o => o.MinRequestIntervalMs, o => o.TimeoutSeconds, o => o.MaxConcurrentRequests);

        AddProviderClient<AlphaVantageProvider, AlphaVantageOptions>(services, (o, c) =>
        {
            c.BaseAddress = new Uri(o.BaseUrl);
            c.Timeout = Timeout.InfiniteTimeSpan;
        }, o => o.MinRequestIntervalMs, o => o.TimeoutSeconds);

        services.AddSingleton<AlphaVantageQuota>();
        services.AddSingleton<MockMarketDataProvider>();
        services.AddSingleton<IMarketDataProvider>(sp => sp.GetRequiredService<MockMarketDataProvider>());
        services.AddTransient<IMarketDataProvider>(sp => sp.GetRequiredService<YahooFinanceProvider>());
        services.AddTransient<IMarketDataProvider>(sp => sp.GetRequiredService<AlphaVantageProvider>());
        services.AddScoped<IMarketDataProviderRegistry, MarketDataProviderRegistry>();

        // Exchange rates: ECB reference rates for real prices, simulated rates for simulated prices (see docs/currency.md).
        services.Configure<EcbFxOptions>(configuration.GetSection(EcbFxOptions.Section));
        AddProviderClient<EcbFxProvider, EcbFxOptions>(services, (o, c) => c.Timeout = Timeout.InfiniteTimeSpan,
            o => o.MinRequestIntervalMs, o => o.TimeoutSeconds);
        services.AddTransient<IFxRateProvider>(sp => sp.GetRequiredService<EcbFxProvider>());
        services.AddTransient<YahooFxProvider>(); // AMIR-80: currencies the ECB does not publish
        services.AddTransient<IFxRateProvider>(sp => sp.GetRequiredService<YahooFxProvider>());
        services.AddSingleton<MockFxProvider>();
        services.AddSingleton<IFxRateProvider>(sp => sp.GetRequiredService<MockFxProvider>());

        // Matrix Pilot's chat model (D-88): OpenAI with tool calling; Mock = test script; anything else = unavailable.
        services.Configure<PilotModelOptions>(configuration.GetSection(PilotModelOptions.Section));
        services.Configure<Application.Pilot.PilotOptions>(configuration.GetSection(Application.Pilot.PilotOptions.Section));
        services.AddHostedService<AddedVenueLoader>(); // first: added exchanges are known before any job runs (AMIR-80)
        services.AddHostedService<PilotMaintenanceWorker>();
        services.AddSingleton<MockChatModel>();
        services.AddHttpClient("pilot-openai", c => c.Timeout = Timeout.InfiniteTimeSpan); // per-request timeout in OpenAiChatModel
        services.AddSingleton<IChatModel>(sp =>
        {
            var o = sp.GetRequiredService<IOptions<PilotModelOptions>>().Value;
            return o.Provider switch
            {
                "OpenAI" => new OpenAiChatModel(sp.GetRequiredService<IHttpClientFactory>().CreateClient("pilot-openai"), o,
                    sp.GetRequiredService<ILogger<OpenAiChatModel>>()),
                "Mock" => sp.GetRequiredService<MockChatModel>(),
                _ => new DisabledChatModel(),
            };
        });
        services.AddSingleton<MockWebSearch>();
        services.AddSingleton<IWebSearch>(sp =>
        {
            var o = sp.GetRequiredService<IOptions<PilotModelOptions>>().Value;
            return o.Provider switch
            {
                "OpenAI" => new OpenAiWebSearch(sp.GetRequiredService<IHttpClientFactory>().CreateClient("pilot-openai"), o,
                    sp.GetRequiredService<ILogger<OpenAiWebSearch>>()),
                "Mock" => sp.GetRequiredService<MockWebSearch>(),
                _ => new DisabledWebSearch(),
            };
        });

        // Shared language model (optional; not used by any feature right now, D-88).
        services.Configure<LanguageModelOptions>(configuration.GetSection(LanguageModelOptions.Section));
        services.AddSingleton<MockLanguageModel>();
        services.AddHttpClient(GeminiLanguageModel.HttpClientName, c =>
        {
            c.BaseAddress = new Uri("https://generativelanguage.googleapis.com/");
            c.Timeout = Timeout.InfiniteTimeSpan; // per-request timeout in GeminiLanguageModel
        });
        services.AddSingleton<ILanguageModel>(sp =>
        {
            var o = sp.GetRequiredService<IOptions<LanguageModelOptions>>().Value;
            return o.Provider switch
            {
                "Anthropic" => ActivatorUtilities.CreateInstance<AnthropicLanguageModel>(sp),
                "Gemini" => ActivatorUtilities.CreateInstance<GeminiLanguageModel>(sp),
                "Mock" => sp.GetRequiredService<MockLanguageModel>(),
                _ => new DisabledLanguageModel(),
            };
        });
        // OpenAI-compatible providers (OpenAI, Groq, …): kept for the new Matrix Pilot (D-88), which builds on them.
        services.AddHttpClient(OpenAiCompatibleLanguageModel.HttpClientName, c => c.Timeout = Timeout.InfiniteTimeSpan); // per-request timeout

        // Company descriptions: Wikipedia summary API (article from the catalogue), Yahoo Finance profile by ticker for
        // listings without an article (AMIR-62; shares the analyst provider's session), simulated provider for tests only.
        // The simulated provider is registered first so a test configuration that enables it takes precedence.
        services.Configure<WikipediaProfileOptions>(configuration.GetSection(WikipediaProfileOptions.Section));
        services.Configure<MockProfileOptions>(configuration.GetSection(MockProfileOptions.Section));
        services.Configure<YahooProfileOptions>(configuration.GetSection(YahooProfileOptions.Section));
        AddProviderClient<WikipediaProfileProvider, WikipediaProfileOptions>(services, (o, c) => c.Timeout = Timeout.InfiniteTimeSpan,
            o => o.MinRequestIntervalMs, o => o.TimeoutSeconds);
        services.AddSingleton<MockProfileProvider>();
        services.AddTransient<ICompanyProfileProvider>(sp => sp.GetRequiredService<MockProfileProvider>());
        services.AddTransient<ICompanyProfileProvider>(sp => sp.GetRequiredService<WikipediaProfileProvider>());
        services.AddTransient<ICompanyProfileProvider, YahooProfileProvider>();

        // Reported figures (fundamentals): Yahoo fundamentals time series (unofficial), simulated provider for tests only
        // (registered first so a test configuration that enables it takes precedence). Fetched by a background worker.
        services.Configure<YahooFundamentalsOptions>(configuration.GetSection(YahooFundamentalsOptions.Section));
        services.Configure<MockFundamentalsOptions>(configuration.GetSection(MockFundamentalsOptions.Section));
        AddProviderClient<YahooFundamentalsProvider, YahooFundamentalsOptions>(services, (o, c) =>
        {
            c.BaseAddress = new Uri(o.BaseUrl);
            c.Timeout = Timeout.InfiniteTimeSpan;
        }, o => o.MinRequestIntervalMs, o => o.TimeoutSeconds);
        services.AddSingleton<MockFundamentalsProvider>();
        services.AddTransient<IFundamentalsProvider>(sp => sp.GetRequiredService<MockFundamentalsProvider>());
        services.AddTransient<IFundamentalsProvider>(sp => sp.GetRequiredService<YahooFundamentalsProvider>());
        services.AddSingleton<FundamentalsRefreshWorker>();
        services.AddSingleton<IFundamentalsRefreshScheduler>(sp => sp.GetRequiredService<FundamentalsRefreshWorker>());
        services.AddHostedService(sp => sp.GetRequiredService<FundamentalsRefreshWorker>());
        services.Configure<ScheduledFundamentalsOptions>(configuration.GetSection(ScheduledFundamentalsOptions.Section));
        services.AddHostedService<ScheduledFundamentalsRefresh>();
        // Stock labels (AMIR-65): recomputed from stored prices and figures in the background.
        services.Configure<ScheduledStockLabelOptions>(configuration.GetSection(ScheduledStockLabelOptions.Section));
        services.AddHostedService<ScheduledStockLabelRefresh>();

        // Analyst data (AMIR-59, D-70): Yahoo quote summary (unofficial, cookie + crumb sent by hand, so the handler keeps no
        // cookies), simulated provider for tests only (registered first). Fetched by the fundamentals worker, refreshed daily.
        services.Configure<YahooAnalystOptions>(configuration.GetSection(YahooAnalystOptions.Section));
        services.Configure<MockAnalystOptions>(configuration.GetSection(MockAnalystOptions.Section));
        services.AddSingleton<YahooCrumbSession>();
        AddProviderClient<YahooAnalystProvider, YahooAnalystOptions>(services, (o, c) =>
        {
            c.BaseAddress = new Uri(o.BaseUrl);
            c.Timeout = Timeout.InfiniteTimeSpan;
        }, o => o.MinRequestIntervalMs, o => o.TimeoutSeconds);
        services.AddHttpClient<YahooAnalystProvider>().ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { UseCookies = false });
        services.AddSingleton<MockAnalystProvider>();
        services.AddTransient<IAnalystDataProvider>(sp => sp.GetRequiredService<MockAnalystProvider>());
        services.AddTransient<IAnalystDataProvider>(sp => sp.GetRequiredService<YahooAnalystProvider>());

        // News: Yahoo company news (unofficial), official central-bank RSS feeds, and a simulated provider for tests only.
        services.Configure<NewsOptions>(configuration.GetSection(NewsOptions.Section));
        services.Configure<YahooNewsOptions>(configuration.GetSection(YahooNewsOptions.Section));
        services.Configure<OfficialFeedOptions>(configuration.GetSection(OfficialFeedOptions.Section));
        services.Configure<MockNewsOptions>(configuration.GetSection(MockNewsOptions.Section));
        services.Configure<StatisticsFeedOptions>(configuration.GetSection(StatisticsFeedOptions.Section));
        services.Configure<SecEdgarOptions>(configuration.GetSection(SecEdgarOptions.Section));
        AddProviderClient<StatisticsFeedProvider, StatisticsFeedOptions>(services, (o, c) =>
        {
            c.Timeout = Timeout.InfiniteTimeSpan;
            c.DefaultRequestHeaders.UserAgent.ParseAdd("PortfolioOptimizer/1.0 (educational research; RSS reader)");
        }, o => o.MinRequestIntervalMs, o => o.TimeoutSeconds);
        AddProviderClient<SecEdgarProvider, SecEdgarOptions>(services, (o, c) =>
        {
            c.BaseAddress = new Uri(o.BaseUrl);
            c.Timeout = Timeout.InfiniteTimeSpan;
            // SEC fair access: the User-Agent names the operator. Without a contact the provider reports itself unconfigured
            // and is never called.
            if (!string.IsNullOrWhiteSpace(o.Contact)) c.DefaultRequestHeaders.UserAgent.TryParseAdd($"Matrix-educational-research {o.Contact.Trim()}");
        }, o => o.MinRequestIntervalMs, o => o.TimeoutSeconds);
        AddProviderClient<YahooNewsProvider, YahooNewsOptions>(services, (o, c) =>
        {
            c.BaseAddress = new Uri(o.BaseUrl);
            c.Timeout = Timeout.InfiniteTimeSpan;
            c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; PortfolioOptimizer/1.0; personal research)");
        }, o => o.MinRequestIntervalMs, o => o.TimeoutSeconds);
        AddProviderClient<OfficialFeedProvider, OfficialFeedOptions>(services, (o, c) =>
        {
            c.Timeout = Timeout.InfiniteTimeSpan;
            c.DefaultRequestHeaders.UserAgent.ParseAdd("PortfolioOptimizer/1.0 (educational research; RSS reader)");
        }, o => o.MinRequestIntervalMs, o => o.TimeoutSeconds);
        services.AddSingleton<MockNewsProvider>();
        services.AddTransient<ICompanyNewsProvider>(sp => sp.GetRequiredService<YahooNewsProvider>());
        services.AddTransient<ICompanyNewsProvider>(sp => sp.GetRequiredService<SecEdgarProvider>());
        services.AddTransient<INewsFeedProvider>(sp => sp.GetRequiredService<OfficialFeedProvider>());
        services.AddTransient<INewsFeedProvider>(sp => sp.GetRequiredService<StatisticsFeedProvider>());
        services.AddTransient<INewsFeedProvider>(sp => sp.GetRequiredService<YahooNewsProvider>());
        services.AddTransient<ICompanyNewsProvider>(sp => sp.GetRequiredService<MockNewsProvider>());
        services.AddTransient<INewsFeedProvider>(sp => sp.GetRequiredService<MockNewsProvider>());

        services.AddSingleton<IBackgroundJobQueue, ChannelBackgroundJobQueue>();
        services.AddHostedService<BackgroundJobWorker>();
        services.AddHostedService<PriceCoverageRebuildService>();
        services.AddSingleton<NewsRefreshWorker>();
        services.AddSingleton<PortfolioOptimizer.Application.News.INewsRefreshScheduler>(sp => sp.GetRequiredService<NewsRefreshWorker>());
        services.AddHostedService(sp => sp.GetRequiredService<NewsRefreshWorker>());
        services.AddHostedService<NewsScheduleWorker>();
        services.AddHostedService<ScheduledMarketDataRefresh>();

        services.AddHealthChecks().AddDbContextCheck<AppDbContext>("database", tags: ["ready"]);
        return services;
    }

    /// <summary>
    /// ASP.NET Core Identity with cookie authentication for the same-origin dashboard. API semantics: unauthenticated →
    /// 401, forbidden → 403 (no login redirects). Cookies are HttpOnly and SameSite=Strict; state-changing requests also
    /// require an antiforgery header (configured in the API).
    /// </summary>
    private static void AddIdentity(IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<AdminBootstrapOptions>(configuration.GetSection(AdminBootstrapOptions.Section));
        services.AddDataProtection().SetApplicationName("PortfolioOptimizer").PersistKeysToDbContext<AppDbContext>();
        services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
        services.AddIdentityCore<ApplicationUser>(o =>
            {
                o.User.RequireUniqueEmail = true;
                o.Password.RequiredLength = 10;
                o.Password.RequireNonAlphanumeric = false;
                o.Password.RequireUppercase = true;
                o.Password.RequireLowercase = true;
                o.Password.RequireDigit = true;
                o.Lockout.AllowedForNewUsers = true;
                o.Lockout.MaxFailedAccessAttempts = 5;
                o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                o.SignIn.RequireConfirmedAccount = false; // access is granted by administrator approval instead
            })
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<AppDbContext>()
            .AddSignInManager()
            .AddDefaultTokenProviders();

        services.ConfigureApplicationCookie(o =>
        {
            o.Cookie.Name = "po.auth";
            o.Cookie.HttpOnly = true;
            o.Cookie.SameSite = SameSiteMode.Strict;
            o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest; // HTTPS deployments get Secure cookies
            o.ExpireTimeSpan = TimeSpan.FromHours(configuration.GetValue("Authentication:SessionHours", 8));
            o.SlidingExpiration = true;
            o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; };
            o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = StatusCodes.Status403Forbidden; return Task.CompletedTask; };
        });
        // Password changes and role/status changes rotate the security stamp; other sessions re-validate within a minute.
        services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.FromMinutes(1));

        services.AddScoped<IAccountService, AccountService>();
        services.AddScoped<IUserAdministrationService, UserAdministrationService>();
        services.AddScoped<IAdminOverviewService, AdminOverviewService>();
        services.AddScoped<IAuditLog, AuditLog>();
        services.AddScoped<AdminBootstrapper>();
    }

    /// <summary>
    /// Typed HttpClient with: per-provider throttling (min interval between requests), retries with exponential backoff and
    /// jitter on 408/429/5xx and network errors (honouring Retry-After), per-attempt and total timeouts, and a circuit breaker.
    /// </summary>
    private static void AddProviderClient<TClient, TOptions>(
        IServiceCollection services,
        Action<TOptions, HttpClient> configure,
        Func<TOptions, int> minIntervalMs,
        Func<TOptions, int> timeoutSeconds,
        Func<TOptions, int>? maxConcurrent = null)
        where TClient : class
        where TOptions : class
    {
        var builder = services.AddHttpClient<TClient>((sp, client) => configure(sp.GetRequiredService<IOptions<TOptions>>().Value, client));
        builder.AddStandardResilienceHandler()
            .Configure((HttpStandardResilienceOptions o, IServiceProvider sp) =>
            {
                var opts = sp.GetRequiredService<IOptions<TOptions>>().Value;
                var attempt = TimeSpan.FromSeconds(Math.Max(5, timeoutSeconds(opts)));
                o.AttemptTimeout.Timeout = attempt;
                o.Retry.MaxRetryAttempts = 3;
                o.Retry.BackoffType = DelayBackoffType.Exponential;
                o.Retry.UseJitter = true;
                o.Retry.Delay = TimeSpan.FromSeconds(2);
                o.TotalRequestTimeout.Timeout = attempt * 5 + TimeSpan.FromSeconds(30);
                o.CircuitBreaker.SamplingDuration = attempt * 2 + TimeSpan.FromSeconds(1);
            });
        builder.AddHttpMessageHandler(sp =>
        {
            var opts = sp.GetRequiredService<IOptions<TOptions>>().Value;
            return new ThrottlingHandler(TimeSpan.FromMilliseconds(minIntervalMs(opts)), sp.GetRequiredService<TimeProvider>(),
                maxConcurrent?.Invoke(opts) ?? 1);
        });
    }
}
