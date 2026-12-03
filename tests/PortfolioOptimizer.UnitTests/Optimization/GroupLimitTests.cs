using PortfolioOptimizer.Optimization.Portfolio;

namespace PortfolioOptimizer.UnitTests.Optimization;

/// <summary>
/// Country, currency and label limits (AMIR-66): groups that overlap the sectors and each other, enforced by the optimizer
/// and checked independently by <see cref="AllocationValidator"/>.
/// </summary>
public class GroupLimitTests
{
    private static readonly string[] Four = ["A", "B", "C", "D"];
    private static readonly double[] Mu = [0.10, 0.12, 0.15, 0.05];
    private static readonly double[,] Cov = BuildCov([0.2, 0.25, 0.3, 0.22],
        new double[,] { { 1, 0.2, 0.2, 0.1 }, { 0.2, 1, 0.5, 0.1 }, { 0.2, 0.5, 1, 0.1 }, { 0.1, 0.1, 0.1, 1 } });

    private readonly MeanVarianceOptimizer _optimizer = new();

    private static double[,] BuildCov(double[] vol, double[,] corr)
    {
        var n = vol.Length;
        var c = new double[n, n];
        for (var i = 0; i < n; i++)
            for (var j = 0; j < n; j++)
                c[i, j] = corr[i, j] * vol[i] * vol[j];
        return c;
    }

    /// <summary>Tech = B, C (sector cap 50 %); A, B are US and C, D German; max weight 40 %.</summary>
    private static PortfolioConstraints Constraints(double usCap, double? techCap = 0.5) => new()
    {
        MaxWeight = 0.4,
        Sectors = new Dictionary<string, string> { ["A"] = "Health", ["B"] = "Tech", ["C"] = "Tech", ["D"] = "Energy" },
        SectorMaxWeights = techCap is { } t ? new Dictionary<string, double> { ["Tech"] = t } : new Dictionary<string, double>(),
        Groups = new Dictionary<string, IReadOnlyDictionary<string, string>>
        {
            ["Country"] = new Dictionary<string, string> { ["A"] = "US", ["B"] = "US", ["C"] = "DE", ["D"] = "DE" },
        },
        GroupLimits = [new GroupLimit("Country", "US", usCap)],
        TargetReturn = 0.5,
    };

    private OptimizationResult Run(OptimizationObjective objective, PortfolioConstraints c) =>
        _optimizer.Optimize(new OptimizationInput(Four, Mu, Cov, objective, c, 0.02));

    [Fact]
    public void MaximumReturn_WithOverlappingSectorAndCountryLimits_IsTheLinearProgramOptimum()
    {
        // Without the country limit greedy gives C 40 %, B 10 %, A 40 %, D 10 % (US 50 %). With US ≤ 30 %: C 40 % (highest
        // return), B ≤ 10 % (Tech 50 %), A = 30 % − B, D the rest; B 10 %, A 20 %, D 30 % → 0.04·… = 0.107 (by hand: every
        // other split moves weight from B or A to D, which earns less).
        var frontier = _optimizer.EfficientFrontier(new OptimizationInput(Four, Mu, Cov, OptimizationObjective.MinimumVariance, Constraints(0.3), 0.02), 6);
        var top = frontier[^1];
        Assert.Equal(0.107, top.ExpectedReturn, 5);
        Assert.Equal(new[] { 0.2, 0.1, 0.4, 0.3 }, top.Weights.Select(w => Math.Round(w, 4)));
        var result = Run(OptimizationObjective.TargetReturn, Constraints(0.3));
        Assert.Equal(OptimizationStatus.Infeasible, result.Status);
        Assert.Matches(@"maximum achievable expected return 10\.70\s?%", result.Message);
    }

    [Fact]
    public void MaximumReturn_KeepsTheExactGreedyOptimum_WhenTheGroupLimitDoesNotBind()
    {
        // US 50 % in the greedy portfolio, limit 60 %: the relaxation's optimum is feasible, so it is the optimum (0.117).
        var frontier = _optimizer.EfficientFrontier(new OptimizationInput(Four, Mu, Cov, OptimizationObjective.MinimumVariance, Constraints(0.6), 0.02), 6);
        Assert.Equal(0.117, frontier[^1].ExpectedReturn, 9);
    }

    [Theory]
    [InlineData(OptimizationObjective.MinimumVariance)]
    [InlineData(OptimizationObjective.MaximumSharpe)]
    public void Allocations_RespectEveryLimit_AndPassTheIndependentValidator(OptimizationObjective objective)
    {
        var c = Constraints(0.25) with
        {
            Groups = new Dictionary<string, IReadOnlyDictionary<string, string>>
            {
                ["Country"] = new Dictionary<string, string> { ["A"] = "US", ["B"] = "US", ["C"] = "DE", ["D"] = "DE" },
                ["Style"] = new Dictionary<string, string> { ["A"] = "Value", ["D"] = "Value", ["C"] = "Growth" },
            },
            GroupLimits = [new GroupLimit("Country", "US", 0.25), new GroupLimit("Style", "Value", 0.6)],
        };
        var result = Run(objective, c);
        Assert.True(result.Succeeded, result.Message);
        var w = result.Weights!;
        Assert.True(w[0] + w[1] <= 0.25 + 1e-6);       // US
        Assert.True(w[0] + w[3] <= 0.6 + 1e-6);        // Value (A + D ≥ 50 %, since Tech B + C ≤ 50 %)
        Assert.True(w[1] + w[2] <= 0.5 + 1e-6);        // Tech
        Assert.True(AllocationValidator.Validate(Four, w, c).IsValid);
    }

    [Fact]
    public void ACountryLimitThatCannotAbsorbTheBudget_IsExplained()
    {
        // US ≤ 10 %: DE holds at most 2 × 40 % = 80 %, so at most 90 % can be invested.
        var result = Run(OptimizationObjective.MinimumVariance, Constraints(0.1, techCap: null));
        Assert.Equal(OptimizationStatus.Infeasible, result.Status);
        Assert.Contains("Under the maximums of the markets US (other stocks at their maximum weight) at most 90.00", result.Message.Replace("\u00a0", " "));
        Assert.Contains("raise these maximums by 10 percentage points", result.Message);
    }

    [Fact]
    public void LimitsThatConflictOnlyInCombination_AreReportedInfeasible()
    {
        // US ≤ 30 % and Tech ≤ 25 %: DE must hold ≥ 70 % – C (Tech) ≤ 25 % and D ≤ 40 % hold at most 65 %.
        var result = Run(OptimizationObjective.MinimumVariance, Constraints(0.3, techCap: 0.25));
        Assert.Equal(OptimizationStatus.Infeasible, result.Status);
        Assert.Contains("country", result.Message);
        // Without either kind the other fits, so both are named.
        Assert.Contains("The sector and country limits clash", result.Message);
    }

    [Fact]
    public void ALimitOutsideZeroToOne_IsInvalidInput()
    {
        var result = Run(OptimizationObjective.MinimumVariance, Constraints(1.5));
        Assert.Equal(OptimizationStatus.InvalidInput, result.Status);
        Assert.Contains("country US", result.Message);
    }

    [Fact]
    public void Validator_RejectsAnAllocationAboveAGroupLimit()
    {
        var c = Constraints(0.3, techCap: null);
        var v = AllocationValidator.Validate(Four, [0.4, 0.1, 0.4, 0.1], c);
        Assert.False(v.IsValid);
        Assert.Contains(v.Violations, x => x.StartsWith("Country US: 50"));
        Assert.Contains("group limits", v.Checks);
    }
}

/// <summary>Group minimums, the room of one kind (AMIR-66 follow-up) and naming the kinds behind a conflict.</summary>
public class GroupRangeTests
{
    private static readonly string[] Four = ["A", "B", "C", "D"];
    private static readonly double[] Mu = [0.10, 0.12, 0.15, 0.05];
    private static readonly double[,] Cov =
    {
        { 0.04, 0.01, 0.012, 0.0044 }, { 0.01, 0.0625, 0.0375, 0.0055 }, { 0.012, 0.0375, 0.09, 0.0066 }, { 0.0044, 0.0055, 0.0066, 0.0484 },
    };
    private static readonly Dictionary<string, IReadOnlyDictionary<string, string>> Currencies = new()
    {
        ["Currency"] = new Dictionary<string, string> { ["A"] = "USD", ["B"] = "EUR", ["C"] = "GBP", ["D"] = "CHF" },
        ["Country"] = new Dictionary<string, string> { ["A"] = "US", ["B"] = "DE", ["C"] = "GB", ["D"] = "CH" },
    };

    private static OptimizationResult Run(PortfolioConstraints c, OptimizationObjective objective = OptimizationObjective.MinimumVariance) =>
        new MeanVarianceOptimizer().Optimize(new OptimizationInput(Four, Mu, Cov, objective, c with { Groups = Currencies }, 0.02));

    private static PortfolioConstraints Limits(params GroupLimit[] limits) => new() { MaxWeight = 0.6, CashReserve = 0.01, GroupLimits = limits };

    [Fact]
    public void EveryCurrencyAt20Percent_CannotHoldTheBudget_AndTheMessageNamesThemAndTheGap()
    {
        // The owner's run (2026-12-03): four currencies, each ≤ 20 % → 80 % of the 99 % invested.
        var r = Run(Limits(new GroupLimit("Currency", "USD", 0.2), new GroupLimit("Currency", "EUR", 0.2), new GroupLimit("Currency", "GBP", 0.2), new GroupLimit("Currency", "CHF", 0.2)));
        Assert.Equal(OptimizationStatus.Infeasible, r.Status);
        var message = r.Message.Replace(" ", " ");
        Assert.Contains("The 4 currencies of the universe (CHF, EUR, GBP, USD) can hold at most 80.00 %", message);
        Assert.Contains("raise these maximums by 19 percentage points in total", message);
    }

    [Fact]
    public void AMinimum_IsMet_AndAMaximumStillBinds()
    {
        // D has the lowest return and would get less on its own; GBP (C) is capped. Minimum variance with USD 30–35 %.
        var r = Run(Limits(new GroupLimit("Currency", "CHF", 1, 0.3), new GroupLimit("Currency", "GBP", 0.1)));
        Assert.True(r.Succeeded, r.Message);
        Assert.True(r.Weights![3] >= 0.3 - 1e-6);
        Assert.True(r.Weights[2] <= 0.1 + 1e-6);
        Assert.True(AllocationValidator.Validate(Four, r.Weights, Limits(new GroupLimit("Currency", "CHF", 1, 0.3), new GroupLimit("Currency", "GBP", 0.1)) with { Groups = Currencies }).IsValid);
    }

    [Fact]
    public void MaximumReturn_WithAMinimum_IsTheLinearProgramOptimum()
    {
        // Greedy: C 60 %, B 39 %. With CHF (D) ≥ 30 %: C 60 %, D 30 %, B 9 % → 0.09 + 0.0108 + 0.015 = 0.1158 (by hand).
        var c = Limits(new GroupLimit("Currency", "CHF", 1, 0.3)) with { Groups = Currencies };
        var frontier = new MeanVarianceOptimizer().EfficientFrontier(new OptimizationInput(Four, Mu, Cov, OptimizationObjective.MinimumVariance, c, 0.02), 5);
        Assert.Equal(0.1158, frontier[^1].ExpectedReturn, 5);
    }

    [Fact]
    public void MinimumsAboveTheBudget_AreExplainedWithTheExcess()
    {
        var r = Run(Limits(new GroupLimit("Currency", "USD", 1, 0.5), new GroupLimit("Currency", "EUR", 1, 0.6)));
        Assert.Equal(OptimizationStatus.Infeasible, r.Status);
        Assert.Contains("lower them by 11 percentage points", r.Message);
    }

    [Fact]
    public void AMinimumAboveWhatTheGroupCanHold_OrAboveItsMaximum_IsExplained()
    {
        Assert.Contains("can hold at most 60.00", Run(Limits(new GroupLimit("Currency", "USD", 1, 0.7))).Message.Replace(" ", " "));
        var crossed = Run(Limits(new GroupLimit("Currency", "USD", 0.2, 0.3)));
        Assert.Equal(OptimizationStatus.InvalidInput, crossed.Status);
        Assert.Contains("is above its maximum", crossed.Message);
    }

    [Fact]
    public void ANestedClash_IsNamedWithItsGroups_BeforeSolving()
    {
        // Currency USD ≥ 50 % and country US ≤ 30 %: USD's only stock A is US, so the minimum cannot fit inside the maximum.
        var r = Run(Limits(new GroupLimit("Currency", "USD", 1, 0.5), new GroupLimit("Country", "US", 0.3)));
        Assert.Equal(OptimizationStatus.Infeasible, r.Status);
        Assert.Equal("Currency USD needs at least 50 %, but all its stocks are also in country US, which is limited to at most 30 %.", r.Message.Replace("\u00a0", " "));
        Assert.Equal(0, r.SolverCalls);
    }

    [Fact]
    public void Validator_RejectsAWeightBelowAGroupMinimum()
    {
        var c = Limits(new GroupLimit("Currency", "CHF", 1, 0.3)) with { Groups = Currencies };
        var v = AllocationValidator.Validate(Four, [0.3, 0.3, 0.29, 0.1], c);
        Assert.Contains(v.Violations, x => x.StartsWith("Currency CHF: 10") && x.Contains("below the minimum"));
    }
}
