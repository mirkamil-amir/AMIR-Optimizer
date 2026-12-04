using System.Collections.Concurrent;

namespace PortfolioOptimizer.Application.Common;

/// <summary>
/// An optimization result (or a backtest of one) that the user has not saved yet (D-80). It exists only in this process's
/// memory – no database row, no model file – until <c>Save</c> writes it; it is dropped after <see cref="UnsavedResults.Lifetime"/>
/// or when the API restarts.
/// </summary>
public sealed class UnsavedResult
{
    public required Guid Id { get; init; }
    public required Guid OwnerId { get; init; }
    public required Guid PortfolioId { get; init; }
    /// <summary>The detached entity (<c>OptimizationRun</c>, <c>MlExperiment</c> or <c>BacktestRun</c>); never attached to a DbContext before Save.</summary>
    public required object Entity { get; init; }
    /// <summary>The optimization a backtest belongs to: saved together with it.</summary>
    public Guid? ParentId { get; init; }
    /// <summary>Math: make the run's settings the portfolio's defaults when it is saved.</summary>
    public bool PersistSettings { get; init; }
    /// <summary>ML: the prediction set, kept with the experiment until Save.</summary>
    public object? PredictionSet { get; set; }
    /// <summary>ML: serialized model artifacts per model version, written to the artifact store only on Save.</summary>
    public ConcurrentDictionary<Guid, byte[]> Artifacts { get; } = new();
    public DateTime ExpiresAtUtc { get; init; }

    public T As<T>() where T : class => (T)Entity;
}

/// <summary>
/// Process-wide store of <see cref="UnsavedResult"/>s (singleton). Entries are owner-scoped on every read, expire after
/// <see cref="Lifetime"/> and are capped per owner (the oldest goes first), so memory stays bounded.
/// </summary>
public sealed class UnsavedResults(TimeProvider clock)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);
    public const int MaxPerOwner = 40;

    private readonly ConcurrentDictionary<Guid, UnsavedResult> _items = new();

    public DateTime NewExpiry() => clock.GetUtcNow().UtcDateTime + Lifetime;

    public void Put(UnsavedResult result)
    {
        Sweep();
        _items[result.Id] = result;
        var mine = _items.Values.Where(r => r.OwnerId == result.OwnerId && r.ParentId is null).OrderBy(r => r.ExpiresAtUtc).ToList();
        foreach (var old in mine.Take(Math.Max(0, mine.Count - MaxPerOwner))) Remove(old.Id);
    }

    /// <summary>An entry of <paramref name="ownerId"/>; another user's id or an expired entry → null.</summary>
    public UnsavedResult? Get(Guid id, Guid ownerId)
    {
        Sweep();
        return _items.TryGetValue(id, out var r) && r.OwnerId == ownerId ? r : null;
    }

    /// <summary>For the background worker, which acts for the stored owner.</summary>
    public UnsavedResult? Find(Guid id)
    {
        Sweep();
        return _items.TryGetValue(id, out var r) ? r : null;
    }

    public bool Contains(Guid id) => Find(id) is not null;

    public IReadOnlyList<UnsavedResult> ChildrenOf(Guid parentId) => _items.Values.Where(r => r.ParentId == parentId).ToList();

    public IReadOnlyList<UnsavedResult> OfOwner(Guid ownerId)
    {
        Sweep();
        return _items.Values.Where(r => r.OwnerId == ownerId).ToList();
    }

    /// <summary>The unsaved optimizations (not their backtests) of one portfolio; the caller has checked that it owns the portfolio.</summary>
    public IReadOnlyList<object> OfPortfolio(Guid portfolioId)
    {
        Sweep();
        return _items.Values.Where(r => r.PortfolioId == portfolioId && r.ParentId is null).Select(r => r.Entity).ToList();
    }

    /// <summary>Removes the entry and everything that belongs to it.</summary>
    public void Remove(Guid id)
    {
        _items.TryRemove(id, out _);
        foreach (var child in ChildrenOf(id)) _items.TryRemove(child.Id, out _);
    }

    private void Sweep()
    {
        var now = clock.GetUtcNow().UtcDateTime;
        foreach (var r in _items.Values.Where(r => r.ExpiresAtUtc <= now).ToList()) _items.TryRemove(r.Id, out _);
    }
}
