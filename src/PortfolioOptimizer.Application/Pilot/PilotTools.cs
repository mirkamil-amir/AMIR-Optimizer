using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PortfolioOptimizer.Application.Abstractions;
using PortfolioOptimizer.Application.Analytics;
using PortfolioOptimizer.Application.Backtesting;
using PortfolioOptimizer.Application.Comparisons;
using PortfolioOptimizer.Application.Common;
using PortfolioOptimizer.Application.MachineLearning;
using PortfolioOptimizer.Application.MarketData;
using PortfolioOptimizer.Application.News;
using PortfolioOptimizer.Application.Optimization;
using PortfolioOptimizer.Application.Portfolios;
using PortfolioOptimizer.Application.Trading;
using PortfolioOptimizer.Application.Watchlists;
using PortfolioOptimizer.Domain;

namespace PortfolioOptimizer.Application.Pilot;

/// <summary>
/// Read: looks data up. Analyze: computes an unsaved draft (optimization, backtest) – nothing is stored (D-80). Act: prepares a
/// change (save, create, trade) that runs only after the owner confirms it in the chat (AMIR-76).
/// </summary>
public enum PilotToolKind { Read, Analyze, Act }

/// <summary>
/// One tool of Matrix Pilot: its name for the model, a plain label for the chat ("Read your portfolios"), what it does,
/// a JSON schema of its arguments, and its kind. Tools call the platform's own services as the signed-in
/// user – the same owner scoping and validation as the app – and never compute figures themselves.
/// </summary>
public sealed record PilotTool(string Name, string Label, string Description, JsonElement Parameters, PilotToolKind Kind,
    Func<JsonElement, CancellationToken, Task<object>> Run)
{
    public ChatToolDefinition Definition => new(Name, Description, Parameters);
}

/// <summary>
/// The tools of Matrix Pilot (D-88). Read (AMIR-73): portfolios and their holdings, saved optimizations, the catalogue
/// (stocks, ETFs, indexes, markets, benchmarks), prices, the watchlist and news. Analyze (AMIR-74, PilotAnalysisTools.cs):
/// check and run Math Optimizations, run ML Optimizations, backtest and compare them – always as unsaved drafts. Act (AMIR-76,
/// PilotActionTools.cs): prepare saving, a new portfolio, an Arena comparison, a trade proposal or simulated trades – each runs
/// only after the owner confirms it (PilotActionRunner). No tool
/// takes a user id; another user's portfolio or optimization id answers "not found" like the API.
/// </summary>
public sealed partial class PilotToolbox(
    PortfolioService portfolios,
    PortfolioAnalyticsService analytics,
    StockDiscoveryService stocks,
    BenchmarkService benchmarks,
    OptimizationService optimizations,
    MlExperimentService experiments,
    WatchlistService watchlist,
    NewsService news,
    BacktestService backtests,
    StrategyComparisonService comparisons,
    PortfolioStrategyService strategies,
    TradingService trading,
    IApplicationDbContext db,
    ICurrentUser currentUser,
    TimeProvider clock,
    IWebSearch web,
    FundamentalsService fundamentals,
    CompanyProfileService profiles,
    MarketDataService marketData,
    IMarketDataProviderRegistry priceProviders,
    PriceQueryService prices,
    Fx.FxService fx)
{
    // The services, for the tools in PilotAnalysisTools.cs and PilotActionTools.cs (primary-constructor parameters are only in scope here).
    private readonly PortfolioService _portfolios = portfolios;
    private readonly OptimizationService _optimizations = optimizations;
    private readonly MlExperimentService _experiments = experiments;
    private readonly BacktestService _backtests = backtests;
    private readonly StrategyComparisonService _comparisons = comparisons;
    private readonly PortfolioStrategyService _strategies = strategies;
    private readonly TradingService _trading = trading;
    private readonly IApplicationDbContext _db = db;
    private readonly ICurrentUser _user = currentUser;
    private readonly TimeProvider _clock = clock;
    private readonly IWebSearch _web = web;
    private readonly MarketDataService _marketData = marketData;
    private readonly IMarketDataProviderRegistry _priceProviders = priceProviders;
    private readonly PriceQueryService _prices = prices;
    private readonly Fx.FxService _fx = fx;
    private readonly FundamentalsService _fundamentals = fundamentals;

    private static readonly string[] Ranges = ["1M", "3M", "6M", "1Y", "5Y"];

    public IReadOnlyList<PilotTool> Tools => _tools ??= Build();
    private IReadOnlyList<PilotTool>? _tools;

    public PilotTool? Find(string name) => Tools.FirstOrDefault(t => t.Name == name);

    private List<PilotTool> Build() => [.. ReadTools(), .. ResearchTools(), .. AnalysisTools(), .. BestPortfolioTools(), .. ActionTools(), .. DataTools()];

    private List<PilotTool> ReadTools() =>
    [
        new("list_portfolios", "Read your portfolios",
            "Lists the user's portfolios with id, name, base currency, status, value, cash, number of holdings and profit or loss. Call it first when the user refers to a portfolio by name.",
            Schema(new { type = "object", properties = new { }, additionalProperties = false }), PilotToolKind.Read, ListPortfoliosAsync),
        new("get_portfolio", "Read a portfolio",
            "One portfolio: its settings (benchmark, limits, universe size), valuation summary and every holding with quantity, weight, value, unrealized return and price date.",
            Schema(new
            {
                type = "object", required = new[] { "portfolioId" }, additionalProperties = false,
                properties = new { portfolioId = new { type = "string", description = "Portfolio id from list_portfolios." } },
            }), PilotToolKind.Read, GetPortfolioAsync),
        new("search_instruments", "Search the catalogue",
            "Searches the catalogue of stocks, ETFs and indexes by name or ticker and/or filters by market (country code such as US, DE), index code and sector. Up to 25 matches in detail; with a limit above 25 (at most 100) a compact table of rows. For a list of many stocks, filter by sector, index and country in a few searches instead of searching company by company.",
            Schema(new
            {
                type = "object", additionalProperties = false,
                properties = new
                {
                    query = new { type = "string", description = "Name or ticker text, e.g. 'Siemens' or 'SAP'." },
                    country = new { type = "string", description = "Market code from list_markets, e.g. US, DE, JP." },
                    index = new { type = "string", description = "Index code from list_markets, e.g. SP500, DAX40." },
                    sector = new { type = "string", description = "Sector name, e.g. 'Information Technology'." },
                    kind = new { type = "string", @enum = new[] { "stock", "etf", "index" }, description = "Only this kind of instrument." },
                    limit = new { type = "integer", minimum = 1, maximum = 100, description = "Default 15; above 25 the result is a compact table." },
                },
            }), PilotToolKind.Read, SearchAsync),
        new("get_instrument", "Read an instrument and its prices",
            "One stock, ETF or index by its exact symbol: metadata, labels, latest stored price with date and kind, the price change over a range with a few points of its history, reported key figures (market cap, revenue, growth, P/E, ROE …, each with its date) and the stored company description with its source.",
            Schema(new
            {
                type = "object", required = new[] { "symbol" }, additionalProperties = false,
                properties = new
                {
                    symbol = new { type = "string", description = "Exact symbol incl. venue suffix, e.g. AAPL, SAP.DE, ^GDAXI." },
                    range = new { type = "string", @enum = Ranges, description = "History range, default 1Y." },
                },
            }), PilotToolKind.Read, GetInstrumentAsync),
        new("list_markets", "Read the markets",
            "The markets (country codes) with their index codes and members, and the sector names of the catalogue – the values search_instruments filters by.",
            Schema(new { type = "object", properties = new { }, additionalProperties = false }), PilotToolKind.Read, ListMarketsAsync),
        new("list_benchmarks", "Read the benchmarks",
            "Indexes and ETFs that can serve as a portfolio's benchmark, as a compact table: symbol, name, kind, currency, market, what it tracks, whether prices are stored. Filter by market or words to keep it short.",
            Schema(new
            {
                type = "object", additionalProperties = false,
                properties = new
                {
                    country = new { type = "string", description = "Market code, e.g. US, DE." },
                    query = new { type = "string", description = "Words in the symbol, name or what it tracks, e.g. semiconductor, technology." },
                },
            }), PilotToolKind.Read, ListBenchmarksAsync),
        new("list_optimizations", "Read saved optimizations",
            "The saved Math Optimizations (Solver) and ML Optimizations (Pattern) of one portfolio, newest first, with their headline figures.",
            Schema(new
            {
                type = "object", required = new[] { "portfolioId" }, additionalProperties = false,
                properties = new { portfolioId = new { type = "string", description = "Portfolio id from list_portfolios." } },
            }), PilotToolKind.Read, ListOptimizationsAsync),
        new("get_optimization", "Read a Math Optimization",
            "One saved Math Optimization by id: objective, period, settings, expected return, volatility and Sharpe ratio (in-sample estimates) and its allocation.",
            Schema(new
            {
                type = "object", required = new[] { "optimizationId" }, additionalProperties = false,
                properties = new { optimizationId = new { type = "string", description = "Id from list_optimizations (kind 'math')." } },
            }), PilotToolKind.Read, GetOptimizationAsync),
        new("get_watchlist", "Read your watchlist",
            "The user's watchlist: each instrument with its latest stored price and the change over one month.",
            Schema(new { type = "object", properties = new { }, additionalProperties = false }), PilotToolKind.Read, GetWatchlistAsync),
        new("get_news", "Read the news",
            "Recent financial news stored by Matrix: headline, publisher, date, the provider's short summary and link. Optionally for one symbol or matching a text. News is information, not a prediction.",
            Schema(new
            {
                type = "object", additionalProperties = false,
                properties = new
                {
                    symbol = new { type = "string", description = "Only news tagged with this symbol." },
                    query = new { type = "string", description = "Text in the headline or summary." },
                    days = new { type = "integer", minimum = 1, maximum = 90, description = "How many days back, default 14." },
                    limit = new { type = "integer", minimum = 1, maximum = 20 },
                },
            }), PilotToolKind.Read, GetNewsAsync),
    ];

    // ------------------------------------------------------------------ tools

    private async Task<object> ListPortfoliosAsync(JsonElement _, CancellationToken ct)
    {
        var list = await _portfolios.ListAsync(ct);
        return list.Select(p => new
        {
            p.Id, p.Name, p.BaseCurrency, p.Status, p.TotalValue, p.MarketValue, cash = p.CashBalance, p.Holdings, p.NetContributions,
            p.ProfitLoss, p.ValuationDate, p.StalePositions, p.UsesSimulatedData, p.LatestOptimizationAtUtc, p.LastTradeAtUtc,
            p.ValuationProblems,
        }).ToList();
    }

    private async Task<object> GetPortfolioAsync(JsonElement args, CancellationToken ct)
    {
        var id = RequireGuid(args, "portfolioId");
        var p = await _portfolios.GetAsync(id, ct);
        var h = await analytics.GetHoldingsAsync(id, ct);
        var s = p.Settings;
        return new
        {
            p.Id, p.Name, p.BaseCurrency, p.Status, p.Description, p.InitialInvestment,
            settings = new
            {
                benchmark = s.BenchmarkSymbol, universeSize = s.Universe.Count, universe = s.Universe.Take(60), s.Objective, s.LookbackDays,
                s.RiskFreeRate, s.MinWeight, s.MaxWeight, s.MaxHoldings, s.CashReserve, s.MaxTurnover, s.SectorLimits, s.CountryLimits, s.CurrencyLimits,
            },
            valuation = h.Summary,
            // Open positions only; closed ones (quantity 0, kept for their realized P&L) are counted.
            closedPositions = h.Holdings.Count(x => x.Quantity == 0),
            holdings = h.Holdings.Where(x => x.Quantity != 0).Select(x => new
            {
                x.Symbol, x.Name, x.Sector, x.Currency, x.Quantity, x.AverageCost, x.LatestPrice, x.PriceDate, x.PriceIsStale, x.MarketValue,
                x.Weight, x.UnrealizedPnl, x.UnrealizedReturn, x.RealizedPnl, x.TargetWeight,
            }),
        };
    }

    /// <summary>Search results per call (AMIR-78): full detail up to 25, compact rows up to 100.</summary>
    public const int MaxSearchResults = 100;
    private const int DetailedSearchResults = 25;
    /// <summary>Less stored history than a Math Optimization looks back by default (about one year of trading days).</summary>
    private const int ShortHistoryDays = 252;
    private const int CompactSearchBudget = 10_500; // characters of rows, under PilotChatService.MaxToolResultChars

    /// <summary>
    /// Markets and their indexes in short form, and the catalogue's sector names (AMIR-78): the full market list (sources,
    /// licences, descriptions) was longer than a tool result may be, so it arrived cut off.
    /// </summary>
    private async Task<object> ListMarketsAsync(JsonElement args, CancellationToken ct)
    {
        var markets = await stocks.GetMarketsAsync(ct);
        var sectors = await _db.Assets.AsNoTracking().Where(a => a.Sector != null && a.Sector != "")
            .Select(a => a.Sector!).Distinct().OrderBy(s => s).ToListAsync(ct);
        return new
        {
            markets = markets.Select(m => new
            {
                m.Country, m.Name, m.Instruments,
                indices = m.Indices.Where(i => !i.IsHistorical).Select(i => new { i.Code, i.Name, i.Currency, i.Members, withPrices = i.MembersWithPriceHistory }),
            }),
            sectors,
            note = "Filter search_instruments by country, index code and sector name exactly as written here. Themes (AI, clean energy) " +
                   "are not a sector or a field: search the sectors and indexes where such companies are and choose from the results.",
        };
    }

    private async Task<object> SearchAsync(JsonElement args, CancellationToken ct)
    {
        var kind = Str(args, "kind");
        var limit = Math.Clamp(Int(args, "limit") ?? 15, 1, MaxSearchResults);
        var sector = Str(args, "sector");
        var query = new StockQuery(
            Country: Str(args, "country")?.ToUpperInvariant(), Index: Str(args, "index"),
            Sectors: sector is null ? null : [sector], Search: Str(args, "query"),
            PageSize: kind is null ? limit : 200, IncludeIndexes: kind is null or "index");
        var page = await stocks.SearchAsync(query, ct);
        var items = page.Items.Where(i => kind switch
        {
            "stock" => i.AssetType == AssetType.Equity,
            "etf" => i.AssetType == AssetType.Etf,
            "index" => i.AssetType == AssetType.Index,
            _ => true,
        }).Take(limit).ToList();
        if (limit > DetailedSearchResults)
        {
            // A long list (AMIR-78): one compact row per instrument – every price still with its date, kind and flags – cut where
            // the result would grow past Pilot's result limit, and the model told how many it did not get.
            var rows = new List<object?[]>();
            var size = 0;
            foreach (var i in items)
            {
                var flags = string.Join(",", new[]
                {
                    i.Quote.IsStale ? "stale" : null, i.Quote.IsSimulated ? "simulated" : null, i.IsTracked ? null : "notTracked",
                    i.Observations < ShortHistoryDays ? "shortHistory" : null,
                }.OfType<string>());
                object?[] row = [i.Symbol, i.Name, Kind(i.AssetType), i.Sector, i.Exchange, i.Currency, i.Quote.Price, i.Quote.PriceDate, i.Quote.Kind.ToString(), i.Observations, flags];
                size += JsonSerializer.Serialize(row).Length + 1;
                if (size > CompactSearchBudget) break;
                rows.Add(row);
            }
            return new
            {
                matches = page.TotalCount,
                columns = new[] { "symbol", "name", "kind", "sector", "exchange", "currency", "price", "priceDate", "priceKind", "storedDays", "flags" },
                rows,
                notShown = items.Count - rows.Count > 0 ? items.Count - rows.Count : (int?)null,
                note = "Compact list sorted by symbol, not by relevance. Prices are the latest stored ones with their date and kind (not live). " +
                       "flags: shortHistory = under 252 stored days (an optimization leaves it out) – only these have short history.",
            };
        }
        return new
        {
            matches = page.TotalCount,
            items = items.Select(i => new
            {
                i.Symbol, i.Name, kind = Kind(i.AssetType), i.Sector, i.Exchange, i.Country, i.Currency, i.Indices, i.Tracks, i.IsTracked,
                price = i.Quote.Price, priceDate = i.Quote.PriceDate, priceKind = i.Quote.Kind.ToString(), stale = i.Quote.IsStale,
                simulated = i.Quote.IsSimulated, storedDays = i.Observations, i.FirstDate, i.LastDate,
            }),
        };
    }

    private async Task<object> GetInstrumentAsync(JsonElement args, CancellationToken ct)
    {
        var symbol = RequireStr(args, "symbol");
        var range = Str(args, "range")?.ToUpperInvariant() ?? "1Y";
        if (!Ranges.Contains(range)) throw new ValidationException("range", $"range must be one of {string.Join(", ", Ranges)}.");
        var detail = await stocks.GetAsync(symbol, ct);
        var history = await stocks.GetHistoryAsync(symbol, range, ct);
        var i = detail.Stock;
        var step = Math.Max(1, history.Points.Count / 12);
        object? figures = null, profile = null;
        if (i.AssetType == AssetType.Equity)
        {
            try { figures = (await fundamentals.GetAsync([i.Symbol], ct)).FirstOrDefault(); } catch (Exception ex) when (ex is not OperationCanceledException) { figures = new { status = "Unavailable" }; }
            try
            {
                var p = await profiles.GetAsync(i.Symbol, ct);
                profile = new { p.Status, p.Description, p.SourceName, p.SourceUrl, p.Licence, p.RetrievedAtUtc, note = "Quote or attribute it with its source; never rewrite it as Matrix's own text." };
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { profile = new { status = "Unavailable" }; }
        }
        return new
        {
            i.Symbol, i.Name, kind = Kind(i.AssetType), i.Sector, i.Industry, i.Exchange, i.Country, i.Currency, i.Indices, i.Tracks, i.Labels,
            latest = new { i.Quote.Price, i.Quote.PriceDate, kind = i.Quote.Kind.ToString(), i.Quote.IsStale, i.Quote.IsSimulated, i.Quote.ChangePercent },
            history = new
            {
                history.Range, history.Basis, history.BaseDate, history.BasePrice, history.EndDate, history.EndPrice, change = history.Change,
                history.Limitation, history.IsSimulated, history.AvailableFrom,
                points = history.Points.Where((_, n) => n % step == 0 || n == history.Points.Count - 1),
            },
            figures, description = profile,
        };
    }

    /// <summary>Benchmarks as compact rows (AMIR-79: the full list of 106 was cut off), optionally filtered by market and words.</summary>
    private async Task<object> ListBenchmarksAsync(JsonElement args, CancellationToken ct)
    {
        var country = Str(args, "country")?.Trim().ToUpperInvariant();
        var words = (Str(args, "query") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var list = (await benchmarks.ListAsync(ct))
            .Where(b => country is null || b.Country == country)
            .Where(b => words.All(w => $"{b.Symbol} {b.Name} {b.Tracks}".Contains(w, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        return new
        {
            matches = list.Count,
            columns = new[] { "symbol", "name", "kind", "currency", "market", "tracks", "pricesStored", "default" },
            rows = list.Select(b => new object?[] { b.Symbol, b.Name, Kind(b.AssetType), b.Currency, b.Country, b.Tracks is { Length: > 90 } t ? t[..90] + "…" : b.Tracks, b.HasPrices, b.IsDefault }),
        };
    }

    private async Task<object> ListOptimizationsAsync(JsonElement args, CancellationToken ct)
    {
        var id = RequireGuid(args, "portfolioId");
        await _portfolios.GetAsync(id, ct); // owner check first: another user's id → not found
        var math = await _optimizations.ListAsync(id, 1, 20, ct);
        var ml = await _experiments.ListAsync(1, 20, ct, portfolioId: id);
        return new
        {
            note = "Expected return, volatility and Sharpe ratio of a Math Optimization are in-sample estimates from past prices, not forecasts. ML test figures are out-of-sample.",
            math = math.Items.Select(r => new
            {
                kind = "math", r.Id, r.CreatedAtUtc, r.Objective, r.Status, r.Message, r.AssetCount, r.ExpectedReturn, r.Volatility, r.SharpeRatio,
                r.PeriodStart, r.PeriodEnd, r.Currency, r.UsesSimulatedData,
            }),
            ml = ml.Items.Select(e => new
            {
                kind = "ml", e.Id, e.Name, e.CreatedAtUtc, e.Status, e.ModelFamily, e.Target, e.HorizonDays, e.UniverseSize, e.TopK,
                e.TestRankCorrelation, e.TestOutOfSampleR2, e.TestRocAuc, e.BacktestAnnualizedReturn, e.Currency, e.UsesSimulatedData,
            }),
        };
    }

    private async Task<object> GetOptimizationAsync(JsonElement args, CancellationToken ct)
    {
        var r = await _optimizations.GetAsync(RequireGuid(args, "optimizationId"), ct);
        return new
        {
            r.Id, r.PortfolioId, r.CreatedAtUtc, r.Objective, r.Status, r.Message, r.IsSaved, r.Currency, r.PeriodStart, r.PeriodEnd, r.Observations,
            r.UsesSimulatedData, estimates = new { r.ExpectedReturn, r.Volatility, r.SharpeRatio, basis = "in-sample, annualized, from past prices" },
            settings = new { benchmark = r.Settings.BenchmarkSymbol, r.Settings.CovarianceMethod, r.Settings.LookbackDays, r.Settings.RiskFreeRate, r.Settings.MaxWeight },
            allocation = r.Allocation.Where(a => a.Weight > 0.0001).OrderByDescending(a => a.Weight)
                .Select(a => new { a.Symbol, a.Name, a.Sector, a.Currency, a.Weight, a.ExpectedReturn, a.Volatility, a.RiskContribution }),
            r.Diagnostics, r.CurrencyExposure,
        };
    }

    private async Task<object> GetWatchlistAsync(JsonElement _, CancellationToken ct)
    {
        var w = await watchlist.GetAsync("1M", ct);
        return w.Items.Select(x => new
        {
            x.Stock.Symbol, x.Stock.Name, kind = Kind(x.Stock.AssetType), x.Stock.Currency, price = x.Stock.Quote.Price,
            priceDate = x.Stock.Quote.PriceDate, change1M = x.Period.Change, x.Period.Limitation,
        }).ToList();
    }

    private async Task<object> GetNewsAsync(JsonElement args, CancellationToken ct)
    {
        var days = Math.Clamp(Int(args, "days") ?? 14, 1, 90);
        var limit = Math.Clamp(Int(args, "limit") ?? 10, 1, 20);
        var from = DateOnly.FromDateTime(_clock.GetUtcNow().UtcDateTime).AddDays(-days);
        var feed = await news.GetFeedAsync(new NewsQuery(Symbol: Str(args, "symbol"), Search: Str(args, "query"), From: from, PageSize: limit), ct);
        return new
        {
            note = "Headlines and provider summaries as published; Matrix does not write or rewrite them.",
            articles = feed.Items.Select(a => new { a.Headline, a.Publisher, a.PublishedAtUtc, a.Summary, a.Url, a.Category, a.Region, a.IsSimulated }),
        };
    }

    // ------------------------------------------------------------------ helpers

    private static string Kind(AssetType t) => t switch { AssetType.Etf => "ETF", AssetType.Index => "index", _ => "stock" };

    private static JsonElement Schema(object o) => JsonSerializer.SerializeToElement(o);

    public static string? Str(JsonElement args, string name) =>
        args.ValueKind == JsonValueKind.Object && args.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String &&
        v.GetString() is { } s && !string.IsNullOrWhiteSpace(s) ? s.Trim() : null;

    public static int? Int(JsonElement args, string name) =>
        args.ValueKind == JsonValueKind.Object && args.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : null;

    public static string RequireStr(JsonElement args, string name) =>
        Str(args, name) ?? throw new ValidationException(name, $"{name} is required.");

    public static Guid RequireGuid(JsonElement args, string name) =>
        Guid.TryParse(RequireStr(args, name), out var g) ? g : throw new ValidationException(name, $"{name} must be an id from an earlier tool result.");
}
