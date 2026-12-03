using PortfolioOptimizer.Optimization.Portfolio;

namespace PortfolioOptimizer.UnitTests.Optimization;

/// <summary>The setup check before a run (AMIR-67): all problems at once, each with the fix that resolves it.</summary>
public class SetupCheckTests
{
    private static readonly string[] Four = ["A", "B", "C", "D"];
    private static readonly double[] Mu = [0.10, 0.12, 0.15, 0.05];
    private static readonly double[,] Cov =
    {
        { 0.04, 0.01, 0.012, 0.0044 }, { 0.01, 0.0625, 0.0375, 0.0055 }, { 0.012, 0.0375, 0.09, 0.0066 }, { 0.0044, 0.0055, 0.0066, 0.0484 },
    };
    // A, B are US; C, D German. A trades in USD, B and C in EUR (B is a US listing in euros), D in CHF.
    private static readonly Dictionary<string, IReadOnlyDictionary<string, string>> Groups = new()
    {
        ["Country"] = new Dictionary<string, string> { ["A"] = "US", ["B"] = "US", ["C"] = "DE", ["D"] = "DE" },
        ["Currency"] = new Dictionary<string, string> { ["A"] = "USD", ["B"] = "EUR", ["C"] = "EUR", ["D"] = "CHF" },
    };

    private static IReadOnlyList<SetupFinding> Check(PortfolioConstraints c, OptimizationObjective objective = OptimizationObjective.MinimumVariance, double rf = 0.02) =>
        new MeanVarianceOptimizer().Check(new OptimizationInput(Four, Mu, Cov, objective, c with { Groups = Groups }, rf));

    private static PortfolioConstraints Base => new() { MaxWeight = 0.6, CashReserve = 0.01 };

    [Fact]
    public void AGoodSetup_HasNoFindings()
    {
        Assert.Empty(Check(Base with { GroupLimits = [new GroupLimit("Country", "US", 0.6, 0.2)] }));
    }

    [Fact]
    public void ReportsEveryStructuralProblemAtOnce_WithFixes()
    {
        // Two problems: max weight 20 % × 4 stocks = 80 % < 99 %, and the three currencies at ≤ 10 % each hold 30 %.
        var findings = Check(Base with
        {
            MaxWeight = 0.2,
            GroupLimits = [new GroupLimit("Currency", "USD", 0.1), new GroupLimit("Currency", "EUR", 0.1), new GroupLimit("Currency", "CHF", 0.1)],
        });
        Assert.Equal(2, findings.Count);
        Assert.All(findings, f => Assert.Equal(FindingSeverity.Blocked, f.Severity));
        var weights = findings.Single(f => f.Area == "Weights");
        Assert.Equal(new SetupFix("MaxWeight", null, 0.248, "Max weight 24.8 %"), weights.Fixes.Single() with { Label = weights.Fixes.Single().Label.Replace(" ", " ") });
        Assert.Contains("The 3 currencies of the universe", findings.Single(f => f.Area == "Ranges").Message);
    }

    [Fact]
    public void ANestedRange_IsBlocked_WithBothFixes()
    {
        // The owner's run (2026-12-03): US ≥ 38 % while all US stocks trade in USD ≤ 29 % – here currency CHF holds only D.
        var findings = Check(Base with { GroupLimits = [new GroupLimit("Currency", "CHF", 1, 0.38), new GroupLimit("Country", "DE", 0.29)] });
        var f = Assert.Single(findings);
        Assert.Equal("Ranges", f.Area);
        Assert.Equal(["Min:Currency CHF 0.29", "Max:Country DE 0.38"], f.Fixes.Select(x => $"{x.Target} {x.Group} {x.Value}"));
    }

    [Fact]
    public void MinimumsOfSeveralGroupsInsideOne_AreAddedUp()
    {
        // Sectors Tech (A) and Health (B) both lie inside country US (A, B): their minimums 20 % + 15 % exceed US ≤ 30 %.
        var c = Base with
        {
            Sectors = new Dictionary<string, string> { ["A"] = "Tech", ["B"] = "Health", ["C"] = "Energy", ["D"] = "Energy" },
            GroupLimits = [new GroupLimit("Sector", "Tech", 1, 0.2), new GroupLimit("Sector", "Health", 1, 0.15), new GroupLimit("Country", "US", 0.3)],
        };
        var f = Assert.Single(Check(c));
        Assert.Contains("The minimums of sector Tech, sector Health add up to 35 %", f.Message.Replace(" ", " "));
        Assert.Equal("Max:Country", f.Fixes.Single().Target);
    }

    [Fact]
    public void AClashTheRulesCannotSee_IsFoundBySolving_WithTheSmallestChange()
    {
        // US ≥ 70 % needs B ≥ 10 % (A ≤ 60 %), but EUR (B, C) ≤ 5 % – neither group lies inside the other.
        var f = Assert.Single(Check(Base with { GroupLimits = [new GroupLimit("Country", "US", 1, 0.7), new GroupLimit("Currency", "EUR", 0.05)] }));
        Assert.Equal("Limits", f.Area);
        Assert.StartsWith("These limits cannot all hold together. The smallest change that makes everything fit:", f.Message);
        Assert.NotEmpty(f.Fixes);
    }

    [Fact]
    public void ATargetAboveTheReachableReturn_IsBlocked_WithTheHighestReachableTarget()
    {
        // Max weight 60 %: C 60 %, B 39 % → 0.09 + 0.0468 = 13.68 %.
        var f = Assert.Single(Check(Base with { TargetReturn = 0.2 }, OptimizationObjective.TargetReturn));
        Assert.Equal("Objective", f.Area);
        Assert.Equal(0.136, f.Fixes.Single().Value, 9);
    }

    [Fact]
    public void AVolatilityLimitBelowTheMinimum_IsBlocked_WithTheLowestLimit()
    {
        var f = Assert.Single(Check(Base with { MaxVolatility = 0.05 }, OptimizationObjective.MaximumReturnForRisk));
        Assert.Equal("MaxVolatility", f.Fixes.Single().Target);
        Assert.True(f.Fixes.Single().Value > 0.05);
        // The suggested limit is feasible: the check passes with it.
        Assert.Empty(Check(Base with { MaxVolatility = f.Fixes.Single().Value }, OptimizationObjective.MaximumReturnForRisk));
    }

    [Fact]
    public void MaximumSharpe_WithEveryReturnBelowTheRiskFreeRate_IsBlocked()
    {
        var f = Assert.Single(Check(Base, OptimizationObjective.MaximumSharpe, rf: 0.2));
        Assert.Equal("RiskFreeRate", f.Fixes.Single().Target);
    }

    [Fact]
    public void HoldingsHeuristics_AreAWarning()
    {
        var f = Assert.Single(Check(Base with { MaxHoldings = 3 }));
        Assert.Equal(FindingSeverity.Warning, f.Severity);
    }

    [Fact]
    public void TheRunRefusesWhatTheCheckBlocks_WithTheSameMessage()
    {
        var c = Base with { GroupLimits = [new GroupLimit("Currency", "CHF", 1, 0.38), new GroupLimit("Country", "DE", 0.29)] };
        var run = new MeanVarianceOptimizer().Optimize(new OptimizationInput(Four, Mu, Cov, OptimizationObjective.MinimumVariance, c with { Groups = Groups }, 0.02));
        Assert.Equal(OptimizationStatus.Infeasible, run.Status);
        Assert.Equal(Check(c).Single().Message, run.Message);
    }

    [Fact]
    public void AClashBetweenKinds_GetsTheSmallestChange_ThatMakesItSolvable()
    {
        // US ≥ 70 % needs B ≥ 10 % (A ≤ 60 %), but EUR (B, C) ≤ 5 %: 5 points too many in total, wherever they come from.
        var limits = new List<GroupLimit> { new("Country", "US", 1, 0.7), new("Currency", "EUR", 0.05) };
        var f = Assert.Single(Check(Base with { GroupLimits = [.. limits] }));
        Assert.Contains("The smallest change that makes everything fit:", f.Message);
        Assert.NotEmpty(f.Fixes);
        var moved = 0.0;
        foreach (var fix in f.Fixes)
        {
            var i = limits.FindIndex(l => $"{(fix.Target.StartsWith("Min") ? "Min" : "Max")}:{l.Kind}" == fix.Target && l.Group == fix.Group);
            moved += fix.Target.StartsWith("Min") ? limits[i].MinWeight - fix.Value : fix.Value - limits[i].MaxWeight;
            limits[i] = fix.Target.StartsWith("Min") ? limits[i] with { MinWeight = fix.Value } : limits[i] with { MaxWeight = fix.Value };
        }
        Assert.InRange(moved, 0.05 - 1e-9, 0.07); // the 5-point gap, rounded outward to whole percent
        Assert.DoesNotContain(Check(Base with { GroupLimits = [.. limits] }), x => x.Severity == FindingSeverity.Blocked);
        var run = new MeanVarianceOptimizer().Optimize(new OptimizationInput(Four, Mu, Cov, OptimizationObjective.MinimumVariance,
            Base with { GroupLimits = [.. limits], Groups = Groups }, 0.02));
        Assert.Equal(OptimizationStatus.Optimal, run.Status);
    }

    /// <summary>The real solver, except that it stops at the iteration limit when <see cref="Fails"/> says so (AMIR-67).</summary>
    private sealed class StubbornSolver(Func<PortfolioOptimizer.Optimization.Solvers.QuadraticProgram, PortfolioOptimizer.Optimization.Solvers.QpSettings, bool> fails)
        : PortfolioOptimizer.Optimization.Solvers.IQuadraticProgramSolver
    {
        private readonly PortfolioOptimizer.Optimization.Solvers.AdmmQpSolver _real = new();
        public List<PortfolioOptimizer.Optimization.Solvers.QpSettings> Calls { get; } = [];

        public PortfolioOptimizer.Optimization.Solvers.QpSolution Solve(PortfolioOptimizer.Optimization.Solvers.QuadraticProgram p, PortfolioOptimizer.Optimization.Solvers.QpSettings? settings = null)
        {
            var s = settings ?? PortfolioOptimizer.Optimization.Solvers.QpSettings.Default;
            Calls.Add(s);
            return fails(p, s)
                ? new(PortfolioOptimizer.Optimization.Solvers.QpStatus.MaxIterationsReached, new double[p.Q.Count], new double[p.Lower.Count], 0, s.MaxIterations + 1, 9e-5, 8e-5, false,
                    "Iteration limit reached (primal residual 9.00E-005, dual residual 8.00E-005).")
                : _real.Solve(p, settings);
        }
    }

    private static bool HasObjective(PortfolioOptimizer.Optimization.Solvers.QuadraticProgram p) => p.Q.Any(v => v != 0);

    // US ≥ 70 %: the greedy maximum-return portfolio (C, then B) misses it, so the maximum return needs the solver.
    private static OptimizationInput MaxSharpeInput() =>
        new(Four, Mu, Cov, OptimizationObjective.MaximumSharpe, Base with { GroupLimits = [new GroupLimit("Country", "US", 1, 0.7)], Groups = Groups }, 0.02);

    [Fact]
    public void TheMaximumReturnSolve_StartsWithAFixedRho_AndRetriesAdaptively_WhenItDoesNotSettle()
    {
        // The owner's 46-stock Max Sharpe setup: adaptive rho oscillated for 100,000 iterations, a fixed rho settled at once.
        var solver = new StubbornSolver((p, s) => HasObjective(p) && s.AdaptiveRhoInterval == 0 && p.Q.Count == 4 && p.P[0, 0] < 1e-4);
        var r = new MeanVarianceOptimizer(solver).Optimize(MaxSharpeInput());
        Assert.Equal(OptimizationStatus.Optimal, r.Status);
        var maxReturn = solver.Calls.FindIndex(s => s.AdaptiveRhoInterval == 0);
        Assert.True(maxReturn >= 0); // fixed rho first …
        Assert.True(solver.Calls[maxReturn + 1].AdaptiveRhoInterval > 0); // … then the adaptive retry, which settles
    }

    [Fact]
    public void ASolveThatNeverSettles_FailsTheRun_AndTheCheckSaysSoBeforehand()
    {
        var solver = new StubbornSolver((p, _) => HasObjective(p));
        var run = new MeanVarianceOptimizer(solver).Optimize(MaxSharpeInput());
        Assert.NotEqual(OptimizationStatus.Optimal, run.Status);
        var f = Assert.Single(new MeanVarianceOptimizer(new StubbornSolver((p, _) => HasObjective(p))).Check(MaxSharpeInput()));
        Assert.Equal(FindingSeverity.Blocked, f.Severity);
        Assert.Equal("Solver", f.Area);
        Assert.StartsWith("The solver could not settle on the highest expected return these limits allow within its iteration limit", f.Message);
    }
}
