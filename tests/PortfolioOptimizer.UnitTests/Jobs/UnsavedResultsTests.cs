using PortfolioOptimizer.Application.Common;

namespace PortfolioOptimizer.UnitTests.Jobs;

/// <summary>The in-memory store of unsaved optimization results (D-80): owner-scoped, expiring, bounded, children go with their parent.</summary>
public sealed class UnsavedResultsTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static readonly Guid Alice = Guid.NewGuid(), Bob = Guid.NewGuid(), Portfolio = Guid.NewGuid();

    private static UnsavedResult Entry(UnsavedResults store, Guid owner, Guid? parent = null) =>
        new() { Id = Guid.NewGuid(), OwnerId = owner, PortfolioId = Portfolio, Entity = new object(), ParentId = parent, ExpiresAtUtc = store.NewExpiry() };

    [Fact]
    public void AnEntry_IsOnlyVisibleToItsOwner()
    {
        var store = new UnsavedResults(new Clock());
        var e = Entry(store, Alice);
        store.Put(e);
        Assert.Same(e, store.Get(e.Id, Alice));
        Assert.Null(store.Get(e.Id, Bob));
        Assert.Single(store.OfOwner(Alice));
        Assert.Empty(store.OfOwner(Bob));
    }

    [Fact]
    public void Entries_ExpireAfterTheirLifetime()
    {
        var clock = new Clock();
        var store = new UnsavedResults(clock);
        var e = Entry(store, Alice);
        store.Put(e);
        clock.Now += UnsavedResults.Lifetime - TimeSpan.FromMinutes(1);
        Assert.NotNull(store.Get(e.Id, Alice));
        clock.Now += TimeSpan.FromMinutes(2);
        Assert.Null(store.Get(e.Id, Alice));
        Assert.False(store.Contains(e.Id));
    }

    [Fact]
    public void Removing_AnOptimization_RemovesItsBacktests()
    {
        var store = new UnsavedResults(new Clock());
        var parent = Entry(store, Alice);
        store.Put(parent);
        var child = Entry(store, Alice, parent.Id);
        store.Put(child);
        Assert.Equal([child.Id], store.ChildrenOf(parent.Id).Select(c => c.Id));
        store.Remove(parent.Id);
        Assert.False(store.Contains(child.Id));
    }

    [Fact]
    public void EachOwner_KeepsAtMostTheCap_OldestGoFirst()
    {
        var clock = new Clock();
        var store = new UnsavedResults(clock);
        var first = Entry(store, Alice);
        store.Put(first);
        for (var i = 0; i < UnsavedResults.MaxPerOwner; i++)
        {
            clock.Now += TimeSpan.FromSeconds(1);
            store.Put(Entry(store, Alice));
        }
        Assert.Null(store.Get(first.Id, Alice));
        Assert.Equal(UnsavedResults.MaxPerOwner, store.OfOwner(Alice).Count);
        store.Put(Entry(store, Bob));
        Assert.Single(store.OfOwner(Bob));
    }
}
