using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PortfolioOptimizer.Api.Security;
using Microsoft.AspNetCore.RateLimiting;
using PortfolioOptimizer.Application.Common;
using PortfolioOptimizer.Application.Dtos;
using PortfolioOptimizer.Application.MarketData;

namespace PortfolioOptimizer.Api.Controllers;

/// <summary>Stock discovery: sectors, search, metadata and latest prices with provenance.</summary>
/// <remarks>
/// Selections made in the dashboard are not stored by these endpoints; they are submitted with an optimization run, ML
/// experiment or backtest request.
/// </remarks>
[ApiController]
[Route("api/v1")]
public sealed class StocksController(StockDiscoveryService stocks, MarketDataService marketData, QuoteRefreshService quoteRefresh,
    CompanyProfileService profiles, FundamentalsService fundamentals, AnalystService analyst, StockLabelService labels) : ControllerBase
{
    /// <summary>Markets (countries) with their index universes, provenance and price coverage.</summary>
    [HttpGet("markets")]
    public Task<IReadOnlyList<MarketDto>> Markets(CancellationToken ct) => stocks.GetMarketsAsync(ct);

    /// <summary>Sectors with the number of stocks and how many have stored prices, optionally within markets and/or indices
    /// (each comma-separated; a stock counts if it is in any of them).</summary>
    [HttpGet("sectors")]
    public Task<IReadOnlyList<SectorDto>> Sectors([FromQuery] string? country, [FromQuery] string? index, CancellationToken ct) =>
        stocks.GetSectorsAsync(country, index, ct);

    /// <summary>Searches the catalogue.</summary>
    /// <param name="country">Market (ISO country of a venue in Markets.Venues, e.g. US, DE, CH, IN) or several, comma-separated (a region); includes members of their indices.</param>
    /// <param name="index">Index code (SP500, DAX40, DAX30, CAC40, FTSE100, NIKKEI225) or several, comma-separated. With
    /// <paramref name="country"/> the two are alternatives: a stock in any chosen market or any chosen index matches.</param>
    /// <param name="sector">Exact sector name, or "Unclassified"; repeat the parameter for several (any of them matches).</param>
    /// <param name="search">Case-insensitive match on ticker, company name or ISIN.</param>
    /// <param name="tracked">Filter on tracked (scheduled refresh) instruments.</param>
    /// <param name="withPrices">Filter on instruments with stored daily prices from the active source.</param>
    /// <param name="symbols">Comma-separated tickers to look up (e.g. the current selection).</param>
    /// <param name="label">Label (Value, Large cap, Defensive, …); repeat for several: any label of one dimension matches, and every dimension named must match.</param>
    /// <param name="sort">symbol (default), name, sector, change (ascending) or change-desc.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <param name="page">1-based page.</param>
    /// <param name="pageSize">Rows per page (max 200).</param>
    /// <param name="includeIndexes">Also return indexes (the watchlist search; AMIR-71). Without it indexes are left out.</param>
    [HttpGet("stocks")]
    public Task<PagedResult<StockListItemDto>> Search([FromQuery] string? country, [FromQuery] string? index, [FromQuery] string[]? sector,
        [FromQuery] string? search, [FromQuery] bool? tracked, [FromQuery] bool? withPrices, [FromQuery] string? symbols, [FromQuery] string? sort,
        CancellationToken ct, [FromQuery] int page = 1, [FromQuery] int pageSize = 50, [FromQuery] string[]? label = null, [FromQuery] bool includeIndexes = false) =>
        stocks.SearchAsync(new StockQuery(country, index, sector, search, tracked, withPrices, sort, page, pageSize,
            symbols?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), label, includeIndexes), ct);

    /// <summary>
    /// Counts of the filter panel for the same filters as <c>GET /stocks</c>, cross-filtered: each group (markets and
    /// indices, sectors, each label dimension) applies every other filter but not its own ticks.
    /// </summary>
    [HttpGet("stocks/facets")]
    public Task<StockFacetsDto> Facets([FromQuery] string? country, [FromQuery] string? index, [FromQuery] string[]? sector,
        [FromQuery] string? search, [FromQuery] bool? tracked, [FromQuery] bool? withPrices, [FromQuery] string? symbols,
        [FromQuery] string[]? label, CancellationToken ct) =>
        stocks.GetFacetsAsync(new StockQuery(country, index, sector, search, tracked, withPrices, null, 1, 50,
            symbols?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), label), ct);

    /// <summary>
    /// Every stock label (AMIR-65) with its definition and how many stocks of the chosen markets and/or indices carry it
    /// (each comma-separated; none = all), and when the labels were computed.
    /// </summary>
    [HttpGet("stocks/labels")]
    public Task<StockLabelSummaryDto> Labels([FromQuery] string? country, [FromQuery] string? index, CancellationToken ct) =>
        labels.GetSummaryAsync(country, index, ct);

    /// <summary>The labels of one stock per dimension, with the numbers and peer group behind each (or why there is none).</summary>
    [HttpGet("stocks/{symbol}/labels")]
    [ProducesResponseType<StockLabelsDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public Task<StockLabelsDto> StockLabels(string symbol, CancellationToken ct) => labels.GetForStockAsync(symbol, ct);

    /// <summary>Recomputes every stock's labels now from the stored prices and company figures (otherwise daily).</summary>
    [HttpPost("admin/stock-labels/recompute")]
    [Authorize(Policy = Policies.Administrator)]
    [EnableRateLimiting("expensive")]
    public Task<StockLabelRunResult> RecomputeLabels(CancellationToken ct) => labels.RecomputeAsync(ct);

    /// <summary>Change and sparkline per stock over a range (default 1M) for one page of the stock list (up to 200 symbols).</summary>
    /// <param name="symbols">Comma-separated symbols.</param>
    /// <param name="range">1M, 3M, 6M, 1Y, 5Y or MAX.</param>
    /// <param name="ct">Cancels the request.</param>
    [HttpGet("stocks/trends")]
    public Task<IReadOnlyList<StockTrendDto>> Trends([FromQuery] string? symbols, [FromQuery] string? range, CancellationToken ct) =>
        stocks.GetTrendsAsync((symbols ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), range, ct);

    /// <summary>
    /// Market capitalization, EBIT/EBITDA, ROIC, P/E, free cash flow, revenue and revenue growth per stock from reported figures, for one page of the
    /// stock list (up to 200 symbols). Never waits for the source: missing figures are fetched in the background and
    /// reported as "Pending" until stored.
    /// </summary>
    /// <param name="symbols">Comma-separated symbols.</param>
    /// <param name="ct">Cancels the request.</param>
    [HttpGet("stocks/fundamentals")]
    public Task<IReadOnlyList<StockFundamentalsDto>> Fundamentals([FromQuery] string? symbols, CancellationToken ct) =>
        fundamentals.GetAsync((symbols ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), ct);

    /// <summary>
    /// Accounting card of one stock: fiscal-year and quarterly income statement, balance sheet, cash flow and ratios, plus
    /// the latest valuation figures, in the company's reporting currency. Never waits for the source ("Pending" while the
    /// figures are fetched in the background). Unknown symbol → 404.
    /// </summary>
    /// <param name="symbol">The stock's symbol.</param>
    /// <param name="ct">Cancels the request.</param>
    [HttpGet("stocks/{symbol}/financials")]
    public Task<StockFinancialsDto> Financials(string symbol, CancellationToken ct) => fundamentals.GetFinancialsAsync(symbol, ct);

    /// <summary>
    /// Analyst data of one stock (AMIR-59, D-70): the latest rating counts, consensus, price targets and rating changes as
    /// published by the source – third-party opinion, not a recommendation by Matrix. Refreshed daily in the background
    /// ("Pending" until stored). Unknown symbol → 404.
    /// </summary>
    /// <param name="symbol">The stock's symbol.</param>
    /// <param name="ct">Cancels the request.</param>
    [HttpGet("stocks/{symbol}/analyst")]
    public Task<StockAnalystDto> Analyst(string symbol, CancellationToken ct) => analyst.GetAsync(symbol, ct);

    /// <summary>
    /// Stored daily prices per symbol for a whole selection (up to 3,000 symbols, in the body so a long list fits); the
    /// selection uses it to offer the download of missing histories.
    /// </summary>
    [HttpPost("stocks/history-coverage")]
    public Task<IReadOnlyList<HistoryCoverageDto>> HistoryCoverage(HistoryCoverageRequest request, CancellationToken ct) =>
        stocks.GetHistoryCoverageAsync(request.Symbols, ct);

    /// <summary>Refreshes the latest quotes of up to 200 stocks (a full page of the stock list) through the server's data provider.</summary>
    /// <remarks>Quotes retrieved within the cache window are reused unless <c>force</c> is set (a 30-second cooldown still applies).</remarks>
    [HttpPost("stocks/quotes/refresh")]
    [EnableRateLimiting(RateLimitPolicies.Quotes)]
    [ProducesResponseType<QuoteRefreshResultDto>(StatusCodes.Status200OK)]
    public Task<QuoteRefreshResultDto> RefreshQuotes(RefreshQuotesRequest request, CancellationToken ct) =>
        stocks.RefreshQuotesAsync(request.Symbols, request.Force, ct);

    /// <summary>Refreshes one stock's quote now (cooldown 30 s per stock).</summary>
    [HttpPost("stocks/{symbol}/quote/refresh")]
    [EnableRateLimiting(RateLimitPolicies.Quotes)]
    [ProducesResponseType<QuoteRefreshResultDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<QuoteRefreshResultDto> RefreshQuote(string symbol, CancellationToken ct)
    {
        var result = await stocks.RefreshQuotesAsync([symbol], force: true, ct);
        if (result.Items is [{ Outcome: nameof(QuoteRefreshOutcome.NotFound) }]) throw new NotFoundException("Stock", symbol);
        return result;
    }

    /// <summary>The latest background quote refresh cycle (started at sign-in or by the scheduler), or 204 if none ran yet.</summary>
    [HttpGet("market-data/quote-refresh/latest")]
    [ProducesResponseType<QuoteRefreshRunDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<ActionResult<QuoteRefreshRunDto>> LatestCycle(CancellationToken ct) =>
        await quoteRefresh.GetLatestCycleAsync(ct) is { } run ? run : NoContent();

    /// <summary>Stock details: metadata with its source, data coverage and latest price.</summary>
    [HttpGet("stocks/{symbol}")]
    [ProducesResponseType<StockDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public Task<StockDetailDto> Get(string symbol, CancellationToken ct) => stocks.GetAsync(symbol, ct);

    /// <summary>Latest available price: a stored provider quote (possibly delayed) or the last stored daily close.</summary>
    [HttpGet("stocks/{symbol}/quote")]
    [ProducesResponseType<StockQuoteDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public Task<StockQuoteDto> Quote(string symbol, CancellationToken ct) => stocks.GetQuoteAsync(symbol, ct);

    /// <summary>
    /// Company description with its source, licence and retrieval time (cached; refreshed from the source at most every
    /// 30 days). Status: Available, NotFound, NoReference, Error or NotConfigured – never invented text.
    /// </summary>
    [HttpGet("stocks/{symbol}/profile")]
    [ProducesResponseType<CompanyProfileDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public Task<CompanyProfileDto> Profile(string symbol, CancellationToken ct) => profiles.GetAsync(symbol, ct);

    /// <summary>
    /// Chart data for a range (1M, 3M, 6M, 1Y, 5Y; 1D is reported as unsupported because no intraday bars are stored) with
    /// the period change, its basis (adjusted or raw close), currency, source and the earliest stored date.
    /// </summary>
    [HttpGet("stocks/{symbol}/history")]
    [ProducesResponseType<PriceHistoryDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public Task<PriceHistoryDto> History(string symbol, CancellationToken ct, [FromQuery] string range = "1Y") =>
        stocks.GetHistoryAsync(symbol, range, ct);

    /// <summary>Stored daily prices (raw and adjusted close) from the active source, ascending by date.</summary>
    [HttpGet("stocks/{symbol}/prices")]
    [ProducesResponseType<PagedResult<PriceBarDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public Task<PagedResult<PriceBarDto>> Prices(string symbol, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken ct,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 1000) =>
        marketData.GetPricesAsync(symbol, from, to, null, page, pageSize, ct);
}

/// <summary>Instrument catalogue maintenance (administrators).</summary>
[ApiController]
[Route("api/v1/admin/catalogue")]
[Authorize(Policy = Policies.Administrator)]
public sealed class AdminCatalogueController(CatalogueService catalogue, UniverseService universes, QuoteRefreshService quoteRefresh) : ControllerBase
{
    /// <summary>
    /// Replaces an index's constituent list from a CSV file (symbol,name,country,exchange,mic,currency,sector,industry,isin)
    /// without code changes. Creates the index when <c>code</c> is new (name, country and currency are then required).
    /// </summary>
    [HttpPost("universes/{code}")]
    [RequestSizeLimit(3_000_000)]
    [ProducesResponseType<UniverseImportResultDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<UniverseImportResultDto> ImportUniverse(string code, ImportUniverseRequest request, CancellationToken ct)
    {
        var existing = (await universes.GetMarketsAsync("", ct)).SelectMany(m => m.Indices).FirstOrDefault(i => i.Code == code.ToUpperInvariant());
        var definition = new IndexDefinition(
            code.ToUpperInvariant(),
            request.Name ?? existing?.Name ?? throw new ValidationException("name", "Name is required for a new index."),
            (request.Country ?? existing?.Country ?? throw new ValidationException("country", "Country is required for a new index.")).ToUpperInvariant(),
            (request.Currency ?? existing?.Currency ?? throw new ValidationException("currency", "Currency is required for a new index.")).ToUpperInvariant(),
            request.BenchmarkSymbol ?? existing?.BenchmarkSymbol,
            request.IsHistorical ?? existing?.IsHistorical ?? false,
            request.Description ?? existing?.Description,
            request.Source, request.SourceUrl, request.SourceRevision, request.Licence,
            request.VerifiedOn ?? DateOnly.FromDateTime(DateTime.UtcNow));
        return await universes.ImportAsync(definition, request.Csv, ct);
    }

    /// <summary>Starts a quote refresh cycle for the whole catalogue now (normally started at sign-in and by the scheduler).</summary>
    [HttpPost("quote-refresh")]
    [ProducesResponseType<QuoteRefreshRunDto>(StatusCodes.Status200OK)]
    public Task<QuoteRefreshRunDto> StartQuoteRefresh(CancellationToken ct) => quoteRefresh.RequestCycleAsync(QuoteRefreshService.TriggerManual, ct);

    /// <summary>Recent quote refresh cycles (market-data health).</summary>
    [HttpGet("quote-refresh")]
    public Task<IReadOnlyList<QuoteRefreshRunDto>> QuoteRefreshHistory(CancellationToken ct) => quoteRefresh.GetRecentCyclesAsync(20, ct);

    /// <summary>Imports or enriches instruments from a CSV universe file (symbol,name,sector,industry,exchange,currency,type).</summary>
    /// <remarks>Only use data you are licensed to use. Metadata is recorded with the given source and never generated.</remarks>
    [HttpPost("import")]
    [RequestSizeLimit(3_000_000)]
    [ProducesResponseType<CatalogueImportResultDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public Task<CatalogueImportResultDto> Import(ImportCatalogueRequest request, CancellationToken ct) => catalogue.ImportAsync(request, ct);
}
