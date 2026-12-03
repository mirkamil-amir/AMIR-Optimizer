using PortfolioOptimizer.Application.MarketData;

namespace PortfolioOptimizer.UnitTests.MarketData;

/// <summary>Stock labels (AMIR-65, F-CLS-001..008) with hand-computed expectations.</summary>
public sealed class StockClassifierTests
{
    private static readonly DateOnly Day = new(2026, 11, 30);
    private static readonly Measure None = Measure.None("not reported.");

    private static ClassifierInput Stock(int id, string? market = "US", string? sector = "Industrials", bool financial = false,
        double? cap = null, double? ep = null, double? bp = null, double? sp = null, double? roe = null, double? de = null,
        double? dividend = null, int? profitable = null, double? momentum = null, double? volatility = null)
    {
        Measure M(double? v) => v is { } x ? Measure.Of(x, Day) : None;
        return new ClassifierInput(id, market, sector, financial, M(cap), M(ep), M(bp), M(sp), M(roe), M(de), M(dividend),
            M(profitable), M(momentum), M(volatility));
    }

    private static LabelResult Of(IReadOnlyList<LabelResult> results, int id, string dimension) =>
        results.Single(r => r.AssetId == id && r.Dimension == dimension);

    [Fact]
    public void PercentileRanks_AreZeroToOne_WithTiesAveraged()
    {
        var r = StockClassifier.PercentileRanks([(1, 10), (2, 20), (3, 20), (4, 40)]);
        Assert.Equal(0, r[1], 12);
        Assert.Equal(0.5, r[2], 12); // ranks 2 and 3 → 2.5 → (2.5 − 1) / 3
        Assert.Equal(0.5, r[3], 12);
        Assert.Equal(1, r[4], 12);
        Assert.Equal(0.5, StockClassifier.PercentileRanks([(7, 3.0)])[7], 12);
        Assert.Empty(StockClassifier.PercentileRanks([]));
    }

    [Fact]
    public void Momentum_IsTwelveMinusOneReturn()
    {
        var closes = Enumerable.Range(0, 260).Select(i => 100.0 + i).ToList();
        // t = 259: P[t − 21] = P[238] = 338, P[t − 252] = P[7] = 107.
        Assert.Equal(338.0 / 107.0 - 1, StockClassifier.Momentum12To1(closes)!.Value, 12);
        Assert.Null(StockClassifier.Momentum12To1(closes.Take(252).ToList()));
    }

    [Fact]
    public void Volatility_IsSampleStandardDeviationOfTheLastYear_Annualized()
    {
        var closes = new List<double> { 50, 40 }; // older than the window: ignored
        var price = 100.0;
        for (var i = 0; i < 253; i++) { closes.Add(price); price *= i % 2 == 0 ? 1.02 : 0.99; }
        var window = closes.Skip(closes.Count - 253).ToList();
        var returns = window.Zip(window.Skip(1), (a, b) => b / a - 1).ToList();
        var mean = returns.Average();
        var expected = Math.Sqrt(returns.Sum(x => (x - mean) * (x - mean)) / (returns.Count - 1) * 252);
        Assert.Equal(expected, StockClassifier.AnnualizedVolatility(closes)!.Value, 12);
        Assert.Null(StockClassifier.AnnualizedVolatility(closes.Take(100).ToList()));
    }

    [Fact]
    public void Size_IsLargeUpTo70PercentCoverage_OtherwiseMid()
    {
        double[] caps = [50, 10, 10, 5, 5, 5, 5, 4, 3, 3]; // total 100
        var stocks = caps.Select((c, i) => Stock(i + 1, cap: c)).ToList();
        var r = StockClassifier.Classify(stocks);
        // Share held by larger companies: 0, .50, .60 → Large; .70 and beyond → Mid (no Small cap: index members only).
        string[] expected = ["Large cap", "Large cap", "Large cap", "Mid cap", "Mid cap", "Mid cap", "Mid cap", "Mid cap", "Mid cap", "Mid cap"];
        for (var i = 0; i < caps.Length; i++) Assert.Equal(expected[i], Of(r, i + 1, StockLabelCatalog.Size).Label);
        Assert.Equal(0.7, Of(r, 4, StockLabelCatalog.Size).Percentile!.Value, 12);
        Assert.Equal(10, Of(r, 4, StockLabelCatalog.Size).PeerCount);
    }

    [Fact]
    public void Style_RanksTheAverageOfValueRatios_Top30Value_Bottom30Growth()
    {
        // Ten stocks; B/P and E/P both rise with the id, sales-to-price missing → score rank = id rank.
        var stocks = Enumerable.Range(1, 10).Select(i => Stock(i, bp: i, ep: i * 0.01)).ToList();
        stocks.Add(Stock(11, bp: 5)); // one measure only: no style label
        var r = StockClassifier.Classify(stocks);
        // pct = (rank − 1) / 9: ids 8–10 ≥ 0.7 → Value; ids 1–3 ≤ 0.3 (0, .11, .22) → Growth; id 4 (.33) → Blend.
        foreach (var id in new[] { 8, 9, 10 }) Assert.Equal("Value", Of(r, id, StockLabelCatalog.Style).Label);
        foreach (var id in new[] { 1, 2, 3 }) Assert.Equal("Growth", Of(r, id, StockLabelCatalog.Style).Label);
        foreach (var id in new[] { 4, 5, 6, 7 }) Assert.Equal("Blend", Of(r, id, StockLabelCatalog.Style).Label);
        Assert.Null(Of(r, 11, StockLabelCatalog.Style).Label);
        Assert.Contains("at least two", Of(r, 11, StockLabelCatalog.Style).Explanation);
    }

    [Fact]
    public void FewerThanTenPeers_GiveNoRankedLabel()
    {
        var stocks = Enumerable.Range(1, 9).Select(i => Stock(i, cap: i, momentum: i, volatility: i)).ToList();
        var r = StockClassifier.Classify(stocks);
        Assert.All(r.Where(x => x.Dimension is StockLabelCatalog.Size or StockLabelCatalog.Momentum or StockLabelCatalog.Volatility),
            x => { Assert.Null(x.Label); Assert.Contains("at least 10", x.Explanation); });
    }

    [Fact]
    public void PeersAreTheSameMarketOnly()
    {
        // Ten US stocks rank among themselves; a single German stock with the highest momentum gets no label.
        var stocks = Enumerable.Range(1, 10).Select(i => Stock(i, momentum: i * 0.01)).Append(Stock(99, market: "DE", momentum: 5)).ToList();
        var r = StockClassifier.Classify(stocks);
        Assert.Equal("High momentum", Of(r, 10, StockLabelCatalog.Momentum).Label);
        Assert.Equal("Low momentum", Of(r, 1, StockLabelCatalog.Momentum).Label);
        Assert.Null(Of(r, 5, StockLabelCatalog.Momentum).Label);
        Assert.Null(Of(r, 99, StockLabelCatalog.Momentum).Label);
        Assert.Equal("High volatility", StockClassifier.Classify(Enumerable.Range(1, 10).Select(i => Stock(i, volatility: i)).ToList())
            .Single(x => x.AssetId == 10 && x.Dimension == StockLabelCatalog.Volatility).Label);
    }

    [Fact]
    public void Dividend_ZeroIsNoDividend_PayersAreRankedAmongThemselves()
    {
        var stocks = Enumerable.Range(1, 10).Select(i => Stock(i, dividend: i * 0.005)).ToList();
        stocks.Add(Stock(11, dividend: 0));
        stocks.Add(Stock(12));
        var r = StockClassifier.Classify(stocks);
        Assert.Equal("No dividend", Of(r, 11, StockLabelCatalog.Dividend).Label);
        Assert.Equal("High dividend", Of(r, 10, StockLabelCatalog.Dividend).Label);
        Assert.Equal("High dividend", Of(r, 8, StockLabelCatalog.Dividend).Label);
        Assert.Null(Of(r, 7, StockLabelCatalog.Dividend).Label);
        Assert.Null(Of(r, 1, StockLabelCatalog.Dividend).Label); // a low yield is no label
        Assert.Null(Of(r, 12, StockLabelCatalog.Dividend).Label);
        Assert.Equal(10, Of(r, 1, StockLabelCatalog.Dividend).PeerCount);
    }

    [Fact]
    public void Quality_CombinesReturnOnEquityAndLowDebt_FinancialsUseReturnOnEquityOnly()
    {
        // ROE rises with the id, debt/equity too: ROE rank and leverage rank cancel for non-financials → all equal → Blend-like (no label).
        var stocks = Enumerable.Range(1, 10).Select(i => Stock(i, roe: i * 0.02, de: i)).ToList();
        var r = StockClassifier.Classify(stocks);
        Assert.All(Enumerable.Range(1, 10), id => Assert.Null(Of(r, id, StockLabelCatalog.Quality).Label));

        var banks = Enumerable.Range(1, 10).Select(i => Stock(i, sector: "Financials", financial: true, roe: i * 0.02, de: i)).ToList();
        var b = StockClassifier.Classify(banks);
        Assert.Equal("High quality", Of(b, 10, StockLabelCatalog.Quality).Label);
        Assert.Equal("Low quality", Of(b, 1, StockLabelCatalog.Quality).Label);
        Assert.Contains("financial", Of(b, 10, StockLabelCatalog.Quality).Explanation);
    }

    [Fact]
    public void Cycle_FollowsMorningstarSuperSectors()
    {
        Assert.Equal("Cyclical", StockClassifier.CycleOf("Financials"));
        Assert.Equal("Sensitive", StockClassifier.CycleOf("Information Technology"));
        Assert.Equal("Defensive", StockClassifier.CycleOf("Utilities"));
        Assert.Null(StockClassifier.CycleOf(null));
        Assert.Null(StockClassifier.CycleOf("Something else"));
    }

    [Fact]
    public void BlueChip_IsLargeCapProfitableInThreeYears()
    {
        double[] caps = [50, 10, 10, 5, 5, 5, 5, 4, 3, 3];
        var stocks = caps.Select((c, i) => Stock(i + 1, cap: c, profitable: i == 1 ? 2 : 3)).ToList();
        var r = StockClassifier.Classify(stocks);
        Assert.Equal("Blue chip", Of(r, 1, StockLabelCatalog.BlueChip).Label);
        Assert.Null(Of(r, 2, StockLabelCatalog.BlueChip).Label); // large but one loss year
        Assert.Contains("only 2", Of(r, 2, StockLabelCatalog.BlueChip).Explanation);
        Assert.Null(Of(r, 5, StockLabelCatalog.BlueChip).Label); // mid cap
    }

    [Fact]
    public void UnknownMarket_GetsOnlyTheCycleLabel()
    {
        var stocks = Enumerable.Range(1, 12).Select(i => Stock(i, market: null, sector: "Utilities", cap: i, momentum: i, volatility: i, bp: i, ep: i)).ToList();
        var r = StockClassifier.Classify(stocks);
        Assert.All(r.Where(x => x.Dimension != StockLabelCatalog.Cycle), x => Assert.Null(x.Label));
        Assert.All(r.Where(x => x.Dimension == StockLabelCatalog.Cycle), x => Assert.Equal("Defensive", x.Label));
    }

    [Fact]
    public void Catalog_LabelsAreUnique_AndMapToTheirDimension()
    {
        var all = StockLabelCatalog.Dimensions.SelectMany(d => d.Labels.Select(l => l.Name)).ToList();
        Assert.Equal(all.Count, all.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(StockLabelCatalog.Size, StockLabelCatalog.DimensionOf("large CAP"));
        Assert.Equal("Large cap", StockLabelCatalog.Canonical("large CAP"));
        Assert.Null(StockLabelCatalog.DimensionOf("Cheap"));
        Assert.Equal(8, StockLabelCatalog.Dimensions.Count);
    }
}
