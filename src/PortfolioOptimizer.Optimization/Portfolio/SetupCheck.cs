using PortfolioOptimizer.Optimization.Solvers;
using MathNet.Numerics.LinearAlgebra;

namespace PortfolioOptimizer.Optimization.Portfolio;

public enum FindingSeverity { Blocked, Warning }

/// <summary>
/// A change that resolves a finding, applied only when the user chooses it. <paramref name="Target"/> is a setting
/// ("MaxWeight", "MinWeight", "MaxHoldings", "TargetReturn", "MaxVolatility", "RiskFreeRate", "MaxTurnover") or a range end
/// ("Min:&lt;kind&gt;" / "Max:&lt;kind&gt;" with <paramref name="Group"/>); <paramref name="Value"/> is a fraction (a count for
/// MaxHoldings).
/// </summary>
public sealed record SetupFix(string Target, string? Group, double Value, string Label);

/// <summary>One result of the setup check: Blocked = the run would fail; Warning = it runs, but worth knowing.</summary>
public sealed record SetupFinding(FindingSeverity Severity, string Area, string Message, IReadOnlyList<SetupFix> Fixes)
{
    public static SetupFinding Blocked(string area, string message, params SetupFix[] fixes) => new(FindingSeverity.Blocked, area, message, fixes);
    public static SetupFinding Warning(string area, string message, params SetupFix[] fixes) => new(FindingSeverity.Warning, area, message, fixes);
}

public sealed partial class MeanVarianceOptimizer
{
    /// <summary>
    /// The setup check before a run (AMIR-67): every problem at once instead of the first, each with fixes where one can be
    /// computed. Structural rules first (input, weights, holdings, ranges per kind, nested ranges – the run's own pre-checks
    /// use the same rules); then, only when those pass, the turnover bound, whether all limits hold together (naming the
    /// clashing kinds), and the objective: target return ≤ maximum reachable return, volatility limit ≥ minimum-variance
    /// volatility, a portfolio above the risk-free rate for maximum Sharpe. A clash adds the naming solves and the smallest change;
    /// <paramref name="ct"/> stops the check between solves. Nothing is stored.
    /// </summary>
    public IReadOnlyList<SetupFinding> Check(OptimizationInput input, CancellationToken ct = default)
    {
        if (ValidateInput(input) is { } invalid) return [SetupFinding.Blocked("Input", invalid)];
        var (lb, ub) = Bounds(input, []);
        var findings = StructuralFindings(input, lb, ub).ToList();
        var c = input.Constraints;
        if (c.MaxHoldings is not null || c.MinPositionWeight is not null)
            findings.Add(SetupFinding.Warning("Holdings",
                "The holdings count and the minimum position size are applied by a heuristic while solving (remove the smallest position, solve again); they are checked then."));
        if (findings.Any(f => f.Severity == FindingSeverity.Blocked)) return findings;

        var counters = new Counters { Cancel = ct };
        var forcedZero = new HashSet<int>(Enumerable.Range(0, lb.Length).Where(i => ub[i] <= 0));
        if (TurnoverConflict(input, lb, ub, forcedZero) is { } turnover)
        {
            findings.Add(SetupFinding.Blocked("Turnover", turnover));
            return findings;
        }
        var spec = new ProblemSpec(input, lb, ub);
        if (!SolveRows(spec.CovarianceBlock(2.0), Vector<double>.Build.Dense(spec.VariableCount), spec.Rows, counters).IsOptimal)
        {
            // One solve finds the smallest change to every range that makes all limits hold; its groups are the clash. Naming
            // the clashing kinds first (one solve without each kind) took most of the check's time and is kept only as a
            // fallback when no change can be computed.
            var fixes = SmallestChange(input, lb, ub, LimitKinds(c), counters);
            var message = fixes.Count > 0
                ? $"These limits cannot all hold together. The smallest change that makes everything fit: {string.Join("; ", fixes.Select(f => f.Label))}."
                : DiagnoseConflict(input, lb, ub, counters) ?? "The limits cannot all hold together (weight bounds, ranges and turnover limit).";
            findings.Add(SetupFinding.Blocked("Limits", message, [.. fixes]));
            return findings;
        }
        findings.AddRange(ObjectiveFindings(spec, counters));
        return findings;
    }

    /// <summary>
    /// A solve the run needs did not settle (AMIR-67): the run would fail the same way, so the check blocks instead of saying
    /// Ready. Usually many ranges with minimums leave only a thin set of allowed portfolios.
    /// </summary>
    private static SetupFinding NotSettled(string what) => SetupFinding.Blocked("Solver",
        $"The solver could not settle on {what} within its iteration limit, so the run would fail. The ranges leave very little room: widen the highest minimums or remove some ranges, then check again.");

    private IEnumerable<SetupFinding> ObjectiveFindings(ProblemSpec spec, Counters counters)
    {
        var input = spec.Input;
        var c = input.Constraints;
        switch (input.Objective)
        {
            case OptimizationObjective.TargetReturn or OptimizationObjective.MaximumSharpe:
            {
                var max = SolveMaxReturn(spec, counters);
                if (max.Weights is null) { yield return NotSettled("the highest expected return these limits allow"); yield break; }
                var rMax = PortfolioMath.ExpectedReturn(max.Weights, input.ExpectedReturns);
                if (input.Objective == OptimizationObjective.TargetReturn && c.TargetReturn > rMax + 1e-9)
                {
                    var target = Math.Floor(rMax * 1000) / 1000;
                    yield return SetupFinding.Blocked("Objective",
                        $"The target return of {c.TargetReturn:P2} is above the highest expected return these limits allow ({rMax:P2}).",
                        new SetupFix("TargetReturn", null, target, $"Target {target:P1}"));
                }
                if (input.Objective == OptimizationObjective.MaximumSharpe && rMax - input.RiskFreeRate <= 1e-9)
                {
                    var rf = Math.Floor(rMax * 1000) / 1000 - 0.001;
                    yield return SetupFinding.Blocked("Objective",
                        $"No allowed portfolio has an expected return above the risk-free rate of {input.RiskFreeRate:P2} (at most {rMax:P2}), so the maximum Sharpe portfolio is undefined.",
                        new SetupFix("RiskFreeRate", null, rf, $"Risk-free rate {rf:P1}"));
                }
                break;
            }
            case OptimizationObjective.MaximumReturnForRisk:
            {
                var gmv = SolveMinVariance(spec, null, counters);
                if (gmv.Weights is null) { yield return NotSettled("the lowest volatility these limits allow"); yield break; }
                var vMin = PortfolioMath.Volatility(gmv.Weights, input.Covariance);
                if (c.MaxVolatility < vMin - 1e-9)
                {
                    var limit = Math.Ceiling(vMin * 1000) / 1000;
                    yield return SetupFinding.Blocked("Objective",
                        $"The volatility limit of {c.MaxVolatility:P2} is below the lowest volatility these limits allow ({vMin:P2}).",
                        new SetupFix("MaxVolatility", null, limit, $"Volatility limit {limit:P1}"));
                }
                break;
            }
        }
    }

    /// <summary>
    /// Every structural problem, in the order the run checks them: eligible assets, Σ minimum and maximum weights, holdings
    /// capacity, the room of each kind of range (sectors with their caps and minimums first), then nested ranges.
    /// </summary>
    private static IEnumerable<SetupFinding> StructuralFindings(OptimizationInput input, double[] lb, double[] ub)
    {
        var c = input.Constraints;
        var invested = c.InvestedFraction;
        var eligible = Enumerable.Range(0, lb.Length).Count(i => ub[i] > 0);
        if (eligible == 0)
        {
            yield return SetupFinding.Blocked("Weights", "No eligible assets remain after exclusions.");
            yield break;
        }
        if (lb.Sum() is var sumLb && sumLb > invested + 1e-9)
        {
            var fix = Math.Floor(invested / lb.Length * 1000) / 1000;
            yield return SetupFinding.Blocked("Weights", $"The sum of minimum weights ({sumLb:P2}) exceeds the invested fraction ({invested:P2}).",
                new SetupFix("MinWeight", null, fix, $"Min weight {fix:P1}"));
        }
        if (ub.Sum() is var sumUb && sumUb < invested - 1e-9)
        {
            var fix = Math.Min(1, Math.Ceiling(invested / eligible * 1000) / 1000);
            yield return SetupFinding.Blocked("Weights",
                $"The maximum weights of the {eligible} eligible assets add up to {sumUb:P2}, which cannot reach the invested fraction of {invested:P2}. Increase the maximum weight, add assets or raise the cash reserve.",
                new SetupFix("MaxWeight", null, fix, $"Max weight {fix:P1}"));
        }
        if (c.MaxHoldings is { } k)
        {
            var sorted = ub.OrderByDescending(v => v).ToList();
            var topK = sorted.Take(k).Sum();
            if (topK < invested - 1e-9)
            {
                var needed = 1;
                for (var sum = sorted[0]; sum < invested - 1e-9 && needed < sorted.Count; needed++) sum += sorted[needed];
                yield return SetupFinding.Blocked("Weights",
                    $"With at most {k} holdings and the configured maximum weights, at most {topK:P2} can be invested (needs {invested:P2}).",
                    new SetupFix("MaxHoldings", null, needed, $"Max holdings {needed}"));
            }
        }

        // Sector caps (SectorMaxWeights) and sector minimums (group limits of kind "Sector") are checked together, then every
        // other kind. Within one kind the groups are disjoint, so one kind alone is feasible exactly when its room (each
        // group between max(minimum, Σℓ) and min(maximum, Σu), the rest between Σℓ and Σu) contains the invested share.
        var view = SectorView(input);
        var sectors = SectorLimitsOf(c);
        if (sectors.Count > 0 && GroupRoomProblem(view, SectorKind, sectors, lb, ub) is { } sectorProblem)
            yield return SetupFinding.Blocked("Ranges", sectorProblem);
        foreach (var kind in c.GroupLimits.Where(g => !IsSector(g.Kind)).GroupBy(g => g.Kind, StringComparer.OrdinalIgnoreCase))
            if (GroupRoomProblem(input, kind.Key, [.. kind], lb, ub) is { } problem)
                yield return SetupFinding.Blocked("Ranges", problem);
        foreach (var nested in NestedFindings(view, [.. sectors, .. c.GroupLimits.Where(g => !IsSector(g.Kind))], ub))
            yield return nested;
    }

    /// <summary>Sector caps merged with sector minimums as group limits of kind "Sector".</summary>
    private static List<GroupLimit> SectorLimitsOf(PortfolioConstraints c)
    {
        var minimums = c.GroupLimits.Where(g => IsSector(g.Kind)).ToDictionary(g => g.Group, g => g, StringComparer.OrdinalIgnoreCase);
        return c.SectorMaxWeights.Keys.Concat(minimums.Keys).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(s => new GroupLimit(SectorKind, s,
                Math.Min(c.SectorMaxWeights.TryGetValue(s, out var cap) ? cap : 1, minimums.GetValueOrDefault(s)?.MaxWeight ?? 1),
                minimums.GetValueOrDefault(s)?.MinWeight ?? 0))
            .ToList();
    }

    private static OptimizationInput SectorView(OptimizationInput input) => input with
    {
        Constraints = input.Constraints with
        {
            Groups = new Dictionary<string, IReadOnlyDictionary<string, string>>(input.Constraints.Groups, StringComparer.OrdinalIgnoreCase)
            {
                [SectorKind] = input.Constraints.Sectors,
            },
        },
    };

    /// <summary>
    /// Ranges of different kinds that cannot hold together because one group lies inside another (AMIR-67): when every
    /// eligible stock of the groups A₁…Aₘ of one kind is also in group B of another kind, Σ minimum(Aⱼ) ≤ maximum(B) must
    /// hold (US ≥ 38 % inside USD ≤ 29 %; Germany ≥ 20 % + France ≥ 15 % inside EUR ≤ 30 %). A necessary condition, so it
    /// never rejects a feasible setup; clashes it cannot see are left to the solver.
    /// </summary>
    private static IEnumerable<SetupFinding> NestedFindings(OptimizationInput input, IReadOnlyList<GroupLimit> limits, double[] ub)
    {
        var c = input.Constraints;
        var n = input.Symbols.Count;
        var members = limits.ToDictionary(l => l, l => Enumerable.Range(0, n).Where(i => ub[i] > 0 && c.InGroup(l, input.Symbols[i])).ToHashSet());
        foreach (var outer in limits.Where(l => l.MaxWeight < 1))
        {
            var inside = limits.Where(a => !string.Equals(a.Kind, outer.Kind, StringComparison.OrdinalIgnoreCase) && a.HasMinimum
                                           && members[a].Count > 0 && members[a].IsSubsetOf(members[outer]))
                .GroupBy(a => a.Kind, StringComparer.OrdinalIgnoreCase);
            foreach (var kind in inside)
            {
                var groups = kind.ToList();
                var need = groups.Sum(a => a.MinWeight);
                if (need <= outer.MaxWeight + 1e-9) continue;
                var raise = Math.Min(1, Math.Ceiling(need * 1000) / 1000);
                var fixes = new List<SetupFix> { new($"Max:{outer.Kind}", outer.Group, raise, $"{Name(outer)} at most {raise:P0}") };
                string message;
                if (groups.Count == 1)
                {
                    var a = groups[0];
                    fixes.Insert(0, new SetupFix($"Min:{a.Kind}", a.Group, outer.MaxWeight, $"{Name(a)} at least {outer.MaxWeight:P0}"));
                    message = $"{Capital(Name(a))} needs at least {a.MinWeight:P0}, but all its stocks are also in {Name(outer)}, which is limited to at most {outer.MaxWeight:P0}.";
                }
                else
                    message = $"The minimums of {string.Join(", ", groups.Select(Name))} add up to {need:P0}, but all their stocks are in {Name(outer)}, which is limited to at most {outer.MaxWeight:P0}.";
                yield return SetupFinding.Blocked("Ranges", message, [.. fixes]);
            }
        }
    }

    /// <summary>
    /// The smallest change to the ranges of the clashing <paramref name="kinds"/> that makes every limit hold (AMIR-67): one
    /// linear program over the weights and a slack per range end, min Σ slack subject to every other limit and each range
    /// widened by its slacks (a tiny ε‖x‖² keeps the QP strictly convex). Changed ends are rounded outward to whole percent
    /// and the result is verified with one feasibility solve (widened by one more point if needed); otherwise no fixes.
    /// </summary>
    private List<SetupFix> SmallestChange(OptimizationInput input, double[] lb, double[] ub, IReadOnlyCollection<string> kinds, Counters counters)
    {
        var c = input.Constraints;
        bool Relaxed(string kind) => kinds.Contains(kind, StringComparer.OrdinalIgnoreCase);
        var limits = new List<GroupLimit>();
        if (kinds.Any(IsSector)) limits.AddRange(SectorLimitsOf(c));
        limits.AddRange(c.GroupLimits.Where(g => !IsSector(g.Kind) && Relaxed(g.Kind)));
        limits.RemoveAll(l => !l.HasMinimum && l.MaxWeight >= 1);
        if (limits.Count == 0) return [];

        // Every limit that is not relaxed stays as it is; the sector caps go with the sector kind.
        var view = SectorView(input);
        var keep = c with
        {
            GroupLimits = [.. c.GroupLimits.Where(g => !Relaxed(g.Kind))],
            SectorMaxWeights = kinds.Any(IsSector) ? new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase) : c.SectorMaxWeights,
            Groups = view.Constraints.Groups,
        };
        var spec = new ProblemSpec(input with { Constraints = keep }, lb, ub);
        var v0 = spec.VariableCount;
        var nv = v0 + 2 * limits.Count;
        double[] Pad(double[] a) { var r = new double[nv]; Array.Copy(a, r, a.Length); return r; }
        var rows = spec.Rows.Select(r => r with { Coefficients = Pad(r.Coefficients) }).ToList();
        for (var k = 0; k < limits.Count; k++)
        {
            var l = limits[k];
            var members = new double[nv];
            for (var i = 0; i < input.Symbols.Count; i++)
                if (keep.InGroup(l, input.Symbols[i])) members[i] = 1;
            if (l.HasMinimum)
            {
                var a = (double[])members.Clone(); a[v0 + 2 * k] = 1; // Σw + s⁻ ≥ minimum
                rows.Add(new Row(a, l.MinWeight, double.PositiveInfinity, $"{l.Label} minimum"));
            }
            if (l.MaxWeight < 1)
            {
                var a = (double[])members.Clone(); a[v0 + 2 * k + 1] = -1; // Σw − s⁺ ≤ maximum
                rows.Add(new Row(a, double.NegativeInfinity, l.MaxWeight, $"{l.Label} maximum"));
            }
            var lo = new double[nv]; lo[v0 + 2 * k] = 1;
            rows.Add(new Row(lo, 0, l.MinWeight, "slack"));
            var hi = new double[nv]; hi[v0 + 2 * k + 1] = 1;
            rows.Add(new Row(hi, 0, 1 - l.MaxWeight, "slack"));
        }
        var p = Matrix<double>.Build.DenseIdentity(nv) * 1e-6;
        var q = Vector<double>.Build.Dense(nv, j => j >= v0 ? 1 : 0);
        // Rounded to whole percent and verified below, so 1e-6 is plenty (1e-9 took 16,000 iterations on the owner's setup).
        var sol = SolveRows(p, q, rows, counters, QpSettings.Default with { EpsAbs = 1e-6, EpsRel = 1e-6 });
        if (!sol.IsOptimal) return [];

        var changed = new List<(GroupLimit Limit, double Min, double Max)>();
        for (var k = 0; k < limits.Count; k++)
        {
            var (down, up) = (sol.X[v0 + 2 * k], sol.X[v0 + 2 * k + 1]);
            if (down <= 1e-4 && up <= 1e-4) continue;
            var l = limits[k];
            changed.Add((l, down > 1e-4 ? Math.Max(0, Math.Floor((l.MinWeight - down) * 100 + 1e-6) / 100) : l.MinWeight,
                up > 1e-4 ? Math.Min(1, Math.Ceiling((l.MaxWeight + up) * 100 - 1e-6) / 100) : l.MaxWeight));
        }
        if (changed.Count == 0) return [];

        bool Fits(IReadOnlyList<(GroupLimit Limit, double Min, double Max)> change)
        {
            var relaxed = limits.Select(l => change.FirstOrDefault(x => x.Limit == l) is { Limit: not null } x ? l with { MinWeight = x.Min, MaxWeight = x.Max } : l);
            var check = new ProblemSpec(input with { Constraints = keep with { GroupLimits = [.. keep.GroupLimits, .. relaxed] } }, lb, ub);
            return SolveRows(check.CovarianceBlock(2.0), Vector<double>.Build.Dense(check.VariableCount), check.Rows, counters).IsOptimal;
        }
        if (!Fits(changed))
        {
            // Rounding to whole percent is outward, so this only absorbs solver inaccuracy: one more point per changed end.
            changed = [.. changed.Select(x => (x.Limit,
                x.Min < x.Limit.MinWeight ? Math.Max(0, x.Min - 0.01) : x.Min,
                x.Max > x.Limit.MaxWeight ? Math.Min(1, x.Max + 0.01) : x.Max))];
            if (!Fits(changed)) return [];
        }

        var fixes = new List<SetupFix>();
        foreach (var (l, min, max) in changed)
        {
            if (min < l.MinWeight)
                fixes.Add(new SetupFix($"Min:{l.Kind}", l.Group, min, min <= 0 ? $"{Name(l)} without a minimum" : $"{Name(l)} at least {min:P0}"));
            if (max > l.MaxWeight)
                fixes.Add(new SetupFix($"Max:{l.Kind}", l.Group, max, max >= 1 ? $"{Name(l)} without a maximum" : $"{Name(l)} at most {max:P0}"));
        }
        return fixes;
    }

    /// <summary>Every kind with ranges: sectors (caps or minimums), markets, currencies, label dimensions.</summary>
    private static List<string> LimitKinds(PortfolioConstraints c)
    {
        var kinds = c.GroupLimits.Select(g => g.Kind).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (c.SectorMaxWeights.Count > 0 && !kinds.Any(IsSector)) kinds.Add(SectorKind);
        return kinds;
    }

    private static string Name(GroupLimit g) => $"{LimitNoun(g.Kind)} {g.Group}";
    private static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
