using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PortfolioOptimizer.Application.Abstractions;
using PortfolioOptimizer.Application.Common;
using PortfolioOptimizer.Application.Fx;
using PortfolioOptimizer.Domain;

namespace PortfolioOptimizer.Application.MarketData;

/// <summary>A label of the filter with its definition and how many stocks of the chosen markets carry it.</summary>
public sealed record StockLabelCountDto(string Dimension, string DimensionName, string Label, string Definition, int Count);

/// <summary>Labels of the stock list's filter (<c>GET /stocks/labels</c>): every label, counted within the chosen markets/indices.</summary>
public sealed record StockLabelSummaryDto(DateTime? ComputedAtUtc, IReadOnlyList<StockLabelCountDto> Labels);

/// <summary>One dimension of one stock: its label (or null) and the explanation with the numbers it used.</summary>
public sealed record StockLabelDto(
    string Dimension, string DimensionName, string Method, string? Label, string? Definition, double? Value, double? Percentile,
    string? PeerGroup, int PeerCount, string Explanation, DateOnly? AsOf, bool IsSimulated);

/// <summary>
/// The labels of one stock (<c>GET /stocks/{symbol}/labels</c>). <see cref="Status"/>: Available, NotComputed (no
/// computation yet) or NotApplicable (ETFs and indices).
/// </summary>
public sealed record StockLabelsDto(string Symbol, string Status, DateTime? ComputedAtUtc, IReadOnlyList<StockLabelDto> Dimensions);

/// <summary>Outcome of one recomputation.</summary>
public sealed record StockLabelRunResult(int Companies, int Labelled, IReadOnlyDictionary<string, int> LabelCounts, DateTime ComputedAtUtc);

/// <summary>
/// Labels every listed company (AMIR-65) from stored data only: reported figures of the active fundamentals source and
/// adjusted closes of the active price source, amounts converted to EUR with the dated rate of each figure
/// (<see cref="FxService"/>). <see cref="StockClassifier"/> does the math; this service gathers the inputs, enforces their
/// freshness and replaces the stored labels. Never asks a provider for prices or figures (FX rates may be fetched).
/// </summary>
public sealed class StockLabelService(
    IApplicationDbContext db,
    PriceQueryService prices,
    FxService fx,
    IEnumerable<IFundamentalsProvider> fundamentalsProviders,
    TimeProvider clock,
    ILogger<StockLabelService> logger)
{
    /// <summary>Market cap and price ratios older than this (days) are not used: the source stopped updating them.</summary>
    public const int MaxValuationAgeDays = 90;
    /// <summary>Trailing-twelve-month figures (dividends, net income) must end within this many days.</summary>
    public const int MaxTrailingAgeDays = 400;
    /// <summary>The latest fiscal year must end within this many days (a year plus the reporting delay).</summary>
    public const int MaxFiscalYearAgeDays = 550;
    /// <summary>The last stored price must be at most this many days old for momentum and volatility.</summary>
    public const int MaxPriceAgeDays = 10;

    private static readonly string[] Concepts =
    [
        FundamentalMetrics.Concepts.MarketCap, FundamentalMetrics.Concepts.PeRatio, "PbRatio", "PsRatio",
        FundamentalMetrics.Concepts.NetIncome, FundamentalMetrics.Concepts.StockholdersEquity, "TotalDebt", "CashDividendsPaid",
        FundamentalMetrics.Concepts.OrdinarySharesNumber, FundamentalMetrics.Concepts.ShareIssued, // market-cap estimate (F-FUN-019)
    ];

    public async Task<StockLabelRunResult> RecomputeAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var today = DateOnly.FromDateTime(now);
        var assets = await db.Assets.AsNoTracking().Where(a => a.AssetType == AssetType.Equity)
            .Select(a => new { a.Id, a.Country, a.Sector }).ToListAsync(ct);
        var ids = assets.Select(a => a.Id).ToList();

        var provider = fundamentalsProviders.FirstOrDefault(p => p.IsConfigured);
        var facts = new Dictionary<int, List<FactPoint>>();
        if (provider is not null)
        {
            var rows = await db.FundamentalFacts.AsNoTracking()
                .Where(f => f.Source == provider.Name && f.SupersededAtUtc == null && Concepts.Contains(f.Concept)
                    && (f.PeriodType == FundamentalMetrics.FiscalYear || f.PeriodType == FundamentalMetrics.Trailing))
                .Select(f => new { f.AssetId, f.Concept, f.PeriodType, f.PeriodEnd, f.Value, f.Currency }).ToListAsync(ct);
            facts = rows.GroupBy(r => r.AssetId).ToDictionary(g => g.Key,
                g => g.Select(f => new FactPoint(f.Concept, f.PeriodType, f.PeriodEnd, (double)f.Value, f.Currency)).ToList());
        }
        var fundamentalsSimulated = provider?.IsSimulated ?? false;
        // Last closes of companies whose source reports no market capitalization: Matrix estimates it (F-FUN-019).
        var lastCloses = await prices.GetLatestClosesAsync(
            facts.Where(kv => kv.Value.All(f => f.Concept != FundamentalMetrics.Concepts.MarketCap)).Select(kv => kv.Key).ToList(), ct);
        var rates = await RatesAsync(facts.Values.SelectMany(f => f).Select(f => f.Currency).Concat(lastCloses.Values.Select(c => (string?)c.Currency)),
            today, fundamentalsSimulated, ct);

        var closes = await ClosesAsync(ids, today, ct);
        var inputs = assets.Select(a =>
        {
            var own = facts.GetValueOrDefault(a.Id) ?? [];
            var noFigures = provider is null ? "No source of company figures is enabled." : "No company figures are stored yet.";
            var cap = own.Count == 0 ? Measure.None(noFigures) : MarketCapEur(own, lastCloses.GetValueOrDefault(a.Id), today, rates, fundamentalsSimulated);
            var (momentum, volatility) = closes.TryGetValue(a.Id, out var c) ? c : (Measure.None("No stored daily prices."), Measure.None("No stored daily prices."));
            return new ClassifierInput(a.Id, a.Country, a.Sector, FundamentalsService.IsFinancial(a.Sector),
                cap,
                own.Count == 0 ? Measure.None(noFigures) : EarningsYield(own, today, fundamentalsSimulated),
                own.Count == 0 ? Measure.None(noFigures) : RatioYield(own, "PbRatio", "P/B", today, fundamentalsSimulated, "book value is zero or negative"),
                own.Count == 0 ? Measure.None(noFigures) : RatioYield(own, "PsRatio", "P/S", today, fundamentalsSimulated, "sales are zero or negative"),
                own.Count == 0 ? Measure.None(noFigures) : ReturnOnEquity(own, today, fundamentalsSimulated),
                own.Count == 0 ? Measure.None(noFigures) : DebtToEquity(own, today, fundamentalsSimulated),
                own.Count == 0 ? Measure.None(noFigures) : DividendYield(own, cap, today, rates, fundamentalsSimulated),
                own.Count == 0 ? Measure.None(noFigures) : ProfitableYears(own, today, fundamentalsSimulated),
                momentum, volatility);
        }).ToList();

        var results = StockClassifier.Classify(inputs);
        var entities = results.Select(r => new StockClassification
        {
            AssetId = r.AssetId, Dimension = r.Dimension, Label = r.Label, Value = Finite(r.Value), Percentile = Finite(r.Percentile),
            PeerGroup = r.PeerGroup, PeerCount = r.PeerCount, Explanation = Truncate(r.Explanation, 600), AsOf = r.AsOf,
            ComputedAtUtc = now, IsSimulated = r.IsSimulated,
        }).ToList();

        // Derived data only (no user data): the previous labels are replaced as a whole, atomically.
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            await db.StockClassifications.ExecuteDeleteAsync(ct);
            db.StockClassifications.AddRange(entities);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        db.ChangeTracker.Clear();

        var counts = entities.Where(e => e.Label is not null).GroupBy(e => e.Label!).ToDictionary(g => g.Key, g => g.Count());
        var labelled = entities.Where(e => e.Label is not null).Select(e => e.AssetId).Distinct().Count();
        logger.LogInformation("Stock labels computed for {Companies} companies ({Labelled} with at least one label).", assets.Count, labelled);
        return new StockLabelRunResult(assets.Count, labelled, counts, now);
    }

    /// <summary>Every label with its definition, counted among the stocks of the chosen markets/indices (all when none).</summary>
    public async Task<StockLabelSummaryDto> GetSummaryAsync(string? country, string? index, CancellationToken ct)
    {
        var scoped = StockDiscoveryService.Scope(db, db.Assets.AsNoTracking(), country, index).Select(a => a.Id);
        var counts = await db.StockClassifications.AsNoTracking()
            .Where(c => c.Label != null && scoped.Contains(c.AssetId))
            .GroupBy(c => c.Label!).Select(g => new { Label = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Label, x => x.Count, ct);
        var computed = await db.StockClassifications.AsNoTracking().MaxAsync(c => (DateTime?)c.ComputedAtUtc, ct);
        var labels = StockLabelCatalog.Dimensions.SelectMany(d => d.Labels.Select(l =>
            new StockLabelCountDto(d.Key, d.Name, l.Name, l.Definition, counts.GetValueOrDefault(l.Name)))).ToList();
        return new StockLabelSummaryDto(computed, labels);
    }

    /// <summary>The labels of one stock with their explanations; unknown symbol → <see cref="NotFoundException"/>.</summary>
    public async Task<StockLabelsDto> GetForStockAsync(string symbol, CancellationToken ct)
    {
        symbol = Asset.NormalizeSymbol(symbol);
        var asset = await db.Assets.AsNoTracking().Where(a => a.Symbol == symbol).Select(a => new { a.Id, a.AssetType }).SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException("Stock", symbol);
        if (asset.AssetType != AssetType.Equity) return new StockLabelsDto(symbol, "NotApplicable", null, []);
        var rows = await db.StockClassifications.AsNoTracking().Where(c => c.AssetId == asset.Id).ToListAsync(ct);
        if (rows.Count == 0) return new StockLabelsDto(symbol, "NotComputed", null, []);
        var dimensions = rows.OrderBy(r => StockLabelCatalog.Order(r.Dimension)).Select(r =>
        {
            var d = StockLabelCatalog.Dimensions.FirstOrDefault(x => x.Key == r.Dimension);
            return new StockLabelDto(r.Dimension, d?.Name ?? r.Dimension, d?.Method ?? "", r.Label,
                d?.Labels.FirstOrDefault(l => l.Name == r.Label)?.Definition, r.Value, r.Percentile, r.PeerGroup, r.PeerCount,
                r.Explanation, r.AsOf, r.IsSimulated);
        }).ToList();
        return new StockLabelsDto(symbol, "Available", rows.Max(r => r.ComputedAtUtc), dimensions);
    }

    /// <summary>The labels per asset in dimension order (for the stock list), one query.</summary>
    public static async Task<Dictionary<int, IReadOnlyList<string>>> LabelsOfAsync(IApplicationDbContext db, IReadOnlyCollection<int> assetIds, CancellationToken ct)
    {
        var ids = assetIds.ToList();
        var rows = await db.StockClassifications.AsNoTracking().Where(c => ids.Contains(c.AssetId) && c.Label != null)
            .Select(c => new { c.AssetId, c.Dimension, c.Label }).ToListAsync(ct);
        return rows.GroupBy(r => r.AssetId).ToDictionary(g => g.Key,
            g => (IReadOnlyList<string>)g.OrderBy(r => StockLabelCatalog.Order(r.Dimension)).Select(r => r.Label!).ToList());
    }

    // ------------------------------------------------------------------ inputs

    /// <summary>EUR rates for the currencies of the stored figures over the freshness window (null when unavailable).</summary>
    private async Task<FxTable?> RatesAsync(IEnumerable<string?> currencies, DateOnly today, bool simulated, CancellationToken ct)
    {
        var supported = fx.SupportedCurrencies(simulated);
        var needed = currencies.Where(c => c is not null).Select(c => Currencies.Normalize(c!)).Distinct().Where(supported.Contains).ToList();
        try
        {
            return await fx.GetTableAsync(needed, today.AddDays(-MaxFiscalYearAgeDays), today, simulated, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException && ExceptionFilters.IsRecoverable(ex))
        {
            logger.LogWarning(ex, "Stock labels: EUR rates are unavailable; amounts in other currencies get no size or dividend label.");
            return null;
        }
    }

    private static Measure ToEur(double amount, string? currency, DateOnly date, FxTable? rates, bool simulated, string what)
    {
        if (currency is null) return Measure.None($"The source reports the {what} without a currency.");
        var c = Currencies.Normalize(currency);
        if (c == FxTable.Pivot) return Measure.Of(amount, date, simulated);
        if (rates is null) return Measure.None($"No EUR rate is available for {c}.");
        if (!rates.TryRate(c, FxTable.Pivot, date, out var quote, out var reason)) return Measure.None($"No EUR rate for {c} on {date:yyyy-MM-dd} ({reason}).");
        return Measure.Of(amount * quote!.Rate, date, simulated || quote.IsSimulated);
    }

    private static FactPoint? Latest(List<FactPoint> facts, string concept, string periodType) =>
        facts.Where(f => f.Concept == concept && f.PeriodType == periodType && double.IsFinite(f.Value)).MaxBy(f => f.PeriodEnd);

    private static bool Fresh(FactPoint f, DateOnly today, int maxDays) => today.DayNumber - f.PeriodEnd.DayNumber <= maxDays;

    private static Measure MarketCapEur(List<FactPoint> facts, ListingClose? close, DateOnly today, FxTable? rates, bool simulated)
    {
        var cap = Latest(facts, FundamentalMetrics.Concepts.MarketCap, FundamentalMetrics.Trailing);
        if (cap is null)
        {
            // F-FUN-019: last stored close × shares outstanding (the close is at most a few days old).
            if (close is null) return Measure.None("The source reports no market capitalization and no recent close is stored to estimate it.");
            var estimate = FundamentalMetrics.EstimatedMarketCap(facts, close);
            if (estimate.Value is not { } v) return Measure.None(estimate.Limitation ?? "The market capitalization cannot be estimated.");
            return ToEur(v, estimate.Currency, estimate.AsOf!.Value, rates, simulated || close.IsSimulated, "estimated market capitalization");
        }
        if (!Fresh(cap, today, MaxValuationAgeDays)) return Measure.None($"The latest market capitalization is from {cap.PeriodEnd:yyyy-MM-dd}, older than {MaxValuationAgeDays} days.");
        if (cap.Value <= 0) return Measure.None("Market capitalization is not positive.");
        return ToEur(cap.Value, cap.Currency, cap.PeriodEnd, rates, simulated, "market capitalization");
    }

    /// <summary>E/P = 1 ÷ P/E; a loss over the trailing twelve months (the source then reports no P/E) counts as E/P = 0.</summary>
    private static Measure EarningsYield(List<FactPoint> facts, DateOnly today, bool simulated)
    {
        var pe = Latest(facts, FundamentalMetrics.Concepts.PeRatio, FundamentalMetrics.Trailing);
        if (pe is not null && Fresh(pe, today, MaxValuationAgeDays) && pe.Value > 0) return Measure.Of(1 / pe.Value, pe.PeriodEnd, simulated);
        var income = Latest(facts, FundamentalMetrics.Concepts.NetIncome, FundamentalMetrics.Trailing);
        if (income is not null && Fresh(income, today, MaxTrailingAgeDays) && income.Value <= 0) return Measure.Of(0, income.PeriodEnd, simulated);
        return Measure.None(pe is null ? "no P/E is reported." : $"the latest P/E is from {pe.PeriodEnd:yyyy-MM-dd} or not positive.");
    }

    private static Measure RatioYield(List<FactPoint> facts, string concept, string name, DateOnly today, bool simulated, string notPositive)
    {
        var r = Latest(facts, concept, FundamentalMetrics.Trailing);
        if (r is null) return Measure.None($"no {name} is reported.");
        if (!Fresh(r, today, MaxValuationAgeDays)) return Measure.None($"the latest {name} is from {r.PeriodEnd:yyyy-MM-dd}, older than {MaxValuationAgeDays} days.");
        if (r.Value <= 0) return Measure.None($"{name} is not meaningful ({notPositive}).");
        return Measure.Of(1 / r.Value, r.PeriodEnd, simulated);
    }

    private static Measure ReturnOnEquity(List<FactPoint> facts, DateOnly today, bool simulated)
    {
        var roe = FundamentalMetrics.Roe(facts);
        if (roe.Value is not { } v || roe.AsOf is not { } asOf) return Measure.None(roe.Limitation ?? "not reported.");
        if (today.DayNumber - asOf.DayNumber > MaxFiscalYearAgeDays) return Measure.None($"the latest fiscal year with it ended {asOf:yyyy-MM-dd}.");
        return Measure.Of(v, asOf, simulated);
    }

    /// <summary>Total debt ÷ shareholders' equity at the latest fiscal-year end with both (same currency, equity &gt; 0).</summary>
    private static Measure DebtToEquity(List<FactPoint> facts, DateOnly today, bool simulated)
    {
        var equity = facts.Where(f => f.Concept == FundamentalMetrics.Concepts.StockholdersEquity && f.PeriodType == FundamentalMetrics.FiscalYear)
            .OrderByDescending(f => f.PeriodEnd).ToList();
        foreach (var e in equity)
        {
            var debt = facts.FirstOrDefault(f => f.Concept == "TotalDebt" && f.PeriodType == FundamentalMetrics.FiscalYear && f.PeriodEnd == e.PeriodEnd);
            if (debt is null || debt.Currency != e.Currency) continue;
            if (today.DayNumber - e.PeriodEnd.DayNumber > MaxFiscalYearAgeDays) return Measure.None($"the latest fiscal year with debt and equity ended {e.PeriodEnd:yyyy-MM-dd}.");
            if (e.Value <= 0) return Measure.None("shareholders' equity is zero or negative.");
            return Measure.Of(debt.Value / e.Value, e.PeriodEnd, simulated);
        }
        return Measure.None("total debt or shareholders' equity is not reported.");
    }

    /// <summary>
    /// Cash dividends paid over the trailing twelve months (the cash-flow statement reports them as an outflow) ÷ market
    /// capitalization, both in EUR at their own dates.
    /// </summary>
    private static Measure DividendYield(List<FactPoint> facts, Measure capEur, DateOnly today, FxTable? rates, bool simulated)
    {
        var paid = Latest(facts, "CashDividendsPaid", FundamentalMetrics.Trailing);
        if (paid is null) return Measure.None("The source reports no dividends-paid figure, so no dividend label is given.");
        if (!Fresh(paid, today, MaxTrailingAgeDays)) return Measure.None($"The latest dividends-paid figure covers twelve months ending {paid.PeriodEnd:yyyy-MM-dd}, older than {MaxTrailingAgeDays} days.");
        if (paid.Value > 0) return Measure.None("The source reports dividends paid as an inflow; the figure is not used.");
        if (paid.Value == 0) return Measure.Of(0, paid.PeriodEnd, simulated);
        if (!capEur.Has) return Measure.None($"Dividends are paid, but the yield needs the market capitalization ({capEur.Missing?.TrimEnd('.')}).");
        var eur = ToEur(-paid.Value, paid.Currency, paid.PeriodEnd, rates, simulated, "dividends paid");
        if (!eur.Has) return eur;
        return Measure.Of(eur.Value!.Value / capEur.Value!.Value, new[] { paid.PeriodEnd, capEur.AsOf!.Value }.Max(), simulated || eur.IsSimulated || capEur.IsSimulated);
    }

    /// <summary>Of the last three reported fiscal years, how many had a positive net income (needs three, the latest recent).</summary>
    private static Measure ProfitableYears(List<FactPoint> facts, DateOnly today, bool simulated)
    {
        var years = facts.Where(f => f.Concept == FundamentalMetrics.Concepts.NetIncome && f.PeriodType == FundamentalMetrics.FiscalYear && double.IsFinite(f.Value))
            .GroupBy(f => f.PeriodEnd).Select(g => g.Last()).OrderByDescending(f => f.PeriodEnd).Take(StockClassifier.ProfitableYearsForBlueChip).ToList();
        if (years.Count < StockClassifier.ProfitableYearsForBlueChip) return Measure.None($"fewer than {StockClassifier.ProfitableYearsForBlueChip} fiscal years of net income are reported.");
        if (today.DayNumber - years[0].PeriodEnd.DayNumber > MaxFiscalYearAgeDays) return Measure.None($"the latest reported fiscal year ended {years[0].PeriodEnd:yyyy-MM-dd}.");
        return Measure.Of(years.Count(y => y.Value > 0), years[0].PeriodEnd, simulated);
    }

    /// <summary>
    /// 12-1 momentum and one-year volatility from the last <see cref="StockClassifier.PriceWindow"/> adjusted closes of the
    /// active source per company (batched, one index lookup per company).
    /// </summary>
    private async Task<Dictionary<int, (Measure Momentum, Measure Volatility)>> ClosesAsync(List<int> ids, DateOnly today, CancellationToken ct)
    {
        var source = (await prices.SettingsAsync(ct)).ActiveProvider;
        var result = new Dictionary<int, (Measure, Measure)>();
        foreach (var chunk in ids.Chunk(200))
        {
            var rows = await db.LatestPricesPerAsset(chunk, source, StockClassifier.PriceWindow, DateOnly.MinValue, DateOnly.MaxValue)
                .Select(p => new { p.AssetId, p.Date, p.AdjustedClose, p.IsSimulated }).ToListAsync(ct);
            foreach (var g in rows.GroupBy(r => r.AssetId))
            {
                var bars = g.OrderBy(r => r.Date).ToList();
                var last = bars[^1].Date;
                var simulated = bars.Any(b => b.IsSimulated);
                Measure Fail(string reason) => Measure.None(reason);
                (Measure, Measure) Both(string reason) => (Fail(reason), Fail(reason));
                if (bars.Count < StockClassifier.PriceWindow) { result[g.Key] = Both($"Only {bars.Count} daily prices are stored; one year needs {StockClassifier.PriceWindow}."); continue; }
                if (today.DayNumber - last.DayNumber > MaxPriceAgeDays) { result[g.Key] = Both($"The last stored price is from {last:yyyy-MM-dd}, older than {MaxPriceAgeDays} days."); continue; }
                if (bars.Any(b => b.AdjustedClose is null)) { result[g.Key] = Both("Adjusted closes are not stored for the whole year."); continue; }
                var closes = bars.Select(b => (double)b.AdjustedClose!.Value).ToList();
                var momentum = StockClassifier.Momentum12To1(closes);
                var volatility = StockClassifier.AnnualizedVolatility(closes);
                result[g.Key] = (
                    momentum is { } m && double.IsFinite(m) ? Measure.Of(m, last, simulated) : Fail("A stored close is zero or negative."),
                    volatility is { } v && double.IsFinite(v) ? Measure.Of(v, last, simulated) : Fail("A stored close is zero or negative."));
            }
        }
        return result;
    }

    private static double? Finite(double? v) => v is { } x && double.IsFinite(x) ? x : null;

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";
}
