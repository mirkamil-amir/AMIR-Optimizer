using MathNet.Numerics.LinearAlgebra;
using PortfolioOptimizer.Optimization.Solvers;

namespace PortfolioOptimizer.Optimization.Portfolio;

public interface IPortfolioOptimizer
{
    OptimizationResult Optimize(OptimizationInput input);

    /// <summary>The setup check before a run (AMIR-67): every problem of the input, each with a fix where one can be computed.</summary>
    IReadOnlyList<SetupFinding> Check(OptimizationInput input, CancellationToken ct = default);

    /// <summary>Minimum-variance portfolios across a grid of target returns, under the input's base constraints.</summary>
    IReadOnlyList<FrontierPoint> EfficientFrontier(OptimizationInput input, int points);
}

/// <summary>
/// Long-only mean-variance optimizer built on a convex QP solver.
/// <list type="bullet">
/// <item>Minimum variance and target return: exact convex QPs.</item>
/// <item>Maximum Sharpe: exact convex QP via the Cornuejols–Tütüncü homogenization (y = w/κ, (μ − rf)ᵀy = 1).</item>
/// <item>Maximum return for a volatility limit: bisection over target returns on the efficient frontier
/// (σ(r) of the frontier is monotone increasing above the minimum-variance return).</item>
/// <item>Max holdings / minimum position size: non-convex; handled by a documented heuristic that removes the smallest
/// position and re-solves until the limits are met. The result is feasible but not guaranteed globally optimal.</item>
/// </list>
/// </summary>
public sealed partial class MeanVarianceOptimizer(IQuadraticProgramSolver solver) : IPortfolioOptimizer
{
    private const double WeightTolerance = 1e-6;
    private const double ActiveWeight = 1e-6;
    private const double ZeroVariance = 1e-14;

    public MeanVarianceOptimizer() : this(new AdmmQpSolver()) { }

    public OptimizationResult Optimize(OptimizationInput input)
    {
        var diagnostics = new List<string>();
        var validation = ValidateInput(input);
        if (validation is not null) return Failure(input, OptimizationStatus.InvalidInput, validation, diagnostics);

        var n = input.Symbols.Count;
        var c = input.Constraints;
        var (lb, ub) = Bounds(input, diagnostics);

        var feasibility = PreCheckFeasibility(input, lb, ub);
        if (feasibility is not null) return Failure(input, OptimizationStatus.Infeasible, feasibility, diagnostics);

        var counters = new Counters();

        if (input.Objective == OptimizationObjective.EqualWeight)
            return Finish(input, EqualWeights(lb, ub, c.InvestedFraction), counters, diagnostics, "Equal-weight reference portfolio.");

        var forcedZero = new HashSet<int>(Enumerable.Range(0, n).Where(i => ub[i] <= 0));
        for (var attempt = 0; attempt <= n; attempt++)
        {
            var (lbA, ubA) = (lb.ToArray(), ub.ToArray());
            foreach (var i in forcedZero) { lbA[i] = 0; ubA[i] = 0; }

            if (TurnoverConflict(input, lbA, ubA, forcedZero) is { } conflict)
            {
                var msg = attempt == 0
                    ? conflict
                    : $"After removing positions to satisfy the holdings-count/minimum-position limits, the remaining problem is infeasible: {conflict}";
                return Failure(input, OptimizationStatus.Infeasible, msg, diagnostics, counters);
            }

            var spec = new ProblemSpec(input, lbA, ubA);
            var solved = SolveObjective(spec, input.Objective, counters);
            if (solved.Weights is null)
            {
                if (attempt == 0 && solved.Status == OptimizationStatus.Infeasible && DiagnoseConflict(input, lbA, ubA, counters) is { } cause)
                    solved = solved with { Message = $"{solved.Message} {cause}" };
                var msg = attempt == 0
                    ? solved.Message
                    : $"After removing positions to satisfy the holdings-count/minimum-position limits, the remaining problem is infeasible: {solved.Message}";
                return Failure(input, solved.Status, msg, diagnostics, counters);
            }

            var w = solved.Weights;
            var active = Enumerable.Range(0, n).Where(i => w[i] > ActiveWeight).ToList();
            var tooMany = c.MaxHoldings is { } k && active.Count > k;
            var small = c.MinPositionWeight is { } mp
                ? active.Where(i => w[i] < mp - WeightTolerance).ToList()
                : [];

            if (!tooMany && small.Count == 0)
                return Finish(input, w, counters, diagnostics, solved.Message, spec);

            var candidates = (small.Count > 0 ? small : active).Where(i => lb[i] <= 0).OrderBy(i => w[i]).ToList();
            if (candidates.Count == 0)
            {
                return Failure(input, OptimizationStatus.Infeasible,
                    "The holdings-count or minimum-position limit conflicts with assets that have a positive minimum weight.",
                    diagnostics, counters);
            }

            var remove = candidates[0];
            forcedZero.Add(remove);
            diagnostics.Add(
                $"Heuristic: removed {input.Symbols[remove]} (weight {w[remove]:P2}) to satisfy " +
                (small.Count > 0 ? $"minimum position size {c.MinPositionWeight:P2}" : $"maximum holdings {c.MaxHoldings}") + ".");
        }

        return Failure(input, OptimizationStatus.SolverFailure, "Cardinality heuristic did not converge.", diagnostics, counters);
    }

    public IReadOnlyList<FrontierPoint> EfficientFrontier(OptimizationInput input, int points)
    {
        if (points < 2) throw new ArgumentOutOfRangeException(nameof(points));
        if (ValidateInput(input) is not null) return [];
        var (lb, ub) = Bounds(input, []);
        if (PreCheckFeasibility(input, lb, ub) is not null) return [];

        var spec = new ProblemSpec(input, lb, ub);
        var counters = new Counters();
        var gmv = SolveMinVariance(spec, null, counters);
        var maxRet = SolveMaxReturn(spec, counters);
        if (gmv.Weights is null || maxRet.Weights is null) return [];

        var rMin = PortfolioMath.ExpectedReturn(gmv.Weights, input.ExpectedReturns);
        var rMax = PortfolioMath.ExpectedReturn(maxRet.Weights, input.ExpectedReturns);
        var result = new List<FrontierPoint> { Point(input, Clean(gmv.Weights, spec)) };
        if (rMax - rMin < 1e-8) return result;

        // Interior points: each solve starts from the previous point of its chain (neighbouring problems, same rows), with
        // a looser ADMM stopping rule – the active-set polish then restores full accuracy. The points are split into
        // FrontierChains consecutive blocks solved in parallel (the solver keeps no state between calls); the number of
        // chains is fixed, so the result never depends on the machine's cores. The last point is the maximum-return
        // portfolio itself (a min-variance problem pinned to the maximum return is degenerate and slow to solve).
        var interior = Enumerable.Range(1, points - 2).ToArray();
        var chains = Math.Min(FrontierChains, interior.Length);
        var solved = new double[]?[interior.Length];
        var chainCounters = Enumerable.Range(0, chains).Select(_ => new Counters()).ToArray();
        var p = spec.CovarianceBlock(2.0);
        var q = Vector<double>.Build.Dense(spec.VariableCount);
        Parallel.For(0, chains, chain =>
        {
            double[]? warmX = null, warmY = null;
            // Chain c gets the points [c·n/chains, (c+1)·n/chains).
            for (var idx = chain * interior.Length / chains; idx < (chain + 1) * interior.Length / chains; idx++)
            {
                var target = rMin + (rMax - rMin) * interior[idx] / (points - 1);
                var rows = spec.Rows.Append(new Row(Pad(input.ExpectedReturns, spec.VariableCount), target, double.PositiveInfinity, "target return")).ToList();
                var sol = SolveRows(p, q, rows, chainCounters[chain], FrontierSettings with { WarmX = warmX, WarmY = warmY });
                if (!sol.IsOptimal) continue;
                (warmX, warmY) = (sol.X, sol.Y);
                solved[idx] = sol.X.Take(spec.N).ToArray();
            }
        });
        foreach (var c in chainCounters)
        {
            counters.Calls += c.Calls;
            counters.Iterations += c.Iterations;
        }
        result.AddRange(solved.Where(w => w is not null).Select(w => Point(input, Clean(w!, spec))));
        result.Add(Point(input, Clean(maxRet.Weights, spec)));
        return result;
    }

    /// <summary>
    /// Interior frontier points are solved in this many parallel chains (AMIR-52): 500 stocks 5.2 → 3.8 s (1, 2, 8 chains:
    /// 5.2, 4.2, 4.5 s), 228 stocks 0.9 → 0.65 s (docs/performance.md). Fixed, so the points never depend on the cores.
    /// </summary>
    private const int FrontierChains = 4;

    // ---------------------------------------------------------------- objectives

    private SolveOutcome SolveObjective(ProblemSpec spec, OptimizationObjective objective, Counters counters)
    {
        var input = spec.Input;
        switch (objective)
        {
            case OptimizationObjective.MinimumVariance:
                return SolveMinVariance(spec, null, counters);

            case OptimizationObjective.TargetReturn:
            {
                var target = input.Constraints.TargetReturn!.Value;
                var maxRet = SolveMaxReturn(spec, counters);
                if (maxRet.Weights is null) return maxRet;
                var rMax = PortfolioMath.ExpectedReturn(maxRet.Weights, input.ExpectedReturns);
                if (target > rMax + 1e-9)
                    return SolveOutcome.Fail(OptimizationStatus.Infeasible,
                        $"Target return {target:P2} exceeds the maximum achievable expected return {rMax:P2} under the current constraints.");
                return SolveMinVariance(spec, Math.Min(target, rMax), counters);
            }

            case OptimizationObjective.MaximumSharpe:
                return SolveMaxSharpe(spec, counters);

            case OptimizationObjective.MaximumReturnForRisk:
                return SolveMaxReturnForRisk(spec, input.Constraints.MaxVolatility!.Value, counters);

            default:
                return SolveOutcome.Fail(OptimizationStatus.InvalidInput, $"Unsupported objective {objective}.");
        }
    }

    private SolveOutcome SolveMinVariance(ProblemSpec spec, double? targetReturn, Counters counters)
    {
        var rows = spec.Rows.ToList();
        if (targetReturn is { } target)
            rows.Add(new Row(Pad(spec.Input.ExpectedReturns, spec.VariableCount), target, double.PositiveInfinity, "target return"));

        var p = spec.CovarianceBlock(2.0);
        var q = Vector<double>.Build.Dense(spec.VariableCount);
        return Run(spec, p, q, rows, counters, "minimum variance");
    }

    /// <summary>
    /// Display-only frontier points: looser ADMM tolerance (the polish step makes them exact) and an iteration cap, so a
    /// slow point near the maximum return is left out instead of holding up the whole optimization.
    /// </summary>
    private static readonly QpSettings FrontierSettings = QpSettings.Default with { EpsAbs = 1e-7, EpsRel = 1e-7, MaxIterations = 1500 };

    /// <summary>
    /// Maximum expected return – a linear program. With budget, weight bounds and sector caps only (no turnover rows) it is
    /// solved exactly by the greedy rule: start at the lower bounds and give the remaining budget to the highest expected
    /// returns first, up to each asset's and each sector's limit (sectors are disjoint, so greedy is optimal). Otherwise –
    /// or if the greedy fill cannot place the whole budget – the QP solver with a tiny ε·wᵀΣw regularization is used.
    /// With turnover rows the greedy portfolio solves the LP without them; when it also meets the turnover limit it is
    /// feasible for the full LP and therefore optimal there (AMIR-48: the ADMM LP with a non-binding turnover limit hit
    /// its 100,000-iteration cap on 232 stocks and the frontier came back empty – docs/performance.md #22).
    /// </summary>
    private SolveOutcome SolveMaxReturn(ProblemSpec spec, Counters counters)
    {
        // Group limits (AMIR-66) overlap sectors and each other, so greedy ignores them: its portfolio solves a relaxation and
        // is optimal only when it meets them as well (the same argument as for the turnover rows); otherwise the solver decides.
        if (GreedyMaxReturn(spec) is { } exact &&
            MeetsGroupLimits(spec.Input, exact) &&
            (!spec.TurnoverApplied || Statistics.PerformanceMetrics.Turnover(spec.Input.CurrentWeights!, exact) <= spec.Input.Constraints.MaxTurnover!.Value))
            return SolveOutcome.Ok(exact, null);
        var p = spec.CovarianceBlock(2e-6);
        var q = Vector<double>.Build.DenseOfArray(Pad(spec.Input.ExpectedReturns, spec.VariableCount)).Negate();
        // Nearly a linear program (Σ only as a 2e-6 tie-break): a fixed rho first, since adaptive rho oscillated on thin
        // feasible regions (AMIR-67); SolveRows retries with adaptive rho if it does not settle.
        return Run(spec, p, q, spec.Rows, counters, "maximum return", MaxReturnSettings);
    }

    private static bool MeetsGroupLimits(OptimizationInput input, double[] w) =>
        input.Constraints.GroupLimits.All(g => GroupWeight(input, g, w) is var s && s <= g.MaxWeight + 1e-12 && s >= g.MinWeight - 1e-12);

    private static double GroupWeight(OptimizationInput input, GroupLimit g, double[] w)
    {
        var s = 0d;
        for (var i = 0; i < input.Symbols.Count; i++)
            if (input.Constraints.InGroup(g, input.Symbols[i])) s += w[i];
        return s;
    }

    private static double[]? GreedyMaxReturn(ProblemSpec spec)
    {
        var input = spec.Input;
        var c = input.Constraints;
        var w = (double[])spec.Lb.Clone();
        var remaining = c.InvestedFraction - w.Sum();
        if (remaining < -1e-12) return null;

        // Room left in each capped sector after the lower bounds.
        var sectorOf = new string?[spec.N];
        var room = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var (sector, cap) in c.SectorMaxWeights) room[sector] = cap;
        for (var i = 0; i < spec.N; i++)
        {
            var sector = c.Sectors.GetValueOrDefault(input.Symbols[i]);
            if (sector is not null && room.TryGetValue(sector, out var left)) { sectorOf[i] = sector; room[sector] = left - w[i]; }
        }
        if (room.Values.Any(r => r < -1e-12)) return null;

        foreach (var i in Enumerable.Range(0, spec.N).OrderByDescending(i => input.ExpectedReturns[i]).ThenBy(i => i))
        {
            if (remaining <= 1e-15) break;
            var add = Math.Min(spec.Ub[i] - w[i], remaining);
            if (sectorOf[i] is { } s) add = Math.Min(add, room[s]);
            if (add <= 0) continue;
            w[i] += add;
            remaining -= add;
            if (sectorOf[i] is { } s2) room[s2] -= add;
        }
        return remaining > 1e-9 ? null : w;
    }

    /// <summary>
    /// Maximum Sharpe is defined only if some feasible portfolio's expected return exceeds the risk-free rate, i.e. the
    /// maximum return does. Without turnover rows the greedy rule gives that maximum exactly, so it is checked first. With
    /// turnover rows it is an LP that ADMM solves far more slowly than the Sharpe problem itself (93,730 vs 9,045 iterations
    /// on 228 stocks – docs/performance.md #22), so the Sharpe problem is solved first: a solution whose excess return
    /// exceeds the threshold proves the maximum return does too (it is at least that portfolio's return), and the LP is
    /// skipped. Otherwise – or when the greedy upper bound (bounds and sectors without the turnover rows) already fails –
    /// the LP decides as before, and the result is the one the old order gave (the solver keeps no state between solves).
    /// </summary>
    private SolveOutcome SolveMaxSharpe(ProblemSpec spec, Counters counters)
    {
        var input = spec.Input;
        var rf = input.RiskFreeRate;
        SolveOutcome? sharpe = null;
        if (spec.TurnoverApplied && (GreedyMaxReturn(spec) is not { } bound || PortfolioMath.ExpectedReturn(bound, input.ExpectedReturns) - rf > 1e-9))
        {
            sharpe = SolveHomogenizedSharpe(spec, counters);
            if (sharpe.Weights is { } w && PortfolioMath.ExpectedReturn(w, input.ExpectedReturns) - rf > 1e-9) return sharpe;
        }

        var maxRet = SolveMaxReturn(spec, counters);
        if (maxRet.Weights is null) return maxRet;
        var rMax = PortfolioMath.ExpectedReturn(maxRet.Weights, input.ExpectedReturns);
        if (rMax - rf <= 1e-9)
        {
            return SolveOutcome.Fail(OptimizationStatus.Infeasible,
                $"No feasible portfolio has an expected return ({rMax:P2} at most) above the risk-free rate ({rf:P2}); the maximum Sharpe portfolio is undefined. " +
                "Lower the risk-free rate, extend the lookback window or choose minimum variance.");
        }
        return sharpe ?? SolveHomogenizedSharpe(spec, counters);
    }

    private SolveOutcome SolveHomogenizedSharpe(ProblemSpec spec, Counters counters)
    {
        var input = spec.Input;
        var rf = input.RiskFreeRate;

        // Homogenized problem in v = [y (n), t (n, optional), κ]. Every row lo ≤ a·x ≤ hi becomes lo·κ ≤ a·v ≤ hi·κ.
        var nv = spec.VariableCount + 1;
        var kIdx = nv - 1;
        var rows = new List<Row>();
        foreach (var r in spec.Rows)
        {
            var a = Pad(r.Coefficients, nv);
            if (Math.Abs(r.Upper - r.Lower) < 1e-15)
            {
                var eq = (double[])a.Clone(); eq[kIdx] = -r.Lower;
                rows.Add(new Row(eq, 0, 0, r.Label));
                continue;
            }
            if (double.IsFinite(r.Lower))
            {
                var lo = (double[])a.Clone(); lo[kIdx] = -r.Lower;
                rows.Add(new Row(lo, 0, double.PositiveInfinity, r.Label));
            }
            if (double.IsFinite(r.Upper))
            {
                var hi = (double[])a.Clone(); hi[kIdx] = -r.Upper;
                rows.Add(new Row(hi, double.NegativeInfinity, 0, r.Label));
            }
        }

        // Excess return of the invested portfolio: (μ − rf / invested)ᵀ y = 1, since Σw = invested.
        var excess = new double[nv];
        for (var i = 0; i < spec.N; i++) excess[i] = input.ExpectedReturns[i] - rf / input.Constraints.InvestedFraction;
        rows.Add(new Row(excess, 1, 1, "normalized excess return"));
        var kappa = new double[nv]; kappa[kIdx] = 1;
        rows.Add(new Row(kappa, 0, double.PositiveInfinity, "κ ≥ 0"));

        var p = Matrix<double>.Build.Dense(nv, nv);
        var cov = spec.CovarianceBlock(2.0);
        p.SetSubMatrix(0, 0, cov);
        var q = Vector<double>.Build.Dense(nv);

        var sol = SolveRows(p, q, rows, counters);
        if (!sol.IsOptimal)
            return SolveOutcome.FromQp(sol, "maximum Sharpe");

        var k = sol.X[kIdx];
        if (k <= 1e-12)
            return SolveOutcome.Fail(OptimizationStatus.SolverFailure, "Maximum Sharpe solver returned a degenerate scaling factor (κ ≈ 0).");
        var w = new double[spec.N];
        for (var i = 0; i < spec.N; i++) w[i] = sol.X[i] / k;
        return SolveOutcome.Ok(w, null);
    }

    private SolveOutcome SolveMaxReturnForRisk(ProblemSpec spec, double maxVol, Counters counters)
    {
        var input = spec.Input;
        var gmv = SolveMinVariance(spec, null, counters);
        if (gmv.Weights is null) return gmv;
        var gmvVol = PortfolioMath.Volatility(gmv.Weights, input.Covariance);
        if (gmvVol > maxVol + 1e-9)
        {
            return SolveOutcome.Fail(OptimizationStatus.Infeasible,
                $"The lowest achievable volatility under the constraints is {gmvVol:P2}, above the volatility limit of {maxVol:P2}.");
        }

        var maxRet = SolveMaxReturn(spec, counters);
        if (maxRet.Weights is null) return maxRet;
        var rLo = PortfolioMath.ExpectedReturn(gmv.Weights, input.ExpectedReturns);
        var rHi = PortfolioMath.ExpectedReturn(maxRet.Weights, input.ExpectedReturns);

        if (PortfolioMath.Volatility(maxRet.Weights, input.Covariance) <= maxVol)
            return SolveOutcome.Ok(maxRet.Weights, "Volatility limit is not binding; the maximum-return efficient portfolio is selected.");

        // Each bisection solve starts from the previous one (AMIR-52): neighbouring problems differ only in the target
        // return's bound; the polish makes every solution exact, so only the iteration count changes.
        var best = gmv.Weights;
        var p = spec.CovarianceBlock(2.0);
        var q = Vector<double>.Build.Dense(spec.VariableCount);
        double[]? warmX = null, warmY = null;
        for (var it = 0; it < 60 && rHi - rLo > 1e-9; it++)
        {
            var mid = 0.5 * (rLo + rHi);
            var rows = spec.Rows.Append(new Row(Pad(input.ExpectedReturns, spec.VariableCount), mid, double.PositiveInfinity, "target return")).ToList();
            var qp = SolveRows(p, q, rows, counters, QpSettings.Default with { WarmX = warmX, WarmY = warmY });
            if (!qp.IsOptimal) { rHi = mid; continue; }
            (warmX, warmY) = (qp.X, qp.Y);
            var w = qp.X.Take(spec.N).ToArray();
            if (PortfolioMath.Volatility(w, input.Covariance) <= maxVol)
            {
                rLo = mid;
                best = w;
            }
            else rHi = mid;
        }
        return SolveOutcome.Ok(best, null);
    }

    // ---------------------------------------------------------------- QP plumbing

    private static readonly QpSettings MaxReturnSettings = QpSettings.Default with { AdaptiveRhoInterval = 0 };

    private SolveOutcome Run(ProblemSpec spec, Matrix<double> p, Vector<double> q, IReadOnlyList<Row> rows, Counters counters, string label, QpSettings? settings = null)
    {
        var sol = SolveRows(p, q, rows, counters, settings);
        if (!sol.IsOptimal) return SolveOutcome.FromQp(sol, label);
        return SolveOutcome.Ok(sol.X.Take(spec.N).ToArray(), null);
    }

    private QpSolution SolveRows(Matrix<double> p, Vector<double> q, IReadOnlyList<Row> rows, Counters counters, QpSettings? settings = null)
    {
        var nv = p.RowCount;
        var a = Matrix<double>.Build.Dense(rows.Count, nv);
        var l = Vector<double>.Build.Dense(rows.Count);
        var u = Vector<double>.Build.Dense(rows.Count);
        for (var r = 0; r < rows.Count; r++)
        {
            for (var j = 0; j < nv; j++) a[r, j] = rows[r].Coefficients[j];
            l[r] = rows[r].Lower;
            u[r] = rows[r].Upper;
        }
        counters.Cancel.ThrowIfCancellationRequested();
        var sol = solver.Solve(new QuadraticProgram(p, q, a, l, u), settings);
        counters.Calls++;
        counters.Iterations += sol.Iterations;
        // Adaptive rho can oscillate on thin feasible regions with many active ranges: the owner's 46-stock Max Sharpe setup of
        // 2026-12-03 ran 100,000 iterations at residuals ~1e-4; with a fixed rho it solved in 14,080 iterations to 1e-9 (same
        // objective to 1e-4). One retry with the other rho rule (fixed ⇄ adaptive), only after the iteration limit; its result is
        // verified like any other.
        if (sol.Status == QpStatus.MaxIterationsReached)
        {
            counters.Cancel.ThrowIfCancellationRequested();
            var s = settings ?? QpSettings.Default;
            var retry = solver.Solve(new QuadraticProgram(p, q, a, l, u),
                s with { AdaptiveRhoInterval = s.AdaptiveRhoInterval > 0 ? 0 : QpSettings.Default.AdaptiveRhoInterval, WarmX = null, WarmY = null });
            counters.Calls++;
            counters.Iterations += retry.Iterations;
            if (retry.IsOptimal) return retry;
        }
        return sol;
    }

    // ---------------------------------------------------------------- validation & feasibility

    private static string? ValidateInput(OptimizationInput input)
    {
        var n = input.Symbols.Count;
        var c = input.Constraints;
        if (n == 0) return "The asset universe is empty.";
        if (input.ExpectedReturns.Length != n) return "Expected return vector length does not match the number of assets.";
        if (input.Covariance.GetLength(0) != n || input.Covariance.GetLength(1) != n) return "Covariance matrix dimensions do not match the number of assets.";
        if (input.ExpectedReturns.Any(v => !double.IsFinite(v))) return "Expected returns contain non-finite values.";
        for (var i = 0; i < n; i++)
            for (var j = 0; j < n; j++)
            {
                if (!double.IsFinite(input.Covariance[i, j])) return "Covariance matrix contains non-finite values.";
                if (Math.Abs(input.Covariance[i, j] - input.Covariance[j, i]) > 1e-10) return "Covariance matrix is not symmetric.";
            }
        if (c.MinWeight < 0 || c.AssetBounds.Values.Any(b => b.Min < 0))
            return "Negative minimum weights (short selling) are not supported in this release.";
        if (c.MaxWeight <= 0 || c.MaxWeight > 1) return "Maximum weight must be in (0, 1].";
        if (c.MinWeight > c.MaxWeight) return "Minimum weight exceeds maximum weight.";
        if (c.CashReserve is < 0 or >= 1) return "Cash reserve must be in [0, 1).";
        if (c.MaxHoldings is < 1) return "Maximum holdings must be at least 1.";
        if (c.MinPositionWeight is < 0 or > 1) return "Minimum position size must be in [0, 1].";
        if (c.MinPositionWeight is { } mp && mp > c.MaxWeight) return "Minimum position size exceeds the maximum weight per asset.";
        if (c.MaxTurnover is < 0) return "Maximum turnover must be non-negative.";
        if (c.SectorMaxWeights.Values.Any(v => v is < 0 or > 1)) return "Sector limits must be in [0, 1].";
        if (c.GroupLimits.FirstOrDefault(g => g.MaxWeight is < 0 or > 1 || g.MinWeight is < 0 or > 1 || !double.IsFinite(g.MaxWeight) || !double.IsFinite(g.MinWeight)) is { } bad)
            return $"The {bad.Label} limits must be in [0, 1].";
        if (c.GroupLimits.FirstOrDefault(g => g.MinWeight > g.MaxWeight) is { } crossed)
            return $"The minimum of {crossed.Label} ({crossed.MinWeight:P2}) is above its maximum ({crossed.MaxWeight:P2}).";
        if (input.CurrentWeights is { } cw && cw.Length != n) return "Current weights length does not match the number of assets.";
        if (input.Objective == OptimizationObjective.TargetReturn && c.TargetReturn is null) return "A target return is required for the target-return objective.";
        if (input.Objective == OptimizationObjective.MaximumReturnForRisk && c.MaxVolatility is not > 0) return "A positive volatility limit is required for the risk-constrained objective.";
        if (!double.IsFinite(input.RiskFreeRate)) return "Risk-free rate must be finite.";
        return null;
    }

    private static (double[] Lb, double[] Ub) Bounds(OptimizationInput input, List<string> diagnostics)
    {
        var n = input.Symbols.Count;
        var c = input.Constraints;
        var excluded = new HashSet<string>(c.ExcludedSymbols, StringComparer.OrdinalIgnoreCase);
        var lb = new double[n];
        var ub = new double[n];
        for (var i = 0; i < n; i++)
        {
            var sym = input.Symbols[i];
            (lb[i], ub[i]) = c.AssetBounds.TryGetValue(sym, out var b) ? (b.Min, b.Max) : (c.MinWeight, c.MaxWeight);
            if (excluded.Contains(sym))
            {
                lb[i] = ub[i] = 0;
                diagnostics.Add($"{sym} excluded by configuration.");
            }
            else if (input.Covariance[i, i] < ZeroVariance)
            {
                lb[i] = ub[i] = 0;
                diagnostics.Add($"{sym} excluded: zero variance over the estimation window (constant or stale prices).");
            }
        }
        return (lb, ub);
    }

    /// <summary>The first blocking finding of the structural checks (weights, holdings, ranges per kind and nested ranges), or null.</summary>
    private static string? PreCheckFeasibility(OptimizationInput input, double[] lb, double[] ub) =>
        StructuralFindings(input, lb, ub).FirstOrDefault(f => f.Severity == FindingSeverity.Blocked)?.Message;

    private static bool IsSector(string kind) => string.Equals(kind, SectorKind, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Names the kinds of limits behind an infeasible solve (AMIR-66). Each kind fits on its own (pre-checks), so a conflict
    /// lies between kinds, with the sectors, or with the turnover limit. The limits alone (no target-return or volatility row)
    /// are solved again, then once without each kind: a kind whose removal makes the rest feasible is part of the conflict.
    /// Only after a failed solve, so successful runs cost nothing; a solve that does not converge counts as "not feasible".
    /// </summary>
    private string? DiagnoseConflict(OptimizationInput input, double[] lb, double[] ub, Counters counters) =>
        DiagnoseConflict(input, lb, ub, counters, out _);

    /// <summary>As above; <paramref name="causes"/> are the kinds named (all kinds when no single one helps, empty when the limits fit).</summary>
    private string? DiagnoseConflict(OptimizationInput input, double[] lb, double[] ub, Counters counters, out List<string> causes)
    {
        var c = input.Constraints;
        causes = [];
        var kinds = c.GroupLimits.Select(g => g.Kind).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (c.SectorMaxWeights.Count > 0 && !kinds.Contains(SectorKind, StringComparer.OrdinalIgnoreCase)) kinds.Insert(0, SectorKind);
        if (kinds.Count == 0) return null;

        // Leaving one kind out only names the cause: those solves stop at DiagnosisIterations (not settled = "does not fit").
        bool Feasible(PortfolioConstraints constraints, QpSettings? settings = null)
        {
            var spec = new ProblemSpec(input with { Constraints = constraints }, lb, ub);
            return SolveRows(spec.CovarianceBlock(2.0), Vector<double>.Build.Dense(spec.VariableCount), spec.Rows, counters, settings).IsOptimal;
        }
        PortfolioConstraints Without(string kind) => c with
        {
            GroupLimits = [.. c.GroupLimits.Where(g => !string.Equals(g.Kind, kind, StringComparison.OrdinalIgnoreCase))],
            SectorMaxWeights = string.Equals(kind, SectorKind, StringComparison.OrdinalIgnoreCase)
                ? new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase) : c.SectorMaxWeights,
        };

        if (Feasible(c)) return null; // the limits fit together: the target return or volatility limit is what fails
        var found = kinds.Where(k => Feasible(Without(k), DiagnosisSettings)).ToList();
        causes = found.Count == 0 ? kinds : found;
        string Names(IEnumerable<string> ks) => string.Join(" and ", ks.Select(LimitNoun));
        return found.Count switch
        {
            0 => $"Leaving out any one kind of limit ({Names(kinds)}) does not help: several of them clash together.",
            1 when kinds.Count == 1 => $"The {Names(found)} limits clash with the weight bounds or the turnover limit.",
            1 => $"The {Names(found)} limits are the cause: without them the other limits fit.",
            _ => $"The {Names(found)} limits clash: leaving out any one of them makes the rest fit.",
        };
    }

    /// <summary>Kind of the sector groups in <see cref="PortfolioConstraints.Groups"/> (sector minimums) and in messages.</summary>
    public const string SectorKind = "Sector";

    /// <summary>
    /// Iteration cap of the "without one kind" solves (AMIR-67): one of them ran the full 100,000 iterations (4.2 s) on the
    /// owner's 46-stock setup without settling; the others settle within 4,000.
    /// </summary>
    private static readonly QpSettings DiagnosisSettings = QpSettings.Default with { MaxIterations = 20_000 };

    private static string LimitNoun(string kind) => kind.ToLowerInvariant() switch
    {
        "country" or "currency" or "sector" => kind.ToLowerInvariant(),
        _ => $"{kind} label",
    };

    private static string Points(double share) => $"{share * 100:0.##} percentage points";

    /// <summary>The words for the groups of a kind in messages: "currencies", "markets", "Style labels".</summary>
    internal static string KindNoun(string kind) => kind.ToLowerInvariant() switch
    {
        "country" => "markets",
        "currency" => "currencies",
        "sector" => "sectors",
        _ => $"{kind} labels",
    };

    /// <summary>Why one kind's limits cannot hold the invested share (with the points to change), or null when they can.</summary>
    private static string? GroupRoomProblem(OptimizationInput input, string kind, IReadOnlyList<GroupLimit> limits, double[] lb, double[] ub)
    {
        var c = input.Constraints;
        var invested = c.InvestedFraction;
        var limited = new bool[lb.Length];
        double low = 0, high = 0;
        foreach (var limit in limits)
        {
            var members = Enumerable.Range(0, lb.Length).Where(i => c.InGroup(limit, input.Symbols[i])).ToList();
            foreach (var i in members) limited[i] = true;
            var (gLb, gUb) = (members.Sum(i => lb[i]), members.Sum(i => ub[i]));
            if (gLb > limit.MaxWeight + 1e-9)
                return $"Minimum weights per asset in {limit.Label} add up to {gLb:P2}, above its maximum of {limit.MaxWeight:P2}.";
            if (limit.MinWeight > Math.Min(limit.MaxWeight, gUb) + 1e-9)
                return limit.MinWeight > limit.MaxWeight
                    ? $"The minimum of {limit.Label} ({limit.MinWeight:P2}) is above its maximum ({limit.MaxWeight:P2})."
                    : $"The {limit.Label} group needs at least {limit.MinWeight:P2}, but its {members.Count(i => ub[i] > 0)} eligible stock(s) can hold at most {gUb:P2} under the maximum weight per asset.";
            low += Math.Max(limit.MinWeight, gLb);
            high += Math.Min(limit.MaxWeight, gUb);
        }
        var free = Enumerable.Range(0, lb.Length).Where(i => !limited[i]).ToList();
        low += free.Sum(i => lb[i]);
        high += free.Sum(i => ub[i]);
        var names = string.Join(", ", limits.Select(l => l.Group).Order(StringComparer.OrdinalIgnoreCase));
        if (high < invested - 1e-9)
        {
            var who = free.Count(i => ub[i] > 0) == 0
                ? $"The {limits.Count} {KindNoun(kind)} of the universe ({names}) can hold at most {high:P2} under their maximums"
                : $"Under the maximums of the {KindNoun(kind)} {names} (other stocks at their maximum weight) at most {high:P2} can be invested";
            return $"{who}, but {invested:P2} must be invested: raise these maximums by {Points(invested - high)} in total, or leave one open.";
        }
        if (low > invested + 1e-9)
            return $"The minimums of the {KindNoun(kind)} {names} add up to {low:P2}, more than the {invested:P2} invested: lower them by {Points(low - invested)} in total.";
        return null;
    }

    /// <summary>
    /// A lower bound of the turnover every allowed portfolio needs, compared with the limit (AMIR-48). With sells =
    /// Σ(w0 − w)⁺ and buys = Σ(w − w0)⁺, buys − sells = Σw − Σw0, so turnover = ½(sells + buys) = sells + ½(invested − Σw0)
    /// exactly, and buys ≥ 0 needs sells ≥ Σw0 − invested. Sells are at least the current weight of every held asset
    /// forced to zero (excluded, zero variance or removed by the holdings heuristic) plus – with at most k holdings – the
    /// smallest H′ − k current weights of the H′ other held assets, since only a complete sale reduces the count. A bound
    /// above the limit proves that no portfolio meets both, so the problem is infeasible – said at once instead of after
    /// an ADMM solve that cannot certify it within its iteration limit (31.6 s on 228 stocks, docs/performance.md #22).
    /// Never rejects a feasible problem: every term is a lower bound.
    /// <para>
    /// A second bound (AMIR-51) covers weight bounds and sector caps: the smallest Σ|w − w0| over budget, bounds and
    /// (non-overlapping) sector caps, see <see cref="MinimumMove"/>. Turnover is half of it.
    /// </para>
    /// </summary>
    private static string? TurnoverConflict(OptimizationInput input, double[] lb, double[] ub, IReadOnlySet<int> forcedZero)
    {
        var c = input.Constraints;
        if (c.MaxTurnover is not { } limit || input.CurrentWeights is not { } w0 || !w0.Any(v => v > 0)) return null;
        var forcedSells = forcedZero.Where(i => w0[i] > 0).Sum(i => w0[i]);
        var kept = Enumerable.Range(0, w0.Length).Where(i => w0[i] > 0 && !forcedZero.Contains(i)).Select(i => w0[i]).Order().ToList();
        var mustSell = c.MaxHoldings is { } k && kept.Count > k ? kept.Take(kept.Count - k).Sum() : 0;
        var held = w0.Sum();
        var move = MinimumMove(input, w0, lb, ub);
        var bound = Math.Max(Math.Max(forcedSells + mustSell, held - c.InvestedFraction) + 0.5 * (c.InvestedFraction - held), move.Total / 2);
        if (bound <= limit + WeightTolerance) return null;

        var reasons = new List<string>();
        if (Math.Abs(c.InvestedFraction - held) > WeightTolerance)
            reasons.Add($"the stocks of this optimization make up {held:P2} of the portfolio now and {c.InvestedFraction:P2} after it, so " +
                        $"{Math.Abs(c.InvestedFraction - held):P2} must be {(c.InvestedFraction > held ? "bought" : "sold")}");
        if (forcedSells > 0) reasons.Add($"held positions that must be closed make up {forcedSells:P2} of the portfolio");
        if (move.OutOfBounds - forcedSells > WeightTolerance)
            reasons.Add($"current weights outside the allowed range per stock (e.g. above the maximum weight) must change by {move.OutOfBounds - forcedSells:P2}");
        if (move.SectorExcess > WeightTolerance)
            reasons.Add($"sectors above their limits ({string.Join(", ", move.Sectors)}) must be reduced by {move.SectorExcess:P2} – bought back elsewhere where the budget requires it");
        if (mustSell > 0) reasons.Add($"staying within {c.MaxHoldings} holdings means selling at least {kept.Count - c.MaxHoldings!.Value} of the {kept.Count} held positions ({mustSell:P2} of the portfolio)");
        return $"The turnover limit of {limit:P2} cannot be met: {string.Join("; ", reasons)} – a turnover of at least {bound:P2}. " +
               "Raise the turnover limit, or change the holdings limit, the cash reserve or the universe.";
    }

    /// <summary>
    /// The smallest Σ|w − w0| of any w with ℓ ≤ w ≤ u, Σ over each capped sector ≤ its cap and Σw = invested fraction
    /// (sectors do not overlap: one per asset). Three forced steps, none of which another can undo:
    /// <list type="number">
    /// <item>each weight into its own bounds: c = clamp(w0, ℓ, u), cost Σ|c − w0| (per asset, no cheaper way);</item>
    /// <item>each capped sector with Σc above its cap must lose the excess (cost 1 per unit; it cannot come from an asset
    /// already at ℓ, and Σℓ ≤ cap is pre-checked);</item>
    /// <item>the remaining gap |invested − Σ| is bought or sold (cost 1 per unit): buying is only possible where an asset
    /// has room – never an asset that steps 1–2 lowered (at u, or in a sector now at its cap) – and selling only above ℓ,
    /// never an asset step 1 raised (at ℓ); so no unit of step 3 undoes a unit of steps 1–2.</item>
    /// </list>
    /// The sum is a lower bound of the distance of every allowed portfolio (exact when the pre-checked capacities hold), so
    /// half of it is a lower bound of the turnover – a check against it never rejects a feasible problem.
    /// </summary>
    private static (double Total, double OutOfBounds, double SectorExcess, List<string> Sectors) MinimumMove(
        OptimizationInput input, double[] w0, double[] lb, double[] ub)
    {
        var c = input.Constraints;
        var clamped = new double[w0.Length];
        var outOfBounds = 0d;
        for (var i = 0; i < w0.Length; i++)
        {
            clamped[i] = Math.Clamp(w0[i], lb[i], Math.Max(lb[i], ub[i]));
            outOfBounds += Math.Abs(clamped[i] - w0[i]);
        }
        var sum = clamped.Sum();
        var excess = 0d;
        var sectors = new List<string>();
        foreach (var (sector, cap) in c.SectorMaxWeights)
        {
            var inSector = Enumerable.Range(0, w0.Length)
                .Where(i => string.Equals(c.Sectors.GetValueOrDefault(input.Symbols[i]), sector, StringComparison.OrdinalIgnoreCase))
                .Sum(i => clamped[i]);
            if (inSector <= cap + 1e-12) continue;
            excess += inSector - cap;
            sum -= inSector - cap;
            sectors.Add(sector);
        }
        return (outOfBounds + excess + Math.Abs(c.InvestedFraction - sum), outOfBounds, excess, sectors);
    }

    private static double[] EqualWeights(double[] lb, double[] ub, double invested)
    {
        var eligible = Enumerable.Range(0, lb.Length).Where(i => ub[i] > 0).ToArray();
        var w = new double[lb.Length];
        foreach (var i in eligible) w[i] = invested / eligible.Length;
        return w;
    }

    private OptimizationResult Finish(OptimizationInput input, double[] raw, Counters counters, List<string> diagnostics, string? note, ProblemSpec? spec = null)
    {
        var (lb, ub) = Bounds(input, []);
        spec ??= new ProblemSpec(input, lb, ub);
        var w = Clean(raw, spec);
        var violation = Verify(input, w, spec);
        if (violation is not null)
        {
            var status = input.Objective == OptimizationObjective.EqualWeight ? OptimizationStatus.Infeasible : OptimizationStatus.SolverFailure;
            return Failure(input, status, $"The resulting allocation violates a constraint: {violation}", diagnostics, counters);
        }

        if (!string.IsNullOrWhiteSpace(note)) diagnostics.Add(note);
        if (spec.TurnoverIgnored) diagnostics.Add("Turnover limit not applied: the portfolio holds none of these assets.");
        var stats = PortfolioMath.Statistics(w, input.ExpectedReturns, input.Covariance, input.RiskFreeRate);
        return new OptimizationResult(
            OptimizationStatus.Optimal, input.Objective, input.Symbols, w, stats,
            PortfolioMath.RiskContributions(w, input.Covariance),
            "Optimization succeeded.", diagnostics, counters.Iterations, counters.Calls);
    }

    private static double[] Clean(double[] raw, ProblemSpec spec)
    {
        var w = new double[spec.N];
        for (var i = 0; i < spec.N; i++)
        {
            var v = raw[i] < 1e-8 ? 0 : raw[i];
            w[i] = Math.Clamp(v, spec.Lb[i], spec.Ub[i]);
        }
        var sum = w.Sum();
        var target = spec.Input.Constraints.InvestedFraction;
        if (sum > 0 && Math.Abs(sum - target) < 1e-5)
        {
            for (var i = 0; i < spec.N; i++) w[i] *= target / sum;
        }
        return w;
    }

    private static string? Verify(OptimizationInput input, double[] w, ProblemSpec spec)
    {
        var c = input.Constraints;
        for (var i = 0; i < w.Length; i++)
        {
            if (w[i] < spec.Lb[i] - WeightTolerance || w[i] > spec.Ub[i] + WeightTolerance)
                return $"{input.Symbols[i]} weight {w[i]:P4} is outside [{spec.Lb[i]:P2}, {spec.Ub[i]:P2}].";
        }
        if (Math.Abs(w.Sum() - c.InvestedFraction) > WeightTolerance)
            return $"weights sum to {w.Sum():P4} instead of {c.InvestedFraction:P2}.";
        foreach (var (sector, cap) in c.SectorMaxWeights)
        {
            var s = Enumerable.Range(0, w.Length)
                .Where(i => string.Equals(c.Sectors.GetValueOrDefault(input.Symbols[i]), sector, StringComparison.OrdinalIgnoreCase))
                .Sum(i => w[i]);
            if (s > cap + WeightTolerance) return $"sector {sector} weight {s:P4} exceeds {cap:P2}.";
        }
        foreach (var g in c.GroupLimits)
        {
            var s = GroupWeight(input, g, w);
            if (s > g.MaxWeight + WeightTolerance) return $"{g.Label} weight {s:P4} exceeds {g.MaxWeight:P2}.";
            if (s < g.MinWeight - WeightTolerance) return $"{g.Label} weight {s:P4} is below its minimum {g.MinWeight:P2}.";
        }
        if (spec.TurnoverApplied && input.CurrentWeights is { } cw)
        {
            var to = Statistics.PerformanceMetrics.Turnover(cw, w);
            if (to > c.MaxTurnover!.Value + WeightTolerance) return $"turnover {to:P4} exceeds {c.MaxTurnover:P2}.";
        }
        if (input.Objective == OptimizationObjective.TargetReturn &&
            PortfolioMath.ExpectedReturn(w, input.ExpectedReturns) < c.TargetReturn!.Value - 1e-6)
            return "expected return is below the target.";
        if (input.Objective == OptimizationObjective.MaximumReturnForRisk &&
            PortfolioMath.Volatility(w, input.Covariance) > c.MaxVolatility!.Value + 1e-6)
            return "volatility exceeds the limit.";
        return null;
    }

    private static OptimizationResult Failure(OptimizationInput input, OptimizationStatus status, string message, List<string> diagnostics, Counters? counters = null) =>
        new(status, input.Objective, input.Symbols, null, null, null, message, diagnostics, counters?.Iterations ?? 0, counters?.Calls ?? 0);

    private static FrontierPoint Point(OptimizationInput input, double[] w)
    {
        var s = PortfolioMath.Statistics(w, input.ExpectedReturns, input.Covariance, input.RiskFreeRate);
        return new FrontierPoint(s.ExpectedReturn, s.Volatility, s.SharpeRatio, w);
    }

    private static double[] Pad(IReadOnlyList<double> v, int length)
    {
        var r = new double[length];
        for (var i = 0; i < Math.Min(v.Count, length); i++) r[i] = v[i];
        return r;
    }

    // ---------------------------------------------------------------- problem representation

    private sealed record Row(double[] Coefficients, double Lower, double Upper, string Label);

    private sealed class Counters
    {
        public int Iterations;
        public int Calls;
        /// <summary>Stops a setup check between solves when its request is cancelled (a newer check replaced it).</summary>
        public CancellationToken Cancel;
    }

    private sealed record SolveOutcome(OptimizationStatus Status, double[]? Weights, string Message)
    {
        public static SolveOutcome Ok(double[] w, string? note) => new(OptimizationStatus.Optimal, w, note ?? "");
        public static SolveOutcome Fail(OptimizationStatus status, string message) => new(status, null, message);

        public static SolveOutcome FromQp(QpSolution sol, string label) => sol.Status switch
        {
            QpStatus.PrimalInfeasible => Fail(OptimizationStatus.Infeasible,
                $"The {label} problem is infeasible: the combination of weight bounds, sector, country, currency or label limits, turnover limit and return/risk targets cannot be satisfied simultaneously."),
            _ => Fail(OptimizationStatus.SolverFailure,
                $"The {label} solver did not converge ({sol.Status}). {sol.Message}"),
        };
    }

    /// <summary>
    /// Variables x = [w (n), t (n, only when a turnover limit applies)]; linear rows lo ≤ a·x ≤ hi.
    /// </summary>
    private sealed class ProblemSpec
    {
        public ProblemSpec(OptimizationInput input, double[] lb, double[] ub)
        {
            Input = input;
            Lb = lb;
            Ub = ub;
            N = input.Symbols.Count;
            var c = input.Constraints;
            var hasHoldings = input.CurrentWeights is { } cw && cw.Any(v => v > 0);
            TurnoverApplied = c.MaxTurnover.HasValue && hasHoldings;
            TurnoverIgnored = c.MaxTurnover.HasValue && !hasHoldings;
            // One auxiliary t_i per HELD asset only: for w0_i = 0, |w_i − w0_i| = w_i (long only), so w_i enters the turnover
            // sum directly. Same feasible set; the rows t_i ≥ ±w_i of unheld assets left at zero made the polish's KKT
            // system degenerate (three active rows for two variables), so no turnover solve was ever polished (AMIR-48).
            var held = TurnoverApplied ? Enumerable.Range(0, N).Where(i => input.CurrentWeights![i] > 0).ToArray() : [];
            VariableCount = N + held.Length;

            var rows = new List<Row>();
            var budget = new double[VariableCount];
            for (var i = 0; i < N; i++) budget[i] = 1;
            rows.Add(new Row(budget, c.InvestedFraction, c.InvestedFraction, "budget"));

            for (var i = 0; i < N; i++)
            {
                var a = new double[VariableCount];
                a[i] = 1;
                rows.Add(new Row(a, lb[i], ub[i], $"bounds {input.Symbols[i]}"));
            }

            foreach (var (sector, cap) in c.SectorMaxWeights)
            {
                var a = new double[VariableCount];
                var any = false;
                for (var i = 0; i < N; i++)
                {
                    if (string.Equals(c.Sectors.GetValueOrDefault(input.Symbols[i]), sector, StringComparison.OrdinalIgnoreCase))
                    {
                        a[i] = 1;
                        any = true;
                    }
                }
                if (any) rows.Add(new Row(a, double.NegativeInfinity, cap, $"sector {sector}"));
            }

            foreach (var g in c.GroupLimits)
            {
                var a = new double[VariableCount];
                var any = false;
                for (var i = 0; i < N; i++)
                    if (c.InGroup(g, input.Symbols[i])) { a[i] = 1; any = true; }
                if (any || g.HasMinimum) rows.Add(new Row(a, g.HasMinimum ? g.MinWeight : double.NegativeInfinity, g.MaxWeight, g.Label));
            }

            if (TurnoverApplied)
            {
                var w0 = input.CurrentWeights!;
                var sumT = new double[VariableCount];
                for (var i = 0; i < N; i++) sumT[i] = 1; // unheld assets: |w_i − 0| = w_i
                for (var h = 0; h < held.Length; h++)
                {
                    var i = held[h];
                    sumT[i] = 0;
                    var a1 = new double[VariableCount]; a1[N + h] = 1; a1[i] = -1; // t − w ≥ −w0
                    rows.Add(new Row(a1, -w0[i], double.PositiveInfinity, "turnover+"));
                    var a2 = new double[VariableCount]; a2[N + h] = 1; a2[i] = 1;  // t + w ≥ w0
                    rows.Add(new Row(a2, w0[i], double.PositiveInfinity, "turnover-"));
                    sumT[N + h] = 1;
                }
                // ½ Σ|w − w0| ≤ T  ⇔  Σ_held t + Σ_unheld w ≤ 2T
                rows.Add(new Row(sumT, double.NegativeInfinity, 2 * c.MaxTurnover!.Value, "turnover"));
            }

            Rows = rows;
        }

        public OptimizationInput Input { get; }
        public double[] Lb { get; }
        public double[] Ub { get; }
        public int N { get; }
        public int VariableCount { get; }
        public bool TurnoverApplied { get; }
        public bool TurnoverIgnored { get; }
        public IReadOnlyList<Row> Rows { get; }

        public Matrix<double> CovarianceBlock(double scale)
        {
            var p = Matrix<double>.Build.Dense(VariableCount, VariableCount);
            for (var i = 0; i < N; i++)
                for (var j = 0; j < N; j++)
                    p[i, j] = Input.Covariance[i, j] * scale;
            return p;
        }
    }
}
