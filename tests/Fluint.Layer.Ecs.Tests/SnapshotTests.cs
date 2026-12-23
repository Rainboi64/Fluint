using System;
using System.Linq;
using Fluint.Layer.Ecs;
using Xunit;

namespace Fluint.Layer.Ecs.Tests;

public class SnapshotTests
{
    private static Registry BuildSample(ulong peerId)
    {
        var registry = new Registry(peerId);
        var door = registry.Create();
        registry.Add(door, new Position(1, 2));
        registry.Add(door, new Name("door"));
        registry.Add<Hidden>(door);

        var lamp = registry.Create();
        registry.Add(lamp, new Position(3, 4));
        registry.Add(lamp, new Health(50));

        registry.Create(); // an entity with no components at all

        return registry;
    }

    [Fact]
    public void Snapshot_ListsEverySharedEntityAndNamedComponent_AsStableIdTypeNameValue()
    {
        var snapshot = BuildSample(peerId: 1).TakeSnapshot();

        Assert.Equal(new StableId[] { new(1, 1), new(1, 2), new(1, 3) }, snapshot.Entities);
        Assert.Equal(new[]
        {
            new ComponentRecord(new StableId(1, 1), "test.hidden", new Hidden()),
            new ComponentRecord(new StableId(1, 1), "test.name", new Name("door")),
            new ComponentRecord(new StableId(1, 1), "test.position", new Position(1, 2)),
            new ComponentRecord(new StableId(1, 2), "test.health", new Health(50)),
            new ComponentRecord(new StableId(1, 2), "test.position", new Position(3, 4))
        }, snapshot.Components);
    }

    [Fact]
    public void RoundTrip_RebuildsARegistryWithTheSameContent()
    {
        var original = BuildSample(peerId: 1);
        var snapshot = original.TakeSnapshot();

        var rebuilt = Registry.FromSnapshot(snapshot, peerId: 2);

        TestHelpers.AssertSameContent(snapshot, rebuilt.TakeSnapshot());
        Assert.Equal(3, rebuilt.EntityCount);

        // Reachable through stable ids, with real typed components behind them.
        Assert.True(rebuilt.TryGetEntity(new StableId(1, 1), out var door));
        Assert.Equal("door", rebuilt.Get<Name>(door).Value);
        Assert.True(rebuilt.Has<Hidden>(door));
        Assert.True(rebuilt.TryGetEntity(new StableId(1, 3), out var empty));
        Assert.True(rebuilt.IsAlive(empty));

        // New entities in the rebuilt registry use its own peer id, so they cannot clash with loaded ones.
        Assert.Equal(new StableId(2, 1), rebuilt.GetStableId(rebuilt.Create()));
    }

    [Fact]
    public void RoundTrip_WithTheSamePeerId_ContinuesTheCounterAfterTheLoadedIds()
    {
        var snapshot = BuildSample(peerId: 1).TakeSnapshot();

        var rebuilt = Registry.FromSnapshot(snapshot, peerId: 1);

        Assert.Equal(new StableId(1, 4), rebuilt.GetStableId(rebuilt.Create()));
    }

    [Fact]
    public void Snapshot_LeavesOutLocalEntitiesAndUnnamedComponents()
    {
        var registry = BuildSample(peerId: 1);
        var before = registry.TakeSnapshot();

        var gizmo = registry.CreateLocal();
        registry.Add(gizmo, new Position(9, 9)); // named component, but on a local entity
        registry.TryGetEntity(new StableId(1, 2), out var lamp);
        registry.Add(lamp, new Scratch(7));               // unnamed component on a shared entity
        registry.Add(lamp, new MeshHandle(new object())); // runtime-only reference to an object held elsewhere

        TestHelpers.AssertSameContent(before, registry.TakeSnapshot());

        var rebuilt = Registry.FromSnapshot(registry.TakeSnapshot());
        Assert.Equal(3, rebuilt.EntityCount);
        Assert.Equal(0, rebuilt.Pool<Scratch>().Count);
    }

    [Fact]
    public void Snapshot_IsCanonical_TheSameContentBuiltInAnotherOrderGivesTheSameSnapshot()
    {
        var first = new Registry(peerId: 1);
        var second = new Registry(peerId: 2);
        var ids = new StableId[] { new(7, 3), new(7, 1), new(5, 9), new(7, 2) };

        foreach (var id in ids)
        {
            var entity = first.Create(id);
            first.Add(entity, new Position(id.Sequence, 0));
            first.Add(entity, new Health((int)id.Sequence));
        }

        // Other entity order, other component order, plus churn that scrambles slots and dense arrays.
        var filler = second.Create();
        foreach (var id in Enumerable.Reverse(ids))
        {
            var entity = second.Create(id);
            second.Add(entity, new Health((int)id.Sequence));
            second.Add(entity, new Position(id.Sequence, 0));
        }

        second.Destroy(filler);
        second.TryGetEntity(ids[0], out var moved);
        second.Remove<Position>(moved);
        second.Add(moved, new Position(ids[0].Sequence, 0));

        TestHelpers.AssertSameContent(first.TakeSnapshot(), second.TakeSnapshot());
    }

    [Fact]
    public void Snapshot_IsACopy_LaterEditsDoNotReachIt()
    {
        var registry = BuildSample(peerId: 1);
        var snapshot = registry.TakeSnapshot();
        registry.TryGetEntity(new StableId(1, 2), out var lamp);

        registry.Get<Health>(lamp).Value = 0; // even an invisible ref write
        registry.Destroy(lamp);
        registry.Create();

        Assert.Equal(3, snapshot.Entities.Count);
        Assert.Contains(new ComponentRecord(new StableId(1, 2), "test.health", new Health(50)), snapshot.Components);
    }

    [Fact]
    public void Load_AddsToAnExistingRegistry_AndRaisesTheNormalSignals()
    {
        var snapshot = BuildSample(peerId: 1).TakeSnapshot();
        var target = new Registry(peerId: 2);
        var existing = target.Create();
        var created = 0;
        var added = 0;
        target.EntityCreated += _ => created++;
        target.Pool<Position>().Added += (Entity _, in Position _) => added++;

        target.Load(snapshot);

        Assert.Equal(4, target.EntityCount);
        Assert.True(target.IsAlive(existing));
        Assert.Equal(3, created);
        Assert.Equal(2, added);
    }

    [Fact]
    public void Load_OfABadSnapshot_ChangesNothing()
    {
        var good = BuildSample(peerId: 1).TakeSnapshot();

        // Unknown component type.
        var unknown = new RegistrySnapshot(good.Entities,
            good.Components.Append(new ComponentRecord(new StableId(1, 3), "not.loaded", new Health(1))).ToList());
        var target = new Registry(peerId: 2);
        var exception = Assert.Throws<InvalidOperationException>(() => target.Load(unknown));
        Assert.Contains("not.loaded", exception.Message);
        Assert.Equal(0, target.EntityCount);

        // A value of the wrong type for its name.
        var mistyped = new RegistrySnapshot(good.Entities,
            good.Components.Append(new ComponentRecord(new StableId(1, 3), "test.health", new Position(1, 1))).ToList());
        Assert.Throws<InvalidOperationException>(() => target.Load(mistyped));
        Assert.Equal(0, target.EntityCount);

        // An entity that is already present.
        target.Create(new StableId(1, 2));
        Assert.Throws<InvalidOperationException>(() => target.Load(good));
        Assert.Equal(1, target.EntityCount);
        Assert.Equal(0, target.Pool<Position>().Count);
    }

    [Fact]
    public void GetComponents_IsTheEntitysPartOfASnapshot()
    {
        var registry = new Registry();
        var entity = registry.Create();
        registry.Set(entity, new Position(1, 2));
        registry.Set(entity, new Name("a"));
        registry.Set(entity, new Scratch(3)); // Has no name, so it is not part of the document.
        registry.Set(registry.Create(), new Health(5));
        var id = registry.GetStableId(entity);

        Assert.Equal(
            [new ComponentRecord(id, "test.name", new Name("a")), new ComponentRecord(id, "test.position", new Position(1, 2))],
            registry.GetComponents(entity));
        registry.Destroy(entity);
        Assert.Empty(registry.GetComponents(entity));
    }
}
