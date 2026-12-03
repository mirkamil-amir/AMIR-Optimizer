using System.Globalization;

namespace PortfolioOptimizer.Application.MarketData;

/// <summary>The label dimensions and labels of AMIR-65 with their definitions (shown in the filter and on the stock page).</summary>
public static class StockLabelCatalog
{
    public sealed record LabelDefinition(string Name, string Definition);
    public sealed record DimensionDefinition(string Key, string Name, string Method, IReadOnlyList<LabelDefinition> Labels);

    public const string Style = "Style", Size = "Size", Momentum = "Momentum", Volatility = "Volatility", Quality = "Quality",
        Dividend = "Dividend", Cycle = "Cycle", BlueChip = "BlueChip";

    public const string Value = "Value", Blend = "Blend", Growth = "Growth";
    public const string LargeCap = "Large cap", MidCap = "Mid cap";
    public const string HighMomentum = "High momentum", LowMomentum = "Low momentum";
    public const string LowVolatility = "Low volatility", HighVolatility = "High volatility";
    public const string HighQuality = "High quality", LowQuality = "Low quality";
    public const string HighDividend = "High dividend", NoDividend = "No dividend";
    public const string Cyclical = "Cyclical", Sensitive = "Sensitive", Defensive = "Defensive";
    public const string BlueChipLabel = "Blue chip";

    public static readonly IReadOnlyList<DimensionDefinition> Dimensions =
    [
        new(Style, "Style", "Average percentile rank of book-to-price, earnings-to-price and sales-to-price (at least two of them) within the stock's market; that score is ranked again.",
        [
            new(Value, "Among the cheapest 30 % of its market by book, earnings and sales relative to price."),
            new(Blend, "Between the cheapest and the most expensive 30 % of its market."),
            new(Growth, "Among the most expensive 30 % of its market by book, earnings and sales relative to price – priced for growth."),
        ]),
        new(Size, "Size", "Market capitalization in EUR; companies are added from the largest down until they make up 70 % of their market's total (Large), the rest are Mid. Matrix covers index members only, which are roughly MSCI's large and mid caps, so it gives no Small cap label.",
        [
            new(LargeCap, "Among the largest companies that together make up 70 % of their market's capitalization."),
            new(MidCap, "The other index members of their market, beyond the largest companies that make up 70 % of its capitalization."),
        ]),
        new(Momentum, "Momentum", "12-1 return (11 months ending one month ago) of the stored adjusted closes, ranked within the stock's market.",
        [
            new(HighMomentum, "Among the 30 % of its market with the highest return over the past year, skipping the last month."),
            new(LowMomentum, "Among the 30 % of its market with the lowest return over the past year, skipping the last month."),
        ]),
        new(Volatility, "Volatility", "Annualized standard deviation of the last 252 daily returns of the stored adjusted closes, ranked within the stock's market.",
        [
            new(LowVolatility, "Among the 30 % least volatile stocks of its market over the past year."),
            new(HighVolatility, "Among the 30 % most volatile stocks of its market over the past year."),
        ]),
        new(Quality, "Quality", "Average percentile rank of return on equity and low debt-to-equity (financials: return on equity only) within the stock's market; that score is ranked again.",
        [
            new(HighQuality, "Among the 30 % of its market with the highest profitability and lowest debt."),
            new(LowQuality, "Among the 30 % of its market with the lowest profitability and highest debt."),
        ]),
        new(Dividend, "Dividend", "Cash dividends paid over the last twelve reported months ÷ market capitalization (both in EUR), ranked among the dividend payers of the stock's market.",
        [
            new(HighDividend, "Among the 30 % of its market's dividend payers with the highest dividend yield."),
            new(NoDividend, "Paid no cash dividend over the last twelve reported months."),
        ]),
        new(Cycle, "Cycle", "From the sector, by Morningstar's three super-sectors.",
        [
            new(Cyclical, "Materials, Consumer Discretionary, Financials, Real Estate: profits follow the business cycle."),
            new(Sensitive, "Communication Services, Energy, Industrials, Information Technology: moderately tied to the economy."),
            new(Defensive, "Consumer Staples, Health Care, Utilities: demand stays steady in downturns."),
        ]),
        new(BlueChip, "Blue chip", "Large cap in its market and a positive net income in each of its last three reported fiscal years.",
        [
            new(BlueChipLabel, "A large, established company: large cap in its market and profitable in each of its last three fiscal years."),
        ]),
    ];

    private static readonly Dictionary<string, string> DimensionByLabel =
        Dimensions.SelectMany(d => d.Labels.Select(l => (l.Name, d.Key))).ToDictionary(x => x.Name, x => x.Key, StringComparer.OrdinalIgnoreCase);

    /// <summary>The dimension of a label, or null for an unknown label.</summary>
    public static string? DimensionOf(string label) => DimensionByLabel.GetValueOrDefault(label.Trim());

    /// <summary>The label's canonical spelling (case-insensitive lookup), or null.</summary>
    public static string? Canonical(string label) =>
        Dimensions.SelectMany(d => d.Labels).FirstOrDefault(l => string.Equals(l.Name, label.Trim(), StringComparison.OrdinalIgnoreCase))?.Name;

    /// <summary>Position of a dimension in <see cref="Dimensions"/> (display order).</summary>
    public static int Order(string dimension)
    {
        for (var i = 0; i < Dimensions.Count; i++) if (Dimensions[i].Key == dimension) return i;
        return Dimensions.Count;
    }
}

/// <summary>An input of the classifier: a value with its date, or the reason it is missing.</summary>
public sealed record Measure(double? Value, DateOnly? AsOf, bool IsSimulated, string? Missing)
{
    public static Measure Of(double value, DateOnly asOf, bool simulated = false) => new(value, asOf, simulated, null);
    public static Measure None(string reason) => new(null, null, false, reason);
    public bool Has => Value is not null;
}

/// <summary>
/// Everything the classifier needs about one company. Amounts are already in EUR; yields are fractions. Missing values
/// carry their reason (<see cref="Measure.Missing"/>).
/// </summary>
public sealed record ClassifierInput(
    int AssetId,
    string? Market,
    string? Sector,
    bool IsFinancial,
    Measure MarketCapEur,
    Measure EarningsYield,
    Measure BookYield,
    Measure SalesYield,
    Measure ReturnOnEquity,
    Measure DebtToEquity,
    Measure DividendYield,
    Measure ProfitableYears,
    Measure Momentum,
    Measure Volatility);

/// <summary>The label of one dimension for one company (mirrors <c>Domain.StockClassification</c>).</summary>
public sealed record LabelResult(
    int AssetId, string Dimension, string? Label, double? Value, double? Percentile, string? PeerGroup, int PeerCount,
    string Explanation, DateOnly? AsOf, bool IsSimulated);

/// <summary>
/// Labels a universe of companies (AMIR-65, formula reference F-CLS-001..008). Pure: no I/O, deterministic. Ranked labels
/// compare a stock only with the stocks of its own market (ISO country of the listing) that have the same input, and only
/// when at least <see cref="MinPeers"/> do; the top and bottom 30 % get the labels (Fama–French breakpoints), the middle
/// none (Style: Blend). Size follows MSCI's cumulative-coverage method (the first 70 % of the market's capitalization are Large, the other index members Mid; no Small cap, since Matrix covers index members only).
/// </summary>
public static class StockClassifier
{
    public const int MinPeers = 10;
    public const double HighPercentile = 0.7;
    public const double LowPercentile = 0.3;
    public const double LargeCapCoverage = 0.70;
    public const int ProfitableYearsForBlueChip = 3;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Morningstar super-sector of a GICS sector, or null (unclassified or unknown sector).</summary>
    public static string? CycleOf(string? sector) => sector switch
    {
        "Materials" or "Consumer Discretionary" or "Financials" or "Real Estate" => StockLabelCatalog.Cyclical,
        "Communication Services" or "Energy" or "Industrials" or "Information Technology" => StockLabelCatalog.Sensitive,
        "Consumer Staples" or "Health Care" or "Utilities" => StockLabelCatalog.Defensive,
        _ => null,
    };

    /// <summary>
    /// F-CLS-001: percentile rank (r̄ − 1) ÷ (n − 1) with r̄ the 1-based ascending rank, ties sharing their average rank:
    /// 0 for the lowest, 1 for the highest value. A single value ranks 0.5.
    /// </summary>
    public static Dictionary<int, double> PercentileRanks(IReadOnlyList<(int Id, double Value)> values)
    {
        var result = new Dictionary<int, double>();
        var n = values.Count;
        if (n == 0) return result;
        if (n == 1) { result[values[0].Id] = 0.5; return result; }
        var sorted = values.OrderBy(v => v.Value).ThenBy(v => v.Id).ToList();
        var i = 0;
        while (i < n)
        {
            var j = i;
            while (j + 1 < n && sorted[j + 1].Value == sorted[i].Value) j++;
            var averageRank = (i + j) / 2.0 + 1;
            for (var k = i; k <= j; k++) result[sorted[k].Id] = (averageRank - 1) / (n - 1);
            i = j + 1;
        }
        return result;
    }

    /// <summary>Closes the price measures need: today's close and 252 before it (one year of daily returns).</summary>
    public const int PriceWindow = 253;
    /// <summary>Closes skipped at the end by 12-1 momentum (about one month).</summary>
    public const int MomentumSkip = 21;

    /// <summary>
    /// F-CLS-002: 12-1 momentum P[t−21] ÷ P[t−252] − 1 of adjusted closes (oldest first, t = last); null with fewer than
    /// <see cref="PriceWindow"/> closes or a non-positive close.
    /// </summary>
    public static double? Momentum12To1(IReadOnlyList<double> closes)
    {
        if (closes.Count < PriceWindow) return null;
        var t = closes.Count - 1;
        double start = closes[t - (PriceWindow - 1)], end = closes[t - MomentumSkip];
        return start > 0 && end > 0 ? end / start - 1 : null;
    }

    /// <summary>
    /// F-CLS-002: annualized volatility of the last 252 daily simple returns of adjusted closes, sample standard deviation
    /// (n − 1) × √252 (<c>AnalyticsConventions</c>); null with fewer than <see cref="PriceWindow"/> closes or a non-positive close.
    /// </summary>
    public static double? AnnualizedVolatility(IReadOnlyList<double> closes)
    {
        if (closes.Count < PriceWindow) return null;
        var returns = new double[PriceWindow - 1];
        var first = closes.Count - PriceWindow;
        for (var i = 0; i < returns.Length; i++)
        {
            double previous = closes[first + i], current = closes[first + i + 1];
            if (previous <= 0 || current <= 0) return null;
            returns[i] = current / previous - 1;
        }
        return new PortfolioOptimizer.Optimization.Statistics.PerformanceMetrics().AnnualizedVolatility(returns).Value;
    }

    public static IReadOnlyList<LabelResult> Classify(IReadOnlyList<ClassifierInput> stocks)
    {
        var results = new List<LabelResult>();
        var sizes = new Dictionary<int, LabelResult>();
        foreach (var market in stocks.GroupBy(s => s.Market ?? ""))
        {
            var peers = market.ToList();
            var name = market.Key == "" ? null : market.Key;
            foreach (var r in SizeLabels(peers, name)) { results.Add(r); sizes[r.AssetId] = r; }
            results.AddRange(StyleLabels(peers, name));
            results.AddRange(SingleRank(peers, name, StockLabelCatalog.Momentum, s => s.Momentum, StockLabelCatalog.HighMomentum, StockLabelCatalog.LowMomentum,
                (s, pct, n) => $"12-1 return {Pct(s.Momentum.Value!.Value)} is higher than that of {Pct(pct)} of {n} stocks of the {name} market"));
            results.AddRange(SingleRank(peers, name, StockLabelCatalog.Volatility, s => s.Volatility, StockLabelCatalog.HighVolatility, StockLabelCatalog.LowVolatility,
                (s, pct, n) => $"Volatility {Pct(s.Volatility.Value!.Value)} a year is higher than that of {Pct(pct)} of {n} stocks of the {name} market"));
            results.AddRange(QualityLabels(peers, name));
            results.AddRange(DividendLabels(peers, name));
        }
        foreach (var s in stocks)
        {
            var cycle = CycleOf(s.Sector);
            results.Add(new LabelResult(s.AssetId, StockLabelCatalog.Cycle, cycle, null, null, null, 0,
                cycle is null ? "No sector is recorded for this stock." : $"Sector {s.Sector} belongs to the {cycle.ToLowerInvariant()} super-sector.",
                null, false));
            results.Add(BlueChipLabel(s, sizes.GetValueOrDefault(s.AssetId)));
        }
        return results;
    }

    /// <summary>F-CLS-003: cumulative share of the market's capitalization held by larger companies decides Large or Mid cap.</summary>
    private static IEnumerable<LabelResult> SizeLabels(List<ClassifierInput> peers, string? market)
    {
        var withCap = peers.Where(p => p.MarketCapEur.Value is > 0).OrderByDescending(p => p.MarketCapEur.Value).ThenBy(p => p.AssetId).ToList();
        var total = withCap.Sum(p => p.MarketCapEur.Value!.Value);
        var enough = market is not null && withCap.Count >= MinPeers;
        var before = 0d;
        var shareBefore = new Dictionary<int, double>();
        foreach (var p in withCap) { shareBefore[p.AssetId] = before / total; before += p.MarketCapEur.Value!.Value; }
        foreach (var p in peers)
        {
            var m = p.MarketCapEur;
            if (!m.Has || m.Value <= 0)
            {
                yield return Missing(p, StockLabelCatalog.Size, market, withCap.Count, m.Missing ?? "Market capitalization is not positive.");
                continue;
            }
            if (!enough)
            {
                yield return TooFew(p, StockLabelCatalog.Size, market, withCap.Count, m);
                continue;
            }
            var share = shareBefore[p.AssetId];
            var label = share < LargeCapCoverage ? StockLabelCatalog.LargeCap : StockLabelCatalog.MidCap;
            yield return new LabelResult(p.AssetId, StockLabelCatalog.Size, label, m.Value, share, market, withCap.Count,
                share == 0
                    ? $"Market cap {Eur(m.Value!.Value)}: the largest company of the {market} market ({withCap.Count} companies; Large while larger companies hold below 70 % of the market)."
                    : $"Market cap {Eur(m.Value!.Value)}; larger companies hold {Pct(share)} of the {market} market's capitalization ({withCap.Count} companies; Large below 70 %, otherwise Mid).",
                m.AsOf, m.IsSimulated);
        }
    }

    /// <summary>F-CLS-004: value score = mean percentile rank of B/P, E/P, S/P (≥ 2 of them), ranked again.</summary>
    private static IEnumerable<LabelResult> StyleLabels(List<ClassifierInput> peers, string? market)
    {
        var metrics = new (string Name, Func<ClassifierInput, Measure> Get)[]
        {
            ("book-to-price", p => p.BookYield), ("earnings-to-price", p => p.EarningsYield), ("sales-to-price", p => p.SalesYield),
        };
        var ranks = metrics.Select(m =>
        {
            var values = peers.Where(p => m.Get(p).Has).Select(p => (p.AssetId, m.Get(p).Value!.Value)).ToList();
            return values.Count >= MinPeers ? PercentileRanks(values) : [];
        }).ToList();
        var scores = new Dictionary<int, (double Score, int Count)>();
        foreach (var p in peers)
        {
            var own = ranks.Select(r => r.TryGetValue(p.AssetId, out var v) ? v : (double?)null).Where(v => v is not null).Select(v => v!.Value).ToList();
            if (own.Count >= 2) scores[p.AssetId] = (own.Average(), own.Count);
        }
        var scoreRanks = scores.Count >= MinPeers ? PercentileRanks(scores.Select(kv => (kv.Key, kv.Value.Score)).ToList()) : [];
        foreach (var p in peers)
        {
            var inputs = metrics.Select(m => m.Get(p)).ToList();
            var asOf = inputs.Where(i => i.Has).Select(i => i.AsOf).Max();
            var simulated = inputs.Any(i => i.Has && i.IsSimulated);
            if (market is null) { yield return Missing(p, StockLabelCatalog.Style, null, 0, "The stock's market is not recorded."); continue; }
            if (!scores.TryGetValue(p.AssetId, out var s))
            {
                var missing = metrics.Zip(inputs).Where(x => !x.Second.Has).Select(x => $"{x.First.Name}: {x.Second.Missing}");
                yield return new LabelResult(p.AssetId, StockLabelCatalog.Style, null, null, null, market, scores.Count,
                    $"Needs at least two of book-, earnings- and sales-to-price ranked among {MinPeers}+ stocks of its market. {string.Join(" ", missing)}".Trim(),
                    asOf, simulated);
                continue;
            }
            if (scoreRanks.Count == 0) { yield return TooFew(p, StockLabelCatalog.Style, market, scores.Count, Measure.Of(s.Score, asOf ?? default, simulated)); continue; }
            var pct = scoreRanks[p.AssetId];
            var label = pct >= HighPercentile ? StockLabelCatalog.Value : pct <= LowPercentile ? StockLabelCatalog.Growth : StockLabelCatalog.Blend;
            yield return new LabelResult(p.AssetId, StockLabelCatalog.Style, label, s.Score, pct, market, scores.Count,
                $"Cheaper than {Pct(pct)} of {scores.Count} stocks of the {market} market by book, earnings and sales relative to price ({s.Count} of 3 measures; top 30 % Value, bottom 30 % Growth).",
                asOf, simulated);
        }
    }

    /// <summary>F-CLS-006: quality score = mean percentile rank of ROE and −debt/equity (financials: ROE only), ranked again.</summary>
    private static IEnumerable<LabelResult> QualityLabels(List<ClassifierInput> peers, string? market)
    {
        var roe = peers.Where(p => p.ReturnOnEquity.Has).Select(p => (p.AssetId, p.ReturnOnEquity.Value!.Value)).ToList();
        var roeRanks = roe.Count >= MinPeers ? PercentileRanks(roe) : [];
        var leverage = peers.Where(p => !p.IsFinancial && p.DebtToEquity.Has).Select(p => (p.AssetId, -p.DebtToEquity.Value!.Value)).ToList();
        var leverageRanks = leverage.Count >= MinPeers ? PercentileRanks(leverage) : [];
        var scores = new Dictionary<int, double>();
        foreach (var p in peers)
        {
            if (!roeRanks.TryGetValue(p.AssetId, out var r)) continue;
            scores[p.AssetId] = !p.IsFinancial && leverageRanks.TryGetValue(p.AssetId, out var l) ? (r + l) / 2 : r;
        }
        var scoreRanks = scores.Count >= MinPeers ? PercentileRanks(scores.Select(kv => (kv.Key, kv.Value)).ToList()) : [];
        foreach (var p in peers)
        {
            var asOf = new[] { p.ReturnOnEquity, p.DebtToEquity }.Where(i => i.Has).Select(i => i.AsOf).Max();
            var simulated = p.ReturnOnEquity is { Has: true, IsSimulated: true } || p.DebtToEquity is { Has: true, IsSimulated: true };
            if (market is null) { yield return Missing(p, StockLabelCatalog.Quality, null, 0, "The stock's market is not recorded."); continue; }
            if (!p.ReturnOnEquity.Has) { yield return Missing(p, StockLabelCatalog.Quality, market, scores.Count, $"Return on equity: {p.ReturnOnEquity.Missing}"); continue; }
            if (scoreRanks.Count == 0) { yield return TooFew(p, StockLabelCatalog.Quality, market, scores.Count, p.ReturnOnEquity); continue; }
            var pct = scoreRanks[p.AssetId];
            var label = pct >= HighPercentile ? StockLabelCatalog.HighQuality : pct <= LowPercentile ? StockLabelCatalog.LowQuality : null;
            var debt = p.IsFinancial ? "return on equity only (a financial company)"
                : p.DebtToEquity.Has && leverageRanks.ContainsKey(p.AssetId) ? $"debt/equity {p.DebtToEquity.Value!.Value.ToString("0.00", Inv)}"
                : $"return on equity only (debt/equity: {p.DebtToEquity.Missing ?? "too few peers"})";
            yield return new LabelResult(p.AssetId, StockLabelCatalog.Quality, label, scores[p.AssetId], pct, market, scores.Count,
                $"Return on equity {Pct(p.ReturnOnEquity.Value!.Value)}, {debt}: better than {Pct(pct)} of {scores.Count} stocks of the {market} market (top 30 % High, bottom 30 % Low quality).",
                asOf, simulated);
        }
    }

    /// <summary>F-CLS-007: dividend yield ranked among the market's payers; a reported zero is "No dividend".</summary>
    private static IEnumerable<LabelResult> DividendLabels(List<ClassifierInput> peers, string? market)
    {
        var payers = peers.Where(p => p.DividendYield.Value is > 0).Select(p => (p.AssetId, p.DividendYield.Value!.Value)).ToList();
        var ranks = market is not null && payers.Count >= MinPeers ? PercentileRanks(payers) : [];
        foreach (var p in peers)
        {
            var d = p.DividendYield;
            if (!d.Has) { yield return Missing(p, StockLabelCatalog.Dividend, market, payers.Count, d.Missing ?? "No dividend figure."); continue; }
            if (d.Value <= 0)
            {
                yield return new LabelResult(p.AssetId, StockLabelCatalog.Dividend, StockLabelCatalog.NoDividend, 0, null, market, payers.Count,
                    "The company reports no cash dividends paid over the last twelve months.", d.AsOf, d.IsSimulated);
                continue;
            }
            if (ranks.Count == 0) { yield return TooFew(p, StockLabelCatalog.Dividend, market, payers.Count, d); continue; }
            var pct = ranks[p.AssetId];
            yield return new LabelResult(p.AssetId, StockLabelCatalog.Dividend, pct >= HighPercentile ? StockLabelCatalog.HighDividend : null, d.Value, pct,
                market, payers.Count,
                $"Dividend yield {Pct(d.Value!.Value)} is higher than that of {Pct(pct)} of {payers.Count} dividend payers of the {market} market (top 30 % High dividend).",
                d.AsOf, d.IsSimulated);
        }
    }

    /// <summary>F-CLS-005 (momentum, volatility): one input ranked within the market; top 30 % <paramref name="high"/>, bottom 30 % <paramref name="low"/>.</summary>
    private static IEnumerable<LabelResult> SingleRank(List<ClassifierInput> peers, string? market, string dimension, Func<ClassifierInput, Measure> get,
        string high, string low, Func<ClassifierInput, double, int, string> explain)
    {
        var values = peers.Where(p => get(p).Has).Select(p => (p.AssetId, get(p).Value!.Value)).ToList();
        var ranks = market is not null && values.Count >= MinPeers ? PercentileRanks(values) : [];
        foreach (var p in peers)
        {
            var m = get(p);
            if (!m.Has) { yield return Missing(p, dimension, market, values.Count, m.Missing ?? "No value."); continue; }
            if (ranks.Count == 0) { yield return TooFew(p, dimension, market, values.Count, m); continue; }
            var pct = ranks[p.AssetId];
            var label = pct >= HighPercentile ? high : pct <= LowPercentile ? low : null;
            yield return new LabelResult(p.AssetId, dimension, label, m.Value, pct, market, values.Count,
                explain(p, pct, values.Count) + " (top and bottom 30 % are labelled).", m.AsOf, m.IsSimulated);
        }
    }

    /// <summary>F-CLS-008: Large cap and a positive net income in each of the last three reported fiscal years.</summary>
    private static LabelResult BlueChipLabel(ClassifierInput s, LabelResult? size)
    {
        var p = s.ProfitableYears;
        var simulated = (size?.IsSimulated ?? false) || p.IsSimulated;
        if (size?.Label is null)
            return new LabelResult(s.AssetId, StockLabelCatalog.BlueChip, null, null, null, s.Market, 0, "No size label, so it cannot be a blue chip.", size?.AsOf, simulated);
        if (size.Label != StockLabelCatalog.LargeCap)
            return new LabelResult(s.AssetId, StockLabelCatalog.BlueChip, null, null, null, s.Market, 0, $"{size.Label}, not large cap in its market.", size.AsOf, simulated);
        if (!p.Has)
            return new LabelResult(s.AssetId, StockLabelCatalog.BlueChip, null, null, null, s.Market, 0, $"Large cap, but {p.Missing}", size.AsOf, simulated);
        var years = (int)p.Value!.Value;
        var asOf = new[] { size.AsOf, p.AsOf }.Max();
        return years >= ProfitableYearsForBlueChip
            ? new LabelResult(s.AssetId, StockLabelCatalog.BlueChip, StockLabelCatalog.BlueChipLabel, years, null, s.Market, 0,
                $"Large cap and a positive net income in each of its last {ProfitableYearsForBlueChip} fiscal years.", asOf, simulated)
            : new LabelResult(s.AssetId, StockLabelCatalog.BlueChip, null, years, null, s.Market, 0,
                $"Large cap, but net income was positive in only {years} of its last {ProfitableYearsForBlueChip} fiscal years.", asOf, simulated);
    }

    private static LabelResult Missing(ClassifierInput p, string dimension, string? market, int peers, string reason) =>
        new(p.AssetId, dimension, null, null, null, market, peers, market is null ? "The stock's market is not recorded." : reason, null, false);

    private static LabelResult TooFew(ClassifierInput p, string dimension, string? market, int peers, Measure m) =>
        new(p.AssetId, dimension, null, m.Value, null, market, peers,
            market is null ? "The stock's market is not recorded."
                : $"Only {peers} stocks of the {market} market have this figure; labels need at least {MinPeers} to compare with.",
            m.AsOf, m.IsSimulated);

    private static string Pct(double fraction) => (fraction * 100).ToString("0.#", Inv) + " %";

    private static string Eur(double amount) => amount switch
    {
        >= 1e12 => "EUR " + (amount / 1e12).ToString("0.##", Inv) + " tn",
        >= 1e9 => "EUR " + (amount / 1e9).ToString("0.##", Inv) + " bn",
        _ => "EUR " + (amount / 1e6).ToString("0.##", Inv) + " m",
    };
}
