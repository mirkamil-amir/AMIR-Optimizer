using System.Diagnostics;
using System.Globalization;

namespace PortfolioOptimizer.Application.Common;

/// <summary>
/// Wall-clock time of the consecutive phases of one operation (e.g. an optimization: prices, estimate, solve, frontier,
/// storage), for a single log line that says where the time went (docs/performance.md). Not thread-safe.
/// </summary>
public sealed class PhaseTimer
{
    private readonly Stopwatch _lap = Stopwatch.StartNew();
    private readonly List<(string Name, double Ms)> _phases = [];

    public IReadOnlyList<(string Name, double Ms)> Phases => _phases;

    /// <summary>Ends the current phase under <paramref name="name"/> and starts the next.</summary>
    public void Mark(string name)
    {
        _phases.Add((name, _lap.Elapsed.TotalMilliseconds));
        _lap.Restart();
    }

    public override string ToString() =>
        string.Join(", ", _phases.Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.Name} {p.Ms:0} ms")));
}
