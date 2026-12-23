using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Xunit;

namespace Fluint.Layer.Ecs.Tests;

/// <summary>
///     Two registries in one process stand in for two peers. No networking: "sending" is handing the recorded
///     changes of one registry to <see cref="Registry.Apply" /> of the other.
/// </summary>
public class ReplicationTests
{
    /// <summary>Makes random edits to a registry through every public way of changing it.</summary>
    private sealed class RandomEditor
    {
        private readonly List<Entity> _entities = [];
        private readonly Random _random;
        private readonly Registry _registry;

        public RandomEditor(Registry registry, int seed)
        {
            _registry = registry;
            _random = new Random(seed);
        }

        /// <summary>Lets the editor edit entities that arrived from elsewhere.</summary>
        public void Adopt(IEnumerable<StableId> ids)
        {
            foreach (var id in ids)
            {
                Assert.True(_registry.TryGetEntity(id, out var entity));
                _entities.Add(entity);
            }
        }

        public void Step()
        {
            var roll = _random.Next(100);
            if (_entities.Count == 0 || roll < 12)
            {
                _entities.Add(_registry.Create());
                return;
            }

            if (roll < 16)
            {
                _entities.Add(_registry.CreateLocal()); // must never reach the other side
                return;
            }

            var at = _random.Next(_entities.Count);
            var entity = _entities[at];
            var number = _random.Next(1000);

            if (roll < 24)
            {
                _registry.Destroy(entity);
                _entities.RemoveAt(at);
            }
            else if (roll < 36)
            {
                _registry.Set(entity, new Position(number, -number));
            }
            else if (roll < 44)
            {
                if (!_registry.Has<Velocity>(entity))
                {
                    _registry.Add(entity, new Velocity(number, 1));
                }
            }
            else if (roll < 52)
            {
                _registry.Set(entity, new Name("name-" + number)); // a component with a managed reference
            }
            else if (roll < 60)
            {
                if (!_registry.Remove<Hidden>(entity))
                {
                    _registry.Add<Hidden>(entity); // a tag toggled on and off
                }
            }
            else if (roll < 68)
            {
                if (_registry.Has<Position>(entity))
                {
                    _registry.Patch<Position>(entity, (ref Position position) => position.X += 1);
                }
            }
            else if (roll < 74)
            {
                if (_registry.Has<Velocity>(entity))
                {
                    // An edit through a ref, announced afterwards.
                    var before = _registry.Get<Velocity>(entity);
                    _registry.Get<Velocity>(entity).Y = number;
                    _registry.MarkChanged(entity, before);
                }
            }
            else if (roll < 82)
            {
                _registry.Set(entity, new Health(number));
            }
            else if (roll < 88)
            {
                _registry.Set(entity, new Scratch(number)); // runtime-only: must never reach the other side
            }
            else
            {
                switch (_random.Next(4))
                {
                    case 0:
                        _registry.Remove<Position>(entity);
                        break;
                    case 1:
                        _registry.Remove<Velocity>(entity);
                        break;
                    case 2:
                        _registry.Remove<Name>(entity);
                        break;
                    default:
                        _registry.Remove<Health>(entity);
                        break;
                }
            }
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void EveryChangeRecordedOnA_AppliedToB_EndsInIdenticalSnapshots(int seed)
    {
        var a = new Registry(peerId: 1);
        var b = new Registry(peerId: 2);
        using var recorder = new ChangeRecorder(a);
        var editor = new RandomEditor(a, seed);
        var sent = 0;

        for (var step = 1; step <= 4000; step++)
        {
            editor.Step();

            // "Send" in batches of uneven size, and compare after every batch, not only at the end.
            if (step % 37 == 0 || step == 4000)
            {
                foreach (var change in recorder.Drain())
                {
                    b.Apply(change);
                    sent++;
                }

                TestHelpers.AssertSameContent(a.TakeSnapshot(), b.TakeSnapshot());
            }
        }

        var final = b.TakeSnapshot();
        Assert.True(sent > 2000, "the run should exercise many changes");
        Assert.NotEmpty(final.Components);

        // B holds exactly the shared part: no local entities and no runtime-only components came across.
        Assert.Equal(final.Entities.Count, b.EntityCount);
        Assert.True(a.EntityCount > b.EntityCount);
        Assert.Equal(0, b.Pool<Scratch>().Count);
        Assert.True(a.Pool<Scratch>().Count > 0);
    }

    [Fact]
    public void B_ReEmitsExactlyTheChangesItApplied_SoItCanFeedItsOwnSaveOrRelayThem()
    {
        var a = new Registry(peerId: 1);
        var b = new Registry(peerId: 2);
        using var recorderA = new ChangeRecorder(a);
        using var recorderB = new ChangeRecorder(b);
        var editor = new RandomEditor(a, seed: 99);

        for (var step = 0; step < 1500; step++)
        {
            editor.Step();
        }

        foreach (var change in recorderA.Changes)
        {
            b.Apply(change);
        }

        Assert.Equal(recorderA.Changes, recorderB.Changes);
    }

    [Fact]
    public void TwoPeers_EditingDifferentEntitiesAtTheSameTime_Converge()
    {
        // Both start from the same document.
        var seedRegistry = new Registry(peerId: 100);
        var seedEditor = new RandomEditor(seedRegistry, seed: 7);
        for (var step = 0; step < 300; step++)
        {
            seedEditor.Step();
        }

        var document = seedRegistry.TakeSnapshot();
        var a = Registry.FromSnapshot(document, peerId: 1);
        var b = Registry.FromSnapshot(document, peerId: 2);
        using var recorderA = new ChangeRecorder(a);
        using var recorderB = new ChangeRecorder(b);

        // Each peer edits its own half of the existing entities and creates new ones. New entities cannot
        // collide because their stable ids carry the creating peer.
        var editorA = new RandomEditor(a, seed: 21);
        var editorB = new RandomEditor(b, seed: 22);
        editorA.Adopt(document.Entities.Where((_, index) => index % 2 == 0));
        editorB.Adopt(document.Entities.Where((_, index) => index % 2 == 1));
        for (var step = 0; step < 1500; step++)
        {
            editorA.Step();
            editorB.Step();
        }

        // Exchange. Neither side had seen the other's changes while editing.
        var fromA = recorderA.Drain();
        var fromB = recorderB.Drain();
        foreach (var change in fromA)
        {
            b.Apply(change);
        }

        foreach (var change in fromB)
        {
            a.Apply(change);
        }

        TestHelpers.AssertSameContent(a.TakeSnapshot(), b.TakeSnapshot());
        Assert.Contains(a.TakeSnapshot().Entities, id => id.Peer == 1);
        Assert.Contains(a.TakeSnapshot().Entities, id => id.Peer == 2);
    }

    [Fact]
    public void ApplyingInverseChangesInReverseOrder_UndoesThem()
    {
        var registry = new Registry(peerId: 1);
        var editor = new RandomEditor(registry, seed: 5);
        for (var step = 0; step < 400; step++)
        {
            editor.Step();
        }

        var before = registry.TakeSnapshot();
        Change[] changes;
        using (var recorder = new ChangeRecorder(registry))
        {
            for (var step = 0; step < 1200; step++)
            {
                editor.Step(); // includes destroying entities that existed before
            }

            changes = recorder.Drain();
        }

        var after = registry.TakeSnapshot();
        Assert.NotEqual(before.Components, after.Components);

        // Undo.
        for (var i = changes.Length - 1; i >= 0; i--)
        {
            registry.Apply(changes[i].Invert());
        }

        TestHelpers.AssertSameContent(before, registry.TakeSnapshot());

        // Redo.
        foreach (var change in changes)
        {
            registry.Apply(change);
        }

        TestHelpers.AssertSameContent(after, registry.TakeSnapshot());
    }

    [Fact]
    public void UndoingADestroy_BringsTheEntityBackUnderTheSameStableId()
    {
        var registry = new Registry(peerId: 1);
        var entity = registry.Create();
        var id = registry.GetStableId(entity);
        registry.Add(entity, new Name("wall"));
        registry.Add(entity, new Position(4, 2));
        using var recorder = new ChangeRecorder(registry);

        registry.Destroy(entity);
        foreach (var change in Enumerable.Reverse(recorder.Drain()))
        {
            registry.Apply(change.Invert());
        }

        Assert.False(registry.IsAlive(entity)); // the old handle stays stale...
        Assert.True(registry.TryGetEntity(id, out var restored)); // ...but the identity is back
        Assert.NotEqual(entity, restored);
        Assert.Equal("wall", registry.Get<Name>(restored).Value);
        Assert.Equal(new Position(4, 2), registry.Get<Position>(restored));
    }

    [Fact]
    public void TryApply_ReportsChangesThatDoNotFit_InsteadOfThrowing()
    {
        var registry = new Registry(peerId: 1);
        var id = registry.GetStableId(registry.Create());
        var missing = new StableId(2, 1);

        Assert.Equal(ApplyResult.EntityAlreadyExists, registry.TryApply(Change.EntityCreated(id)));
        Assert.Equal(ApplyResult.EntityNotFound, registry.TryApply(Change.EntityDestroyed(missing)));
        Assert.Equal(ApplyResult.EntityNotFound,
            registry.TryApply(Change.ComponentAdded(missing, "test.health", new Health(1))));
        Assert.Throws<InvalidOperationException>(() => registry.Apply(Change.EntityDestroyed(missing)));
        Assert.Throws<ArgumentException>(() => registry.TryApply(default));

        // Component changes mean "make the value this", so they also fit when the state differs a little.
        Assert.Equal(ApplyResult.Applied, registry.TryApply(Change.ComponentRemoved(id, "test.health", new Health(1))));
        Assert.Equal(ApplyResult.Applied,
            registry.TryApply(Change.ComponentChanged(id, "test.health", new Health(1), new Health(2))));
        registry.TryGetEntity(id, out var entity);
        Assert.Equal(2, registry.Get<Health>(entity).Value);
    }
}
