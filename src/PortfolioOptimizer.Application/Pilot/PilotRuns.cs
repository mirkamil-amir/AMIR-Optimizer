using System.Collections.Concurrent;

namespace PortfolioOptimizer.Application.Pilot;

/// <summary>One step of an answer in progress, as the panel shows it ("Asking the model", "Run a Math Optimization").</summary>
public sealed record PilotStep(string Label, DateTime StartedAtUtc);

/// <summary>
/// The answers Matrix Pilot is writing right now (AMIR-77), one per user: a second message waits for the first, the panel
/// reads the steps while it waits, and the owner can stop it. In memory of this API instance (one instance, see
/// docs/limitations.md); the stored entries stay the record.
/// </summary>
public sealed class PilotRuns
{
    private readonly ConcurrentDictionary<Guid, Run> _runs = new();

    public sealed class Run : IDisposable
    {
        private readonly PilotRuns _owner;
        private readonly Lock _gate = new();
        private readonly List<PilotStep> _steps = [];

        internal Run(PilotRuns owner, Guid userId, DateTime startedAtUtc)
        {
            _owner = owner;
            UserId = userId;
            StartedAtUtc = startedAtUtc;
        }

        public Guid UserId { get; }
        public Guid ConversationId { get; set; }
        public DateTime StartedAtUtc { get; }
        public CancellationTokenSource Stop { get; } = new();
        public bool StopRequested => Stop.IsCancellationRequested;

        public void Step(string label, DateTime nowUtc) { lock (_gate) _steps.Add(new PilotStep(label, nowUtc)); }

        public IReadOnlyList<PilotStep> Steps { get { lock (_gate) return [.. _steps]; } }

        public void Dispose()
        {
            _owner._runs.TryRemove(new KeyValuePair<Guid, Run>(UserId, this));
            Stop.Dispose();
        }
    }

    /// <summary>Registers the user's answer; null when one is already running.</summary>
    public Run? TryStart(Guid userId, DateTime nowUtc)
    {
        var run = new Run(this, userId, nowUtc);
        return _runs.TryAdd(userId, run) ? run : null;
    }

    public Run? Current(Guid userId) => _runs.TryGetValue(userId, out var r) ? r : null;

    /// <summary>Asks the user's running answer to stop; false when none is running.</summary>
    public bool RequestStop(Guid userId)
    {
        if (!_runs.TryGetValue(userId, out var r)) return false;
        try { r.Stop.Cancel(); } catch (ObjectDisposedException) { return false; }
        return true;
    }
}
