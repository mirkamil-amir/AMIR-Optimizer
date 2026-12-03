using MathNet.Numerics.LinearAlgebra;
using PortfolioOptimizer.Optimization.Portfolio;
using PortfolioOptimizer.Optimization.Solvers;
using PortfolioOptimizer.Optimization.Statistics;

namespace PortfolioOptimizer.UnitTests.Optimization;

public class OptimizerTests
{
    private static readonly string[] Three = ["A", "B", "C"];

    // Annualized: vols 20%, 25%, 30%; correlations 0.3, 0.2, 0.4.
    private static readonly double[,] Cov3 = BuildCov([0.20, 0.25, 0.30], new double[,] { { 1, 0.3, 0.2 }, { 0.3, 1, 0.4 }, { 0.2, 0.4, 1 } });
    private static readonly double[] Mu3 = [0.08, 0.10, 0.14];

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

    private static OptimizationInput Input(OptimizationObjective objective, PortfolioConstraints? c = null, double rf = 0.02,
        string[]? symbols = null, double[]? mu = null, double[,]? cov = null, double[]? current = null) =>
        new(symbols ?? Three, mu ?? Mu3, cov ?? Cov3, objective, c ?? new PortfolioConstraints(), rf, current);

    [Fact]
    public void MaximumReturn_IsTheExactLinearProgramOptimum_WithBoundsAndSectorCaps()
    {
        // Max weight 40 %, Tech (B, C) capped at 50 %: the LP optimum is C 40 %, B 10 % (Tech full), A 40 %, D 10 %.
        string[] symbols = ["A", "B", "C", "D"];
        var c = new PortfolioConstraints
        {
            MaxWeight = 0.4,
            Sectors = new Dictionary<string, string> { ["A"] = "Health", ["B"] = "Tech", ["C"] = "Tech", ["D"] = "Energy" },
            SectorMaxWeights = new Dictionary<string, double> { ["Tech"] = 0.5 },
            TargetReturn = 0.2,
        };
        var cov = BuildCov([0.2, 0.25, 0.3, 0.22], new double[,] { { 1, 0.2, 0.2, 0.1 }, { 0.2, 1, 0.5, 0.1 }, { 0.2, 0.5, 1, 0.1 }, { 0.1, 0.1, 0.1, 1 } });
        double[] mu = [0.10, 0.12, 0.15, 0.05];
        // The highest achievable expected return: 0.4·0.15 + 0.1·0.12 + 0.4·0.10 + 0.1·0.05 = 0.117.
        var result = _optimizer.Optimize(Input(OptimizationObjective.TargetReturn, c, symbols: symbols, mu: mu, cov: cov));
        Assert.Equal(OptimizationStatus.Infeasible, result.Status);
        Assert.Matches(@"maximum achievable expected return 11\.70\s?%", result.Message);
        var frontier = _optimizer.EfficientFrontier(Input(OptimizationObjective.MinimumVariance, c, symbols: symbols, mu: mu, cov: cov), 8);
        Assert.Equal(0.117, frontier[^1].ExpectedReturn, 9);                   // the frontier ends at the exact maximum
        Assert.All(frontier.Zip(frontier.Skip(1)), p => Assert.True(p.Second.ExpectedReturn >= p.First.ExpectedReturn - 1e-9));
    }

    [Fact]
    public void MinimumVariance_TwoAssets_MatchesClosedForm()
    {
        var cov = BuildCov([0.2, 0.3], new double[,] { { 1, 0.25 }, { 0.25, 1 } });
        var result = _optimizer.Optimize(Input(OptimizationObjective.MinimumVariance, symbols: ["X", "Y"], mu: [0.05, 0.08], cov: cov));

        Assert.True(result.Succeeded, result.Message);
        var s11 = cov[0, 0]; var s22 = cov[1, 1]; var s12 = cov[0, 1];
        var expected = (s22 - s12) / (s11 + s22 - 2 * s12);
        Assert.Equal(expected, result.Weights![0], 6);
        Assert.Equal(1 - expected, result.Weights[1], 6);
    }

    [Fact]
    public void MinimumVariance_InteriorSolution_MatchesAnalyticalGmv()
    {
        // When no bound is active, the long-only GMV equals Σ⁻¹1 / 1ᵀΣ⁻¹1.
        var sigma = Matrix<double>.Build.DenseOfArray(Cov3);
        var ones = Vector<double>.Build.Dense(3, 1);
        var raw = sigma.Solve(ones);
        var expected = raw / raw.Sum();
        Assert.All(expected, v => Assert.True(v > 0));

        var result = _optimizer.Optimize(Input(OptimizationObjective.MinimumVariance));

        Assert.True(result.Succeeded, result.Message);
        for (var i = 0; i < 3; i++) Assert.Equal(expected[i], result.Weights![i], 6);
        Assert.Equal(1.0, result.Weights!.Sum(), 9);
    }

    [Fact]
    public void MaximumSharpe_InteriorSolution_MatchesTangencyPortfolio()
    {
        const double rf = 0.02;
        var sigma = Matrix<double>.Build.DenseOfArray(Cov3);
        var excess = Vector<double>.Build.DenseOfArray(Mu3) - rf;
        var raw = sigma.Solve(excess);
        var expected = raw / raw.Sum();
        Assert.All(expected, v => Assert.True(v > 0));

        var result = _optimizer.Optimize(Input(OptimizationObjective.MaximumSharpe, rf: rf));

        Assert.True(result.Succeeded, result.Message);
        for (var i = 0; i < 3; i++) Assert.Equal(expected[i], result.Weights![i], 5);
    }

    [Fact]
    public void MaximumSharpe_IsAtLeastAsGoodAsEveryFrontierPoint()
    {
        var c = new PortfolioConstraints { MaxWeight = 0.5 };
        var best = _optimizer.Optimize(Input(OptimizationObjective.MaximumSharpe, c));
        var frontier = _optimizer.EfficientFrontier(Input(OptimizationObjective.MinimumVariance, c), 40);

        Assert.True(best.Succeeded, best.Message);
        Assert.NotEmpty(frontier);
        Assert.All(frontier, p => Assert.True(p.SharpeRatio <= best.Statistics!.SharpeRatio + 1e-6));
        Assert.All(best.Weights!, w => Assert.InRange(w, 0, 0.5 + 1e-9));
    }

    [Fact]
    public void MaxWeightConstraint_IsRespected()
    {
        var result = _optimizer.Optimize(Input(OptimizationObjective.MaximumSharpe, new PortfolioConstraints { MaxWeight = 0.4 }));
        Assert.True(result.Succeeded, result.Message);
        Assert.All(result.Weights!, w => Assert.InRange(w, 0, 0.4 + 1e-9));
        Assert.Equal(1.0, result.Weights!.Sum(), 9);
    }

    [Fact]
    public void CashReserve_ReducesInvestedFraction()
    {
        var result = _optimizer.Optimize(Input(OptimizationObjective.MinimumVariance, new PortfolioConstraints { CashReserve = 0.1 }));
        Assert.True(result.Succeeded, result.Message);
        Assert.Equal(0.9, result.Weights!.Sum(), 9);
    }

    [Fact]
    public void TargetReturn_IsMetWithMinimumVariance()
    {
        var result = _optimizer.Optimize(Input(OptimizationObjective.TargetReturn, new PortfolioConstraints { TargetReturn = 0.12 }));
        Assert.True(result.Succeeded, result.Message);
        Assert.True(result.Statistics!.ExpectedReturn >= 0.12 - 1e-7);
    }

    [Fact]
    public void TargetReturn_AboveMaximumAchievable_IsInfeasibleWithExplanation()
    {
        var result = _optimizer.Optimize(Input(OptimizationObjective.TargetReturn, new PortfolioConstraints { TargetReturn = 0.20 }));
        Assert.Equal(OptimizationStatus.Infeasible, result.Status);
        Assert.Null(result.Weights);
        Assert.Contains("exceeds the maximum achievable", result.Message);
    }

    [Fact]
    public void MaxReturnForRisk_RespectsVolatilityLimitAndBinds()
    {
        var result = _optimizer.Optimize(Input(OptimizationObjective.MaximumReturnForRisk, new PortfolioConstraints { MaxVolatility = 0.20 }));
        Assert.True(result.Succeeded, result.Message);
        Assert.InRange(result.Statistics!.Volatility, 0.20 - 1e-4, 0.20 + 1e-6);
    }

    [Fact]
    public void MaxReturnForRisk_BelowMinimumVolatility_IsInfeasible()
    {
        var result = _optimizer.Optimize(Input(OptimizationObjective.MaximumReturnForRisk, new PortfolioConstraints { MaxVolatility = 0.05 }));
        Assert.Equal(OptimizationStatus.Infeasible, result.Status);
        Assert.Contains("lowest achievable volatility", result.Message);
    }

    [Fact]
    public void MaxWeightTooSmall_IsInfeasibleWithExplanation()
    {
        var result = _optimizer.Optimize(Input(OptimizationObjective.MinimumVariance, new PortfolioConstraints { MaxWeight = 0.3 }));
        Assert.Equal(OptimizationStatus.Infeasible, result.Status);
        Assert.Null(result.Weights);
        Assert.Contains("cannot reach the invested fraction", result.Message);
    }

    [Fact]
    public void MinimumWeightsAboveBudget_IsInfeasible()
    {
        var result = _optimizer.Optimize(Input(OptimizationObjective.MinimumVariance, new PortfolioConstraints { MinWeight = 0.4 }));
        Assert.Equal(OptimizationStatus.Infeasible, result.Status);
    }

    [Fact]
    public void SectorLimit_IsRespected()
    {
        var c = new PortfolioConstraints
        {
            Sectors = new Dictionary<string, string> { ["A"] = "Tech", ["B"] = "Tech", ["C"] = "Energy" },
            SectorMaxWeights = new Dictionary<string, double> { ["Tech"] = 0.6 },
        };
        var result = _optimizer.Optimize(Input(OptimizationObjective.MinimumVariance, c));
        Assert.True(result.Succeeded, result.Message);
        Assert.True(result.Weights![0] + result.Weights[1] <= 0.6 + 1e-6);
    }

    [Fact]
    public void ConflictingSectorLimits_AreInfeasible()
    {
        var c = new PortfolioConstraints
        {
            Sectors = new Dictionary<string, string> { ["A"] = "Tech", ["B"] = "Tech", ["C"] = "Energy" },
            SectorMaxWeights = new Dictionary<string, double> { ["Tech"] = 0.3, ["Energy"] = 0.3 },
        };
        var result = _optimizer.Optimize(Input(OptimizationObjective.MinimumVariance, c));
        Assert.Equal(OptimizationStatus.Infeasible, result.Status);
        Assert.Contains("The 2 sectors of the universe (Energy, Tech) can hold at most 60.00", result.Message.Replace("\u00a0", " "));
    }

    [Fact]
    public void MaxHoldings_LimitsPositionCount()
    {
        var result = _optimizer.Optimize(Input(OptimizationObjective.MinimumVariance, new PortfolioConstraints { MaxHoldings = 2 }));
        Assert.True(result.Succeeded, result.Message);
        Assert.Equal(2, result.Weights!.Count(w => w > 1e-6));
        Assert.Contains(result.Diagnostics, d => d.StartsWith("Heuristic"));
    }

    [Fact]
    public void TurnoverLimit_IsRespectedAgainstCurrentWeights()
    {
        var current = new[] { 0.6, 0.2, 0.2 };
        var c = new PortfolioConstraints { MaxTurnover = 0.05 };
        var result = _optimizer.Optimize(Input(OptimizationObjective.MaximumSharpe, c, current: current));
        Assert.True(result.Succeeded, result.Message);
        var turnover = result.Weights!.Zip(current, (a, b) => Math.Abs(a - b)).Sum() / 2;
        Assert.True(turnover <= 0.05 + 1e-6, $"turnover {turnover}");
    }

    [Fact]
    public void SingleAsset_GetsFullWeight()
    {
        var result = _optimizer.Optimize(Input(OptimizationObjective.MaximumSharpe, symbols: ["A"], mu: [0.1], cov: new double[,] { { 0.04 } }));
        Assert.True(result.Succeeded, result.Message);
        Assert.Equal(1.0, result.Weights![0], 9);
    }

    [Fact]
    public void HighlyCorrelatedAssets_ProduceValidWeights()
    {
        var cov = BuildCov([0.2, 0.2001, 0.25], new double[,] { { 1, 0.9999, 0.5 }, { 0.9999, 1, 0.5 }, { 0.5, 0.5, 1 } });
        var result = _optimizer.Optimize(Input(OptimizationObjective.MinimumVariance, cov: cov));
        Assert.True(result.Succeeded, result.Message);
        Assert.Equal(1.0, result.Weights!.Sum(), 6);
        Assert.All(result.Weights!, w => Assert.True(w >= 0));
    }

    [Fact]
    public void ZeroVolatilityAsset_IsExcludedWithDiagnostic()
    {
        var cov = new double[,] { { 0.04, 0, 0 }, { 0, 0, 0 }, { 0, 0, 0.09 } };
        var result = _optimizer.Optimize(Input(OptimizationObjective.MinimumVariance, cov: cov));
        Assert.True(result.Succeeded, result.Message);
        Assert.Equal(0, result.Weights![1]);
        Assert.Contains(result.Diagnostics, d => d.Contains("zero variance"));
    }

    [Fact]
    public void MaxSharpe_WhenNoAssetBeatsRiskFree_IsInfeasible()
    {
        var result = _optimizer.Optimize(Input(OptimizationObjective.MaximumSharpe, rf: 0.5));
        Assert.Equal(OptimizationStatus.Infeasible, result.Status);
        Assert.Contains("risk-free", result.Message);
    }

    [Fact]
    public void MaxSharpe_WhenOnlyTheTurnoverLimitKeepsEveryPortfolioBelowRiskFree_IsInfeasibleWithTheMaximumReturn()
    {
        // B alone beats rf, but the portfolio holds A (2 %) and may move only 1 %: at most 0.99·2 % + 0.01·10 % = 2.08 %.
        // The greedy bound without turnover (10 %) passes, so the Sharpe problem is tried first (AMIR-48); it has no
        // solution, and the maximum-return LP must then give the same explanation as before, with the true maximum.
        var cov = new double[,] { { 0.04, 0.0 }, { 0.0, 0.09 } };
        var c = new PortfolioConstraints { MaxTurnover = 0.01 };
        var result = _optimizer.Optimize(Input(OptimizationObjective.MaximumSharpe, c, rf: 0.04, symbols: ["A", "B"], mu: [0.02, 0.10], cov: cov, current: [1.0, 0.0]));
        Assert.Equal(OptimizationStatus.Infeasible, result.Status);
        Assert.Contains("risk-free", result.Message);
        Assert.Contains("2.08%", result.Message.Replace(" ", "").Replace(" ", ""));
    }

    [Fact]
    public void TurnoverLimit_WithHeldAndUnheldAssets_BindsExactly_AndBeatsABruteForceSearch()
    {
        // Held A 60 %, B 40 %; C is unheld (enters the turnover sum directly, AMIR-48). Minimum variance of independent
        // assets wants mostly C, but only 10 % may move, so the limit binds. The optimum buys 10 % of C; compare it with
        // the best split of those 10 % sold from A and B on a fine grid.
        string[] symbols = ["A", "B", "C"];
        var cov = new double[,] { { 0.09, 0, 0 }, { 0, 0.04, 0 }, { 0, 0, 0.01 } };
        var current = new[] { 0.6, 0.4, 0.0 };
        var result = _optimizer.Optimize(Input(OptimizationObjective.MinimumVariance, new PortfolioConstraints { MaxTurnover = 0.10 },
            symbols: symbols, mu: [0.05, 0.05, 0.05], cov: cov, current: current));
        Assert.True(result.Succeeded, result.Message);
        var w = result.Weights!;
        Assert.Equal(0.10, w.Zip(current, (a, b) => Math.Abs(a - b)).Sum() / 2, 12);

        double Variance(double[] x) => x[0] * x[0] * 0.09 + x[1] * x[1] * 0.04 + x[2] * x[2] * 0.01;
        var best = double.MaxValue;
        for (var k = 0; k <= 10_000; k++)
        {
            var fromA = 0.10 * k / 10_000;
            best = Math.Min(best, Variance([0.6 - fromA, 0.4 - (0.10 - fromA), 0.10]));
        }
        Assert.True(Variance(w) <= best + 1e-12, $"variance {Variance(w)} vs grid {best}");
    }

    [Fact]
    public void HoldingsAndTurnoverLimits_ThatCannotBothHold_AreInfeasibleAtOnce_WithTheMinimumTurnover()
    {
        // Four held positions of 25 %, at most 2 holdings: two must be sold completely – a turnover of at least 50 %.
        string[] symbols = ["A", "B", "C", "D"];
        var cov = new double[,] { { 0.04, 0, 0, 0 }, { 0, 0.05, 0, 0 }, { 0, 0, 0.06, 0 }, { 0, 0, 0, 0.07 } };
        var current = new[] { 0.25, 0.25, 0.25, 0.25 };
        OptimizationResult Run(double limit) => _optimizer.Optimize(Input(OptimizationObjective.MaximumSharpe,
            new PortfolioConstraints { MaxHoldings = 2, MaxTurnover = limit }, symbols: symbols, mu: [0.08, 0.09, 0.10, 0.11], cov: cov, current: current));

        var conflict = Run(0.30);
        Assert.Equal(OptimizationStatus.Infeasible, conflict.Status);
        Assert.Contains("50.00", conflict.Message);
        Assert.Contains("2 of the 4 held positions", conflict.Message);
        Assert.Equal(0, conflict.SolverCalls); // decided by the bound, not by a solver that cannot certify it

        var atTheBound = Run(0.50); // the bound is attainable: selling two positions and buying the other two
        Assert.True(atTheBound.Succeeded, atTheBound.Message);
        Assert.True(atTheBound.Weights!.Count(w => w > 1e-6) <= 2);
        Assert.True(atTheBound.Weights!.Zip(current, (a, b) => Math.Abs(a - b)).Sum() / 2 <= 0.50 + 1e-9);
    }

    [Fact]
    public void TurnoverLimit_BelowWhatInvestingTheRestRequires_IsInfeasibleAtOnce()
    {
        // The universe's stocks are 20 % of the portfolio now and must be 100 % after: buying 80 % is a turnover ≥ 40 %
        // (½Σ|w − w0| ≥ ½|Σw − Σw0|), whatever the weights.
        OptimizationResult Run(double limit) => _optimizer.Optimize(Input(OptimizationObjective.MinimumVariance,
            new PortfolioConstraints { MaxTurnover = limit }, current: [0.2, 0, 0]));

        var conflict = Run(0.30);
        Assert.Equal(OptimizationStatus.Infeasible, conflict.Status);
        Assert.Contains("must be bought", conflict.Message);
        Assert.Contains("40.00", conflict.Message);
        Assert.Equal(0, conflict.SolverCalls);

        var atTheBound = Run(0.40);
        Assert.True(atTheBound.Succeeded, atTheBound.Message);
    }

    [Fact]
    public void SectorCapAndTurnoverLimit_ThatCannotBothHold_AreInfeasibleAtOnce()
    {
        // Tech (B, C) is 80 % now and capped at 50 %: 30 % must be sold and, fully invested, bought elsewhere – a turnover
        // ≥ 30 %. Before AMIR-51 this went to the solver, which could not certify infeasibility within its iteration limit.
        string[] symbols = ["A", "B", "C", "D"];
        var cov = BuildCov([0.2, 0.25, 0.3, 0.22], new double[,] { { 1, 0.2, 0.2, 0.1 }, { 0.2, 1, 0.5, 0.1 }, { 0.2, 0.5, 1, 0.1 }, { 0.1, 0.1, 0.1, 1 } });
        OptimizationResult Run(double limit, OptimizationObjective objective) => _optimizer.Optimize(Input(objective,
            new PortfolioConstraints
            {
                MaxTurnover = limit,
                Sectors = new Dictionary<string, string> { ["A"] = "Health", ["B"] = "Tech", ["C"] = "Tech", ["D"] = "Energy" },
                SectorMaxWeights = new Dictionary<string, double> { ["Tech"] = 0.5 },
            }, symbols: symbols, mu: [0.10, 0.12, 0.15, 0.05], cov: cov, current: [0.1, 0.4, 0.4, 0.1]));

        foreach (var objective in new[] { OptimizationObjective.MinimumVariance, OptimizationObjective.MaximumSharpe })
        {
            var conflict = Run(0.25, objective);
            Assert.Equal(OptimizationStatus.Infeasible, conflict.Status);
            Assert.Contains("Tech", conflict.Message);
            Assert.Contains("30.00", conflict.Message);
            Assert.Equal(0, conflict.SolverCalls);

            var atTheBound = Run(0.30, objective);
            Assert.True(atTheBound.Succeeded, atTheBound.Message);
            Assert.True(PerformanceMetrics.Turnover([0.1, 0.4, 0.4, 0.1], atTheBound.Weights!) <= 0.30 + 1e-6);
        }
    }

    [Fact]
    public void MaxWeightAndTurnoverLimit_ThatCannotBothHold_AreInfeasibleAtOnce()
    {
        // A is 70 % and may hold at most 50 %: 20 % must move to B or C – a turnover ≥ 20 %.
        OptimizationResult Run(double limit) => _optimizer.Optimize(Input(OptimizationObjective.MinimumVariance,
            new PortfolioConstraints { MaxWeight = 0.5, MaxTurnover = limit }, current: [0.7, 0.2, 0.1]));
        var conflict = Run(0.15);
        Assert.Equal(OptimizationStatus.Infeasible, conflict.Status);
        Assert.Contains("maximum weight", conflict.Message);
        Assert.Contains("20.00", conflict.Message);
        Assert.Equal(0, conflict.SolverCalls);
        Assert.True(Run(0.20).Succeeded);
    }

    [Fact]
    public void TurnoverBound_NeverRejectsAFeasibleProblem()
    {
        // Random problems with max weight, a cash reserve and sector caps; the limit is exactly the turnover of a random allowed
        // portfolio, so every problem is feasible and must not be rejected by the pre-check.
        var rng = new Random(51);
        var checkedProblems = 0;
        var sectorNames = new[] { "S1", "S2", "S3" };
        for (var trial = 0; trial < 300; trial++)
        {
            const int n = 6;
            var symbols = Enumerable.Range(0, n).Select(i => $"X{i}").ToArray();
            var sectors = symbols.ToDictionary(s => s, _ => sectorNames[rng.Next(3)]);
            var maxWeight = 0.3 + 0.5 * rng.NextDouble();
            var cash = rng.Next(3) == 0 ? 0.1 : 0.0;
            var caps = new Dictionary<string, double> { ["S1"] = 0.3 + 0.5 * rng.NextDouble(), ["S2"] = 0.4 + 0.5 * rng.NextDouble() };
            var c = new PortfolioConstraints { MaxWeight = maxWeight, CashReserve = cash, Sectors = sectors, SectorMaxWeights = caps };

            // A random allowed portfolio (rejection sampling).
            double[]? w = null;
            for (var attempt = 0; attempt < 1000 && w is null; attempt++)
            {
                var raw = Enumerable.Range(0, n).Select(_ => rng.NextDouble()).ToArray();
                var cand = raw.Select(v => v / raw.Sum() * c.InvestedFraction).ToArray();
                if (cand.All(v => v <= maxWeight) && caps.All(kv => symbols.Where((s, i) => sectors[s] == kv.Key).Sum(s => cand[Array.IndexOf(symbols, s)]) <= kv.Value))
                    w = cand;
            }
            if (w is null) continue;
            // Current weights: anything, including above the max weight, over a sector cap or not fully invested.
            var w0 = Enumerable.Range(0, n).Select(_ => rng.Next(4) == 0 ? 0 : rng.NextDouble()).ToArray();
            var scale = (0.5 + 0.5 * rng.NextDouble()) / Math.Max(1e-9, w0.Sum());
            w0 = w0.Select(v => v * scale).ToArray();
            if (!w0.Any(v => v > 0)) continue;
            var limit = PerformanceMetrics.Turnover(w0, w) + 1e-9;
            checkedProblems++;

            var result = _optimizer.Optimize(Input(OptimizationObjective.MinimumVariance, c with { MaxTurnover = limit },
                symbols: symbols, mu: Enumerable.Repeat(0.08, n).ToArray(), cov: BuildCov(Enumerable.Repeat(0.2, n).ToArray(), Identity(n)), current: w0));
            Assert.True(result.Status != OptimizationStatus.Infeasible || result.SolverCalls > 0,
                $"trial {trial}: a feasible problem was rejected by the pre-check: {result.Message}");
        }
        Assert.True(checkedProblems >= 200, $"only {checkedProblems} problems checked");
    }

    private static double[,] Identity(int n)
    {
        var m = new double[n, n];
        for (var i = 0; i < n; i++) m[i, i] = 1;
        return m;
    }

    [Theory]
    // Max weight 50 %: the greedy maximum return is C 50 %, B 50 %, A 0 – a turnover of 20 % from (20, 30, 50) %.
    [InlineData(0.30, new[] { 0.0, 0.5, 0.5 }, 1)]  // limit not binding: the greedy portfolio, no LP solve (only the GMV)
    [InlineData(0.10, new[] { 0.1, 0.4, 0.5 }, 2)]  // binding: the LP moves 10 % from A (lowest return) to B
    public void MaximumReturn_WithATurnoverLimit_IsTheGreedyPortfolio_WhenItMeetsTheLimit(double limit, double[] expected, int solverCalls)
    {
        // A volatility limit that does not bind returns the maximum-return portfolio itself.
        var c = new PortfolioConstraints { MaxWeight = 0.5, MaxTurnover = limit, MaxVolatility = 1.0 };
        var result = _optimizer.Optimize(Input(OptimizationObjective.MaximumReturnForRisk, c, current: [0.2, 0.3, 0.5]));
        Assert.True(result.Succeeded, result.Message);
        for (var i = 0; i < 3; i++) Assert.Equal(expected[i], result.Weights![i], 6);
        Assert.Equal(solverCalls, result.SolverCalls);
    }

    [Fact]
    public void ShortSelling_IsRejected()
    {
        var result = _optimizer.Optimize(Input(OptimizationObjective.MinimumVariance, new PortfolioConstraints { MinWeight = -0.1 }));
        Assert.Equal(OptimizationStatus.InvalidInput, result.Status);
    }

    [Fact]
    public void EfficientFrontier_IsMonotone()
    {
        var frontier = _optimizer.EfficientFrontier(Input(OptimizationObjective.MinimumVariance), 20);
        Assert.Equal(20, frontier.Count);
        for (var i = 1; i < frontier.Count; i++)
        {
            Assert.True(frontier[i].ExpectedReturn >= frontier[i - 1].ExpectedReturn - 1e-9);
            Assert.True(frontier[i].Volatility >= frontier[i - 1].Volatility - 1e-7);
        }
    }

    [Fact]
    public void RiskContributions_SumToOne()
    {
        var result = _optimizer.Optimize(Input(OptimizationObjective.EqualWeight));
        Assert.True(result.Succeeded);
        Assert.Equal(1.0, result.RiskContributions!.Sum(), 9);
    }

    [Fact]
    public void QpSolver_DetectsInfeasibleConstraints()
    {
        // x1 + x2 = 1, x1 ≤ 0.2, x2 ≤ 0.2
        var p = Matrix<double>.Build.DenseIdentity(2);
        var q = Vector<double>.Build.Dense(2);
        var a = Matrix<double>.Build.DenseOfArray(new double[,] { { 1, 1 }, { 1, 0 }, { 0, 1 } });
        var l = Vector<double>.Build.DenseOfArray([1, double.NegativeInfinity, double.NegativeInfinity]);
        var u = Vector<double>.Build.DenseOfArray([1, 0.2, 0.2]);
        var sol = new AdmmQpSolver().Solve(new QuadraticProgram(p, q, a, l, u));
        Assert.Equal(QpStatus.PrimalInfeasible, sol.Status);
    }

    [Fact]
    public void QpSolver_SolvesSimpleBoxProblem()
    {
        // min (x-2)² + (y+1)² s.t. 0 ≤ x,y ≤ 1  → (1, 0)
        var p = Matrix<double>.Build.DenseIdentity(2) * 2;
        var q = Vector<double>.Build.DenseOfArray([-4, 2]);
        var a = Matrix<double>.Build.DenseIdentity(2);
        var l = Vector<double>.Build.Dense(2, 0);
        var u = Vector<double>.Build.Dense(2, 1);
        var sol = new AdmmQpSolver().Solve(new QuadraticProgram(p, q, a, l, u));
        Assert.Equal(QpStatus.Solved, sol.Status);
        Assert.Equal(1, sol.X[0], 8);
        Assert.Equal(0, sol.X[1], 8);
    }

    [Fact]
    public void QpSolver_PolishWithBoundsAndBudget_GivesTheClosedFormAndMultipliers()
    {
        // min Σ (x_i − c_i)² s.t. Σx = 1, 0 ≤ x ≤ 0.6, c = (0.9, 0.6, −0.4, −0.6): x_3, x_4 sit at 0 and x_1 at its cap
        // (pinned by their bound rows, eliminated in the polish), x_2 = 0.4 is free. Stationarity 2(x − c) + ν + λ·1 = 0
        // (P·x + q + Aᵀy = 0): budget λ = −2(0.4 − 0.6) = 0.4, cap ν_1 = 2(0.9 − 0.6) − 0.4 = 0.2 (upper-active: ≥ 0),
        // bounds ν_3 = −2(0 + 0.4) − 0.4 = −1.2 and ν_4 = −2(0 + 0.6) − 0.4 = −1.6 (lower-active: ≤ 0).
        var c = new[] { 0.9, 0.6, -0.4, -0.6 };
        var p = Matrix<double>.Build.DenseIdentity(4) * 2;
        var q = Vector<double>.Build.DenseOfArray(c.Select(v => -2 * v).ToArray());
        var a = Matrix<double>.Build.DenseIdentity(4).Stack(Matrix<double>.Build.Dense(1, 4, 1));
        var l = Vector<double>.Build.DenseOfArray([0, 0, 0, 0, 1]);
        var u = Vector<double>.Build.DenseOfArray([0.6, 0.6, 0.6, 0.6, 1]);
        var sol = new AdmmQpSolver().Solve(new QuadraticProgram(p, q, a, l, u));
        Assert.Equal(QpStatus.Solved, sol.Status);
        Assert.True(sol.Polished);
        Assert.Equal([0.6, 0.4, 0, 0], sol.X.Select(v => Math.Round(v, 9)).ToArray());
        Assert.Equal(0.2, sol.Y[0], 8);
        Assert.Equal(0, sol.Y[1], 8);
        Assert.Equal(-1.2, sol.Y[2], 8);
        Assert.Equal(-1.6, sol.Y[3], 8);
        Assert.Equal(0.4, sol.Y[4], 8);
    }

    [Fact]
    public void QpSolver_VariablePinnedTwice_AndEveryVariablePinned_StillSolve()
    {
        // x_1 has two identical bound rows (both active at 0): the polish uses the full system for such sets.
        var p = Matrix<double>.Build.DenseIdentity(2) * 2;
        var q = Vector<double>.Build.DenseOfArray([2, -1]); // unconstrained optimum (−1, 0.5)
        var a = Matrix<double>.Build.DenseOfArray(new double[,] { { 1, 0 }, { 1, 0 }, { 0, 1 } });
        var twice = new AdmmQpSolver().Solve(new QuadraticProgram(p, q, a,
            Vector<double>.Build.DenseOfArray([0, 0, 0]), Vector<double>.Build.DenseOfArray([1, 1, 1])));
        Assert.Equal(QpStatus.Solved, twice.Status);
        Assert.Equal(0, twice.X[0], 8);
        Assert.Equal(0.5, twice.X[1], 8);

        // Every variable fixed by an equality bound: nothing is left free.
        var all = new AdmmQpSolver().Solve(new QuadraticProgram(p, q, Matrix<double>.Build.DenseIdentity(2),
            Vector<double>.Build.DenseOfArray([0.25, 0.75]), Vector<double>.Build.DenseOfArray([0.25, 0.75])));
        Assert.Equal(QpStatus.Solved, all.Status);
        Assert.Equal(0.25, all.X[0], 8);
        Assert.Equal(0.75, all.X[1], 8);
    }
}
