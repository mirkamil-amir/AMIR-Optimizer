using PortfolioOptimizer.Application.Common;
using PortfolioOptimizer.Application.Optimization;
using PortfolioOptimizer.Domain;
using PortfolioOptimizer.Optimization.Portfolio;

namespace PortfolioOptimizer.UnitTests.Optimization;

/// <summary>
/// The owner's setup of 2026-12-03 (AMIR-67): 46 stocks of eight markets with ranges on every sector, market, currency and
/// label – each kind fits alone, together they do not. Groups as stored in the catalogue that day; feasibility depends only on
/// groups and limits, so the returns and covariances are plain synthetic numbers.
/// </summary>
public class SetupCheckOwnerCaseTests
{
    // symbol,sector,market,currency,labels (dimension=label;…)
    private const string Stocks = """
AAPL,Information Technology,US,USD,BlueChip=Blue chip;Cycle=Sensitive;Quality=High quality;Size=Large cap;Style=Growth;Volatility=Low volatility
ACGL,Financials,US,USD,Cycle=Cyclical;Size=Mid cap;Style=Value;Volatility=Low volatility
AEE,Utilities,US,USD,Cycle=Defensive;Quality=Low quality;Size=Mid cap;Style=Blend;Volatility=Low volatility
AENA.MC,Industrials,ES,EUR,BlueChip=Blue chip;Cycle=Sensitive;Momentum=High momentum;Quality=High quality;Size=Large cap;Style=Growth;Volatility=Low volatility
AFL,Financials,US,USD,Cycle=Cyclical;Size=Mid cap;Style=Blend;Volatility=Low volatility
AIZ,Financials,US,USD,Cycle=Cyclical;Momentum=High momentum;Size=Mid cap;Style=Value;Volatility=Low volatility
AJG,Financials,US,USD,Cycle=Cyclical;Quality=Low quality;Size=Mid cap;Style=Blend
ALL,Financials,US,USD,Cycle=Cyclical;Quality=High quality;Size=Mid cap;Style=Value;Volatility=Low volatility
ALLE,Industrials,US,USD,Cycle=Sensitive;Quality=High quality;Size=Mid cap;Style=Blend
ALV.DE,Financials,DE,EUR,BlueChip=Blue chip;Cycle=Cyclical;Momentum=High momentum;Quality=High quality;Size=Large cap;Style=Blend;Volatility=Low volatility
APA,Energy,US,USD,Cycle=Sensitive;Momentum=High momentum;Quality=High quality;Size=Mid cap;Style=Value;Volatility=High volatility
BBY.L,Materials,GB,GBP,Cycle=Cyclical;Quality=High quality;Size=Mid cap;Style=Value
BGEO.L,Financials,GB,GBP,Cycle=Cyclical;Momentum=High momentum;Quality=High quality;Size=Mid cap;Style=Value;Volatility=High volatility
BRK-B,Financials,US,USD,BlueChip=Blue chip;Cycle=Cyclical;Quality=Low quality;Size=Large cap;Style=Value;Volatility=Low volatility
CB,Financials,US,USD,Cycle=Cyclical;Size=Mid cap;Style=Value;Volatility=Low volatility
CBOE,Financials,US,USD,Cycle=Cyclical;Momentum=High momentum;Quality=High quality;Size=Mid cap;Style=Growth
CINF,Financials,US,USD,Cycle=Cyclical;Size=Mid cap;Style=Value;Volatility=Low volatility
CME,Financials,US,USD,Cycle=Cyclical;Dividend=High dividend;Size=Mid cap;Style=Growth;Volatility=Low volatility
CS.PA,Financials,FR,EUR,BlueChip=Blue chip;Cycle=Cyclical;Dividend=High dividend;Momentum=High momentum;Quality=High quality;Size=Large cap;Style=Blend;Volatility=Low volatility
DB1.DE,Financials,DE,EUR,BlueChip=Blue chip;Cycle=Cyclical;Momentum=High momentum;Quality=High quality;Size=Large cap;Style=Growth;Volatility=Low volatility
DBK.DE,Financials,DE,EUR,BlueChip=Blue chip;Cycle=Cyclical;Size=Large cap;Style=Value;Volatility=High volatility
ELE.MC,Utilities,ES,EUR,BlueChip=Blue chip;Cycle=Defensive;Momentum=High momentum;Quality=High quality;Size=Large cap;Style=Growth;Volatility=Low volatility
EOAN.DE,Utilities,DE,EUR,BlueChip=Blue chip;Cycle=Defensive;Momentum=High momentum;Size=Large cap;Style=Value;Volatility=Low volatility
GLE.PA,Financials,FR,EUR,Cycle=Cyclical;Quality=Low quality;Size=Mid cap;Style=Value;Volatility=High volatility
HEI.DE,Materials,DE,EUR,Cycle=Cyclical;Momentum=Low momentum;Size=Mid cap;Style=Blend;Volatility=High volatility
HNR1.DE,Financials,DE,EUR,Cycle=Cyclical;Quality=High quality;Size=Mid cap;Style=Blend;Volatility=Low volatility
HO.PA,Industrials,FR,EUR,Cycle=Sensitive;Quality=High quality;Size=Mid cap;Style=Growth
HOLN.SW,Materials,CH,CHF,Cycle=Cyclical;Momentum=Low momentum;Quality=High quality;Size=Mid cap;Style=Blend
HSX.L,Financials,GB,GBP,Cycle=Cyclical;Momentum=High momentum;Size=Mid cap;Style=Blend;Volatility=Low volatility
IAG.L,Consumer Discretionary,GB,GBP,Cycle=Cyclical;Size=Mid cap;Style=Value;Volatility=High volatility
IAG.MC,Industrials,ES,EUR,Cycle=Sensitive;Quality=High quality;Size=Mid cap;Style=Value;Volatility=High volatility
IBE.MC,Utilities,ES,EUR,BlueChip=Blue chip;Cycle=Defensive;Momentum=High momentum;Size=Large cap;Style=Growth;Volatility=Low volatility
III.L,Financials,GB,GBP,Cycle=Cyclical;Momentum=Low momentum;Quality=High quality;Size=Mid cap;Style=Value;Volatility=High volatility
ITX.MC,Consumer Discretionary,ES,EUR,BlueChip=Blue chip;Cycle=Cyclical;Quality=High quality;Size=Large cap;Style=Growth;Volatility=Low volatility
LOG.MC,Industrials,ES,EUR,Cycle=Sensitive;Dividend=High dividend;Momentum=High momentum;Quality=High quality;Size=Mid cap;Style=Blend;Volatility=Low volatility
MMM,Industrials,US,USD,Cycle=Sensitive;Size=Mid cap;Style=Growth
MO,Consumer Staples,US,USD,Cycle=Defensive;Dividend=High dividend;Momentum=High momentum;Size=Mid cap;Style=Blend;Volatility=Low volatility
MT.AS,Materials,NL,EUR,Cycle=Cyclical
MUV2.DE,Financials,DE,EUR,BlueChip=Blue chip;Cycle=Cyclical;Dividend=High dividend;Quality=High quality;Size=Large cap;Style=Value;Volatility=Low volatility
NOVN.SW,Health Care,CH,CHF,BlueChip=Blue chip;Cycle=Defensive;Dividend=High dividend;Momentum=High momentum;Size=Large cap;Style=Growth
NXT.L,Consumer Discretionary,GB,GBP,Cycle=Cyclical;Quality=High quality;Size=Mid cap;Style=Growth;Volatility=Low volatility
PUB.PA,Communication Services,FR,EUR,Cycle=Sensitive;Momentum=High momentum;Quality=High quality;Size=Mid cap;Style=Blend
SLHN.SW,Financials,CH,CHF,Cycle=Cyclical;Dividend=High dividend;Size=Mid cap;Style=Value;Volatility=Low volatility
TSCO.L,Consumer Staples,GB,GBP,BlueChip=Blue chip;Cycle=Defensive;Size=Large cap;Style=Blend;Volatility=Low volatility
TTE.PA,Energy,FR,EUR,BlueChip=Blue chip;Cycle=Sensitive;Momentum=High momentum;Size=Large cap;Style=Value;Volatility=Low volatility
ZURN.SW,Financials,CH,CHF,BlueChip=Blue chip;Cycle=Cyclical;Dividend=High dividend;Quality=High quality;Size=Large cap;Style=Value;Volatility=Low volatility
""";

    private static Dictionary<string, double> D(params (string Key, double Value)[] items) => items.ToDictionary(x => x.Key, x => x.Value);

    private static PortfolioSettings Settings => new()
    {
        MaxWeight = 0.35, CashReserve = 0.01, Objective = ObjectiveKind.MinimumVariance,
        SectorLimits = D(("Energy", 0.53), ("Materials", 0.57), ("Utilities", 0.53), ("Financials", 0.44), ("Health Care", 0.51), ("Industrials", 0.5),
            ("Consumer Staples", 0.66), ("Communication Services", 0.62), ("Consumer Discretionary", 0.6), ("Information Technology", 0.42)),
        SectorMinimums = D(("Energy", 0.16), ("Materials", 0.13), ("Utilities", 0.07), ("Financials", 0.1), ("Health Care", 0.05), ("Industrials", 0.1),
            ("Consumer Staples", 0.01), ("Communication Services", 0.09), ("Consumer Discretionary", 0.08), ("Information Technology", 0.15)),
        CountryLimits = D(("CH", 0.51), ("DE", 0.61), ("FR", 0.47), ("NL", 0.96)),
        CountryMinimums = D(("CH", 0.21), ("DE", 0.26), ("ES", 0.23), ("FR", 0.24), ("NL", 0.03)),
        CurrencyLimits = D(("CHF", 0.51), ("EUR", 0.76), ("GBP", 0.6), ("USD", 0.5)),
        CurrencyMinimums = D(("CHF", 0.21), ("EUR", 0.24), ("GBP", 0.22), ("USD", 0.22)),
        LabelLimits = D(("Blend", 0.41), ("Value", 0.52), ("Growth", 0.4), ("Mid cap", 0.58), ("Cyclical", 0.54), ("Blue chip", 0.49), ("Defensive", 0.57),
            ("Large cap", 0.55), ("Sensitive", 0.58), ("Low quality", 0.72), ("High quality", 0.56), ("Low momentum", 0.57), ("High dividend", 0.45),
            ("High momentum", 0.67), ("Low volatility", 0.51), ("High volatility", 0.48)),
        LabelMinimums = D(("Blend", 0.16), ("Value", 0.1), ("Growth", 0.19), ("Mid cap", 0.22), ("Cyclical", 0.21), ("Blue chip", 0.18), ("Defensive", 0.25),
            ("Large cap", 0.2), ("Sensitive", 0.19), ("Low quality", 0.2), ("High quality", 0.22), ("Low momentum", 0.21), ("High dividend", 0.18),
            ("High momentum", 0.25), ("Low volatility", 0.18), ("High volatility", 0.2)),
    };

    private static readonly (List<string> Symbols, AssetGroups Groups) Universe = Load();

    private static (List<string>, AssetGroups) Load()
    {
        var rows = Stocks.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split(',')).ToList();
        var sectors = rows.Where(r => r[1] != "").ToDictionary(r => r[0], r => r[1], StringComparer.OrdinalIgnoreCase);
        var groups = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.OrdinalIgnoreCase)
        {
            [AssetGroups.Country] = rows.ToDictionary(r => r[0], r => r[2], StringComparer.OrdinalIgnoreCase),
            [AssetGroups.Currency] = rows.ToDictionary(r => r[0], r => r[3], StringComparer.OrdinalIgnoreCase),
            [MeanVarianceOptimizer.SectorKind] = sectors,
        };
        var labels = rows.SelectMany(r => r[4].Split(';', StringSplitOptions.RemoveEmptyEntries).Select(x => (Symbol: r[0], Pair: x.Split('='))));
        foreach (var dimension in labels.GroupBy(x => x.Pair[0]))
            groups[dimension.Key] = dimension.ToDictionary(x => x.Symbol, x => x.Pair[1], StringComparer.OrdinalIgnoreCase);
        return (rows.Select(r => r[0]).ToList(), new AssetGroups(sectors, groups, true));
    }

    private static OptimizationInput Input(PortfolioSettings s)
    {
        var n = Universe.Symbols.Count;
        var cov = new double[n, n];
        for (var i = 0; i < n; i++)
            for (var j = 0; j < n; j++)
                cov[i, j] = i == j ? 0.04 + 0.002 * (i % 7) : 0.01;
        var mu = Enumerable.Range(0, n).Select(i => 0.05 + 0.002 * (i % 11)).ToArray();
        return new OptimizationInput(Universe.Symbols, mu, cov, OptimizationObjective.MinimumVariance, s.ToConstraints(Universe.Groups), 0.02);
    }

    /// <summary>The settings with a fix applied, as the form does (a maximum of 100 % or a minimum of 0 % removes the range end).</summary>
    private static PortfolioSettings Apply(PortfolioSettings s, SetupFix fix)
    {
        var (end, kind) = (fix.Target.Split(':')[0], fix.Target.Split(':')[1]);
        var map = (kind, end) switch
        {
            ("Sector", "Min") => s.SectorMinimums, ("Sector", _) => s.SectorLimits,
            ("Country", "Min") => s.CountryMinimums, ("Country", _) => s.CountryLimits,
            ("Currency", "Min") => s.CurrencyMinimums, ("Currency", _) => s.CurrencyLimits,
            (_, "Min") => s.LabelMinimums, _ => s.LabelLimits,
        };
        if ((end == "Min" && fix.Value <= 0) || (end == "Max" && fix.Value >= 1)) map.Remove(fix.Group!);
        else map[fix.Group!] = fix.Value;
        return s;
    }

    [Fact]
    public void TheOwnersSetup_IsBlocked_AndTheSmallestChange_MakesItSolvable()
    {
        var s = Settings;
        var f = Assert.Single(new MeanVarianceOptimizer().Check(Input(s)), x => x.Severity == FindingSeverity.Blocked);
        Assert.Equal("Limits", f.Area);
        Assert.Contains("The smallest change that makes everything fit:", f.Message);
        Assert.NotEmpty(f.Fixes);
        foreach (var fix in f.Fixes) s = Apply(s, fix);

        Assert.DoesNotContain(new MeanVarianceOptimizer().Check(Input(s)), x => x.Severity == FindingSeverity.Blocked);
        var run = new MeanVarianceOptimizer().Optimize(Input(s));
        Assert.Equal(OptimizationStatus.Optimal, run.Status);
        var input = Input(s);
        Assert.Empty(AllocationValidator.Validate(input.Symbols, run.Weights, input.Constraints).Violations);
    }
}
