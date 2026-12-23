using System;
using System.Collections.Generic;
using System.Diagnostics;
using Fluint.Layer.Ecs;
using Xunit;
using Xunit.Abstractions;
using OldEcs = Fluint.Layer.EntityComponentSystem;

namespace Fluint.Layer.Ecs.Tests;

/// <summary>
///     Timings for 100 000 entities. They assert results, never times, so they cannot fail on a busy machine.
///     For meaningful numbers run them alone and optimised:
///     <c>dotnet test tests/Fluint.Layer.Ecs.Tests -c Release --filter Category=Benchmark --logger "console;verbosity=detailed"</c>
/// </summary>
[Trait("Category", "Benchmark")]
[Collection("Benchmark")] // one collection: these tests never run in parallel with each other
public class BenchmarkTests
{
    private const int EntityCount = 100_000;
    private readonly ITestOutputHelper _output;

    public BenchmarkTests(ITestOutputHelper output)
    {
        _output = output;
    }

    // The old ECS stores components as objects behind an interface, found through a dictionary per entity.
    private sealed class OldPosition : OldEcs.IComponent
    {
        public float X;
        public float Y;

        public OldEcs.IEntity Entity
        {
            set
            {
            }
        }
    }

    private sealed class OldVelocity : OldEcs.IComponent
    {
        public float X;
        public float Y;

        public OldEcs.IEntity Entity
        {
            set
            {
            }
        }
    }

#if DEBUG
    private static readonly TimeSpan WarmUp = TimeSpan.Zero; // keep the ordinary Debug test run fast
#else
    // .NET first compiles a method quickly and unoptimised, and only replaces it with optimised code after it
    // has been busy for a while (tiered compilation). Measuring before that happens measures the slow version.
    private static readonly TimeSpan WarmUp = TimeSpan.FromMilliseconds(600);
#endif

    /// <summary>
    ///     Warms <paramref name="action" /> up, then runs it <paramref name="rounds" /> times and returns the best
    ///     time in milliseconds. The best time is the one least disturbed by the rest of the machine.
    /// </summary>
    private static double Measure(Action action, int rounds = 25)
    {
        var warmUpStart = Stopwatch.GetTimestamp();
        do
        {
            action();
        } while (Stopwatch.GetElapsedTime(warmUpStart) < WarmUp);

        var best = double.MaxValue;
        for (var round = 0; round < rounds; round++)
        {
            var start = Stopwatch.GetTimestamp();
            action();
            best = Math.Min(best, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }

        return best;
    }

    private void Report(string what, double milliseconds, int items = EntityCount)
    {
        _output.WriteLine($"{what,-62} {milliseconds,8:F3} ms  {milliseconds * 1_000_000 / items,7:F1} ns/entity");
    }

    private static Registry BuildWorld(out Entity[] entities)
    {
        var registry = new Registry(peerId: 1);
        entities = new Entity[EntityCount];
        for (var i = 0; i < EntityCount; i++)
        {
            entities[i] = registry.Create();
            registry.Add(entities[i], new Position(i, i));
            registry.Add(entities[i], new Velocity(1, 2));
            if (i % 100 == 0)
            {
                registry.Add(entities[i], new Health(i)); // a rare component: 1 000 of 100 000
            }
        }

        return registry;
    }

    [Fact]
    public void Iterate100kEntities()
    {
#if DEBUG
        _output.WriteLine("DEBUG build: these numbers are not representative. Use -c Release.");
#endif
        var registry = BuildWorld(out var entities);

        // Scramble the pools the way an editing session does, so the walk is not perfectly in step.
        var random = new Random(1);
        for (var i = 0; i < EntityCount / 10; i++)
        {
            var entity = entities[random.Next(EntityCount)];
            var velocity = registry.Get<Velocity>(entity);
            registry.Remove<Velocity>(entity);
            registry.Add(entity, velocity);
        }

        var positions = registry.Pool<Position>();
        double checksum = 0;

        Report("raw span over Pool<Position>.Components", Measure(() =>
        {
            foreach (ref var position in positions.Components)
            {
                position.X += 1;
            }
        }));

        Report("View<Position> (1 component)", Measure(() =>
        {
            foreach (var row in registry.View<Position>())
            {
                row.Item1.X += 1;
            }
        }));

        Report("View<Position, Velocity> (2 components)", Measure(() =>
        {
            foreach (var row in registry.View<Position, Velocity>())
            {
                row.Item1.X += row.Item2.X;
                row.Item1.Y += row.Item2.Y;
            }
        }));

        Report("View<Position, Velocity>.Exclude<Hidden> (nobody hidden)", Measure(() =>
        {
            foreach (var row in registry.View<Position, Velocity>().Exclude<Hidden>())
            {
                row.Item1.X += row.Item2.X;
            }
        }));

        var matched = 0;
        Report("View<Position, Velocity, Health> (driven by 1 000 Health)", Measure(() =>
        {
            matched = 0;
            foreach (var row in registry.View<Position, Velocity, Health>())
            {
                row.Item1.X += row.Item2.X;
                matched++;
            }
        }));
        Assert.Equal(EntityCount / 100, matched);

        Report("registry.Get<Position>(entity) for each entity (random access)", Measure(() =>
        {
            foreach (var entity in entities)
            {
                registry.Get<Position>(entity).X += 1;
            }
        }));

        // The same update on the ECS that exists today.
        var oldEntities = new List<OldEcs.Entity>(EntityCount);
        for (var i = 0; i < EntityCount; i++)
        {
            var entity = new OldEcs.Entity();
            entity.AddComponent(new OldPosition { X = i, Y = i });
            entity.AddComponent(new OldVelocity { X = 1, Y = 2 });
            oldEntities.Add(entity);
        }

        Report("old Fluint.Layer.EntityComponentSystem.Entity, 2 components", Measure(() =>
        {
            foreach (var entity in oldEntities)
            {
                if (entity.GetComponent<OldPosition>(out var position)
                    && entity.GetComponent<OldVelocity>(out var velocity))
                {
                    position.X += velocity.X;
                    position.Y += velocity.Y;
                }
            }
        }));

        foreach (var position in positions.Components)
        {
            checksum += position.X;
        }

        Assert.True(checksum > 0);
        Assert.Equal(EntityCount, positions.Count);
    }

    [Fact]
    public void StructuralChangesOn100kEntities()
    {
#if DEBUG
        _output.WriteLine("DEBUG build: these numbers are not representative. Use -c Release.");
#endif
        var registry = BuildWorld(out var entities);

        Report("add then remove a tag on every entity (2 operations each)", Measure(() =>
        {
            foreach (var entity in entities)
            {
                registry.Add<Hidden>(entity);
            }

            foreach (var entity in entities)
            {
                registry.Remove<Hidden>(entity);
            }
        }));
        Assert.Equal(0, registry.Pool<Hidden>().Count);

        Report("Set<Position> on every entity, nobody listening", Measure(() =>
        {
            foreach (var entity in entities)
            {
                registry.Set(entity, new Position(1, 1));
            }
        }));

        using (var recorder = new ChangeRecorder(registry))
        {
            Report("Set<Position> on every entity, recorder attached", Measure(() =>
            {
                recorder.Clear();
                foreach (var entity in entities)
                {
                    registry.Set(entity, new Position(1, 1));
                }
            }));
            Assert.Equal(EntityCount, recorder.Changes.Count);
        }

        Report("create 100k entities with 2 components, then destroy them", Measure(() =>
        {
            var world = new Registry(peerId: 2);
            var created = new Entity[EntityCount];
            for (var i = 0; i < EntityCount; i++)
            {
                created[i] = world.Create();
                world.Add(created[i], new Position(i, i));
                world.Add(created[i], new Velocity(1, 2));
            }

            foreach (var entity in created)
            {
                world.Destroy(entity);
            }
        }, rounds: 10));

        RegistrySnapshot? snapshot = null;
        Report("TakeSnapshot (100k entities, 201k components)", Measure(() => snapshot = registry.TakeSnapshot(),
            rounds: 10));
        Assert.Equal(EntityCount, snapshot!.Entities.Count);
        Assert.Equal(EntityCount * 2 + EntityCount / 100, snapshot.Components.Count);

        Registry? rebuilt = null;
        Report("Registry.FromSnapshot of that snapshot", Measure(() => rebuilt = Registry.FromSnapshot(snapshot),
            rounds: 10));
        Assert.Equal(EntityCount, rebuilt!.EntityCount);
    }
}
