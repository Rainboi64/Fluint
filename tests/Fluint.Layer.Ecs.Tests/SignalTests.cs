using System;
using System.Collections.Generic;
using Fluint.Layer.Ecs;
using Xunit;

namespace Fluint.Layer.Ecs.Tests;

public class SignalTests
{
    [Fact]
    public void Added_IsRaisedAfterTheComponentIsStored_WithItsValue()
    {
        var registry = new Registry();
        var entity = registry.Create();
        var log = new List<string>();
        registry.Pool<Position>().Added += (Entity e, in Position value) =>
        {
            Assert.True(registry.Has<Position>(e)); // already there when the handler runs
            Assert.Equal(value, registry.Get<Position>(e));
            log.Add($"added {value.X},{value.Y}");
        };

        registry.Add(entity, new Position(1, 2));

        Assert.Equal(new[] { "added 1,2" }, log);
    }

    [Fact]
    public void Set_RaisesAddedTheFirstTime_ThenChangedWithOldAndNewValue()
    {
        var registry = new Registry();
        var entity = registry.Create();
        var log = new List<string>();
        var pool = registry.Pool<Health>();
        pool.Added += (Entity _, in Health value) => log.Add($"added {value.Value}");
        pool.Changed += (Entity e, in Health oldValue, in Health newValue) =>
        {
            Assert.Equal(newValue, registry.Get<Health>(e));
            log.Add($"changed {oldValue.Value}->{newValue.Value}");
        };

        registry.Set(entity, new Health(1));
        registry.Set(entity, new Health(2));
        registry.Patch<Health>(entity, (ref Health health) => health.Value *= 10);

        Assert.Equal(new[] { "added 1", "changed 1->2", "changed 2->20" }, log);
    }

    [Fact]
    public void WritingThroughARef_RaisesNothing_UntilMarkChangedAnnouncesIt()
    {
        var registry = new Registry();
        var entity = registry.Create();
        registry.Add(entity, new Position(0, 0));
        var log = new List<string>();
        registry.Pool<Position>().Changed += (Entity _, in Position oldValue, in Position newValue) =>
            log.Add($"{oldValue.X}->{newValue.X}");
        using var recorder = new ChangeRecorder(registry);

        // A drag: many invisible writes...
        var before = registry.Get<Position>(entity);
        for (var frame = 1; frame <= 60; frame++)
        {
            registry.Get<Position>(entity).X = frame;
        }

        Assert.Empty(log);
        Assert.Empty(recorder.Changes);
        Assert.Equal(60, registry.Get<Position>(entity).X); // the data did change

        // ...then one visible change for the whole drag.
        registry.MarkChanged(entity, before);

        Assert.Equal(new[] { "0->60" }, log);
        var change = Assert.Single(recorder.Changes);
        Assert.Equal(new Position(0, 0), change.OldValue);
        Assert.Equal(new Position(60, 0), change.NewValue);
    }

    [Fact]
    public void Removed_IsRaisedAfterRemoval_WithTheOldValue()
    {
        var registry = new Registry();
        var entity = registry.Create();
        registry.Add(entity, new Name("door"));
        var log = new List<string>();
        registry.Pool<Name>().Removed += (Entity e, in Name oldValue) =>
        {
            Assert.False(registry.Has<Name>(e));
            Assert.True(registry.IsAlive(e));
            log.Add($"removed {oldValue.Value}");
        };

        registry.Remove<Name>(entity);
        registry.Remove<Name>(entity); // nothing to remove: no signal

        Assert.Equal(new[] { "removed door" }, log);
    }

    [Fact]
    public void Destroy_RaisesRemovedForEachComponent_ThenEntityDestroyed()
    {
        var registry = new Registry(peerId: 7);
        var log = new List<string>();
        registry.EntityCreated += e => log.Add($"created {registry.GetStableId(e)}");
        registry.Pool<Position>().Removed += (Entity e, in Position _) =>
        {
            // While components are being removed, the entity is still alive and still has its stable id.
            Assert.True(registry.IsAlive(e));
            log.Add($"removed position of {registry.GetStableId(e)}");
        };
        registry.Pool<Scratch>().Removed += (Entity _, in Scratch _) => log.Add("removed scratch");
        registry.EntityDestroyed += (e, id) =>
        {
            Assert.False(registry.IsAlive(e));
            Assert.False(registry.TryGetEntity(id, out _));
            log.Add($"destroyed {id}");
        };

        var entity = registry.Create();
        registry.Add(entity, new Position(1, 1));
        registry.Add(entity, new Scratch(1));
        registry.Destroy(entity);

        Assert.Equal(new[] { "created 7-1", "removed position of 7-1", "removed scratch", "destroyed 7-1" }, log);
    }

    [Fact]
    public void EntityDestroyed_ReportsNoStableId_ForLocalEntities()
    {
        var registry = new Registry();
        var ids = new List<StableId>();
        registry.EntityDestroyed += (_, id) => ids.Add(id);

        registry.Destroy(registry.CreateLocal());

        Assert.Equal(new[] { StableId.None }, ids);
    }

    [Fact]
    public void ChangeRecords_CarryStableIdTypeNameAndBothValues()
    {
        var registry = new Registry(peerId: 3);
        using var recorder = new ChangeRecorder(registry);

        var entity = registry.Create();
        registry.Add(entity, new Health(1));
        registry.Set(entity, new Health(2));
        registry.Remove<Health>(entity);
        registry.Destroy(entity);

        var id = new StableId(3, 1);
        Assert.Equal(new[]
        {
            Change.EntityCreated(id),
            Change.ComponentAdded(id, "test.health", new Health(1)),
            Change.ComponentChanged(id, "test.health", new Health(1), new Health(2)),
            Change.ComponentRemoved(id, "test.health", new Health(2)),
            Change.EntityDestroyed(id)
        }, recorder.Changes);
    }

    [Fact]
    public void Destroy_RecordsTheRemovedValues_BeforeTheDestroy_SoThatItCanBeUndone()
    {
        var registry = new Registry(peerId: 3);
        var entity = registry.Create();
        registry.Add(entity, new Health(5));
        registry.Add(entity, new Name("lamp"));
        using var recorder = new ChangeRecorder(registry);

        registry.Destroy(entity);

        var id = new StableId(3, 1);
        Assert.Equal(3, recorder.Changes.Count);
        Assert.Contains(Change.ComponentRemoved(id, "test.health", new Health(5)), recorder.Changes);
        Assert.Contains(Change.ComponentRemoved(id, "test.name", new Name("lamp")), recorder.Changes);
        Assert.Equal(Change.EntityDestroyed(id), recorder.Changes[2]);
    }

    [Fact]
    public void LocalEntities_AndUnnamedComponents_ProduceNoChangeRecords_ButStillRaiseTypedSignals()
    {
        var registry = new Registry();
        using var recorder = new ChangeRecorder(registry);
        var typedSignals = 0;
        registry.Pool<Health>().Added += (Entity _, in Health _) => typedSignals++;
        registry.Pool<Scratch>().Added += (Entity _, in Scratch _) => typedSignals++;

        var local = registry.CreateLocal();
        registry.Add(local, new Health(1));  // named component, local entity
        var shared = registry.Create();
        recorder.Clear();
        registry.Add(shared, new Scratch(1)); // unnamed component, shared entity
        registry.Set(shared, new Scratch(2));
        registry.Remove<Scratch>(shared);
        registry.Destroy(local);

        Assert.Empty(recorder.Changes);
        Assert.Equal(2, typedSignals);
    }

    [Fact]
    public void ChangeRecord_ComesBeforeTheTypedSignal_SoChangesMadeByHandlersAreRecordedAfterTheirCause()
    {
        var registry = new Registry(peerId: 1);
        using var recorder = new ChangeRecorder(registry);

        // A reactive rule: whenever something is hidden, it also loses its velocity.
        registry.Pool<Hidden>().Added += (Entity e, in Hidden _) => registry.Remove<Velocity>(e);

        var entity = registry.Create();
        registry.Add(entity, new Velocity(1, 1));
        recorder.Clear();
        registry.Add<Hidden>(entity);

        Assert.Equal(2, recorder.Changes.Count);
        Assert.Equal(ChangeKind.ComponentAdded, recorder.Changes[0].Kind);
        Assert.Equal("test.hidden", recorder.Changes[0].TypeName);
        Assert.Equal(ChangeKind.ComponentRemoved, recorder.Changes[1].Kind);
        Assert.Equal("test.velocity", recorder.Changes[1].TypeName);
    }

    [Fact]
    public void ADyingEntity_CannotGainComponents_AndCannotBeDestroyedTwice()
    {
        var registry = new Registry();
        var entity = registry.Create();
        registry.Add(entity, new Position(1, 1));
        registry.Add(entity, new Health(1));
        var nestedDestroy = true;
        Exception? refused = null;
        registry.Pool<Health>().Removed += (Entity e, in Health _) =>
        {
            nestedDestroy = registry.Destroy(e);
            refused = Record.Exception(() => registry.Add(e, new Velocity(1, 1)));
        };

        Assert.True(registry.Destroy(entity));

        Assert.False(nestedDestroy);
        Assert.IsType<InvalidOperationException>(refused);
        Assert.Equal(0, registry.EntityCount);
        Assert.Equal(0, registry.Pool<Velocity>().Count); // nothing left behind on a dead entity
        Assert.Equal(0, registry.Pool<Position>().Count);
    }

    [Fact]
    public void ClearingTheRegistryFromAHandler_Finishes()
    {
        var registry = new Registry();
        for (var i = 0; i < 5; i++)
        {
            registry.Add(registry.Create(), new Health(i));
        }

        var clearing = false;
        registry.Pool<Health>().Removed += (Entity _, in Health _) =>
        {
            if (!clearing)
            {
                clearing = true;
                registry.Clear(); // runs while the first entity is still half destroyed
            }
        };

        registry.Clear();

        Assert.Equal(0, registry.EntityCount);
        Assert.Equal(0, registry.Pool<Health>().Count);
    }

    [Fact]
    public void ADisposedRecorder_StopsListening()
    {
        var registry = new Registry();
        var recorder = new ChangeRecorder(registry);
        registry.Create();
        recorder.Dispose();
        registry.Create();

        Assert.Single(recorder.Changes);
        Assert.Single(recorder.Drain());
        Assert.Empty(recorder.Changes);
    }
}
