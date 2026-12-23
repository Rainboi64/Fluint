using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Xunit;

namespace Fluint.Layer.Ecs.Tests;

public class ViewTests
{
    [Fact]
    public void SingleView_YieldsEveryEntityWithTheComponent_NewestFirst()
    {
        var registry = new Registry();
        var a = registry.Create();
        var b = registry.Create();
        var withoutIt = registry.Create();
        var c = registry.Create();
        registry.Add(a, new Position(1, 0));
        registry.Add(b, new Position(2, 0));
        registry.Add(withoutIt, new Velocity(9, 9));
        registry.Add(c, new Position(3, 0));

        Assert.Equal(new[] { c, b, a }, registry.View<Position>().ToList());
    }

    [Fact]
    public void EmptyView_YieldsNothing()
    {
        var registry = new Registry();
        registry.Add(registry.Create(), new Position(1, 1));

        Assert.Empty(registry.View<Velocity>().ToList());
        Assert.Empty(registry.View<Position, Velocity>().ToList());
    }

    [Fact]
    public void Rows_GiveReferences_SoALoopCanUpdateInPlace()
    {
        var registry = new Registry();
        var moving = registry.Create();
        var still = registry.Create();
        registry.Add(moving, new Position(1, 1));
        registry.Add(moving, new Velocity(10, 20));
        registry.Add(still, new Position(5, 5));

        foreach (var row in registry.View<Position, Velocity>())
        {
            row.Item1.X += row.Item2.X;
            row.Item1.Y += row.Item2.Y;
        }

        Assert.Equal(new Position(11, 21), registry.Get<Position>(moving));
        Assert.Equal(new Position(5, 5), registry.Get<Position>(still));
    }

    [Fact]
    public void MultiView_YieldsOnlyEntitiesThatHaveAllTypes()
    {
        var registry = new Registry();
        var expected = new HashSet<Entity>();
        for (var i = 0; i < 60; i++)
        {
            var entity = registry.Create();
            if (i % 2 == 0)
            {
                registry.Add(entity, new Position(i, i));
            }

            if (i % 3 == 0)
            {
                registry.Add(entity, new Velocity(i, i));
            }

            if (i % 5 == 0)
            {
                registry.Add(entity, new Health(i));
            }

            if (i % 2 == 0 && i % 3 == 0 && i % 5 == 0)
            {
                expected.Add(entity);
            }
        }

        var seen = new List<Entity>();
        foreach (var row in registry.View<Position, Velocity, Health>())
        {
            // Each ref must point at this entity's own component.
            Assert.Equal(row.Item1.X, row.Item2.X);
            Assert.Equal((int)row.Item1.X, row.Item3.Value);
            seen.Add(row.Entity);
        }

        Assert.Equal(expected.Count, seen.Count); // no duplicates
        Assert.Equal(expected, new HashSet<Entity>(seen));
    }

    [Fact]
    public void FourTypeView_Works()
    {
        var registry = new Registry();
        var full = registry.Create();
        var partial = registry.Create();
        registry.Add(full, new Position(1, 1));
        registry.Add(full, new Velocity(2, 2));
        registry.Add(full, new Health(3));
        registry.Add(full, new Name("four"));
        registry.Add(partial, new Position(1, 1));
        registry.Add(partial, new Velocity(2, 2));
        registry.Add(partial, new Health(3));

        var count = 0;
        foreach (var row in registry.View<Position, Velocity, Health, Name>())
        {
            Assert.Equal(full, row.Entity);
            Assert.Equal("four", row.Item4.Value);
            count++;
        }

        Assert.Equal(1, count);
    }

    [Fact]
    public void Exclude_SkipsEntitiesThatHaveTheExcludedType()
    {
        var registry = new Registry();
        var visible = registry.Create();
        var hidden = registry.Create();
        var hiddenAndScratch = registry.Create();
        var scratchOnly = registry.Create();
        foreach (var entity in new[] { visible, hidden, hiddenAndScratch, scratchOnly })
        {
            registry.Add(entity, new Position(0, 0));
        }

        registry.Add<Hidden>(hidden);
        registry.Add<Hidden>(hiddenAndScratch);
        registry.Add<Scratch>(hiddenAndScratch);
        registry.Add<Scratch>(scratchOnly);

        Assert.Equal(new[] { scratchOnly, visible }, registry.View<Position>().Exclude<Hidden>().ToList());
        Assert.Equal(new[] { visible }, registry.View<Position>().Exclude<Hidden>().Exclude<Scratch>().ToList());

        // Excluding a type nobody has changes nothing.
        Assert.Equal(4, registry.View<Position>().Exclude<Name>().ToList().Count);
    }

    [Fact]
    public void View_DrivesFromTheSmallestPool_WhateverOrderTheTypesAreWritten()
    {
        var registry = new Registry();
        var all = new List<Entity>();
        for (var i = 0; i < 200; i++)
        {
            var entity = registry.Create();
            registry.Add(entity, new Position(i, i));
            all.Add(entity);
        }

        // Health is the small pool. Add it in an order unrelated to the Position pool's order.
        var few = new[] { all[150], all[3], all[77] };
        foreach (var entity in few)
        {
            registry.Add(entity, new Health(1));
        }

        // The view walks the Health pool backwards, so its order is Health's order reversed. Had it driven from
        // Position, the order would be by descending Position index: 150, 77, 3.
        var expected = new[] { all[77], all[3], all[150] };
        Assert.Equal(expected, registry.View<Position, Health>().ToList());
        Assert.Equal(expected, registry.View<Health, Position>().ToList());

        // Make Position the smaller pool and the same query changes its driver, and with it its order.
        foreach (var entity in all)
        {
            if (Array.IndexOf(few, entity) < 0)
            {
                registry.Remove<Position>(entity);
                registry.Add(entity, new Health(2));
            }
        }

        Assert.Equal(3, registry.Pool<Position>().Count);
        Assert.Equal(registry.Pool<Position>().Entities.Reversed(), registry.View<Position, Health>().ToList());
    }

    // ---- What a loop body may do ---------------------------------------------------------------------------

    [Fact]
    public void RemovingTheCurrentEntitysComponent_IsAllowed_AndVisitsEveryEntityExactlyOnce()
    {
        var registry = new Registry();
        var entities = new List<Entity>();
        for (var i = 0; i < 100; i++)
        {
            var entity = registry.Create();
            registry.Add(entity, new Health(i));
            entities.Add(entity);
        }

        var visited = new List<Entity>();
        foreach (var row in registry.View<Health>())
        {
            visited.Add(row.Entity);
            if (row.Item1.Value % 3 != 0)
            {
                registry.Remove<Health>(row.Entity); // removing from the driving pool itself
            }
        }

        Assert.Equal(100, visited.Count);
        Assert.Equal(new HashSet<Entity>(entities), new HashSet<Entity>(visited));
        Assert.Equal(34, registry.Pool<Health>().Count);
        Assert.All(registry.View<Health>().ToList(), entity => Assert.Equal(0, registry.Get<Health>(entity).Value % 3));
    }

    [Fact]
    public void DestroyingTheCurrentEntity_IsAllowed()
    {
        var registry = new Registry();
        for (var i = 0; i < 50; i++)
        {
            var entity = registry.Create();
            registry.Add(entity, new Position(i, 0));
            registry.Add(entity, new Health(i));
        }

        var visited = 0;
        foreach (var row in registry.View<Position, Health>())
        {
            visited++;
            if (row.Item2.Value % 2 == 0)
            {
                registry.Destroy(row.Entity);
            }
        }

        Assert.Equal(50, visited);
        Assert.Equal(25, registry.EntityCount);
        Assert.Equal(25, registry.Pool<Position>().Count);
        Assert.All(registry.View<Health>().ToList(), entity => Assert.Equal(1, registry.Get<Health>(entity).Value % 2));
    }

    [Fact]
    public void ChangingTypesTheViewDoesNotRequest_IsAllowedOnAnyEntity()
    {
        var registry = new Registry();
        var entities = new List<Entity>();
        for (var i = 0; i < 20; i++)
        {
            var entity = registry.Create();
            registry.Add(entity, new Position(i, 0));
            registry.Add<Scratch>(entity);
            entities.Add(entity);
        }

        var visited = 0;
        foreach (var row in registry.View<Position>())
        {
            visited++;
            registry.Add<Hidden>(row.Entity);             // add another type to the current entity
            registry.Set(entities[0], new Velocity(1, 1)); // add/replace another type on some other entity
            registry.Remove<Scratch>(entities[19]);        // remove another type from some other entity
            registry.Create();                             // creating entities is always fine
        }

        Assert.Equal(20, visited);
        Assert.Equal(20, registry.Pool<Hidden>().Count);
    }

    [Fact]
    public void SetAndPatch_OnExistingComponents_AreAllowed_BecauseTheyMoveNothing()
    {
        var registry = new Registry();
        for (var i = 0; i < 10; i++)
        {
            registry.Add(registry.Create(), new Health(i));
        }

        var changes = 0;
        registry.Pool<Health>().Changed += (Entity _, in Health _, in Health _) => changes++;

        foreach (var row in registry.View<Health>())
        {
            registry.Set(row.Entity, new Health(row.Item1.Value + 100));
            registry.Patch<Health>(row.Entity, (ref Health health) => health.Value += 1000);
        }

        Assert.Equal(20, changes);
        Assert.All(registry.Pool<Health>().Components.ToArray(), health => Assert.True(health.Value >= 1100));
    }

    [Fact]
    public void ExcludedTypes_MayChangeDuringTheLoop_AndAreCheckedWhenAnEntityIsReached()
    {
        var registry = new Registry();
        var first = registry.Create();
        var second = registry.Create();
        var third = registry.Create();
        foreach (var entity in new[] { first, second, third })
        {
            registry.Add(entity, new Position(0, 0));
        }

        // Order of visits is third, second, first. Hiding `first` while standing on `third` makes it be skipped.
        var visited = new List<Entity>();
        foreach (var row in registry.View<Position>().Exclude<Hidden>())
        {
            visited.Add(row.Entity);
            registry.Add<Hidden>(row.Entity); // "mark as processed"
            if (row.Entity == third)
            {
                registry.Add<Hidden>(first);
            }
        }

        Assert.Equal(new[] { third, second }, visited);
    }

    [Fact]
    public void AddingARequestedType_IsRefused()
    {
        var registry = new Registry();
        var a = registry.Create();
        var b = registry.Create();
        registry.Add(a, new Position(0, 0));
        registry.Add(a, new Velocity(0, 0));
        registry.Add(b, new Position(0, 0));

        var exception = Assert.Throws<InvalidOperationException>(() =>
        {
            foreach (var row in registry.View<Position, Velocity>())
            {
                registry.Add(b, new Velocity(1, 1)); // Velocity is requested by this view
            }
        });

        Assert.Contains("Velocity", exception.Message);
        Assert.False(registry.Has<Velocity>(b)); // refused before anything changed

        Assert.Throws<InvalidOperationException>(() =>
        {
            foreach (var row in registry.View<Position>())
            {
                registry.Set(registry.Create(), new Position(1, 1)); // Set of a missing component is an add
            }
        });

        Assert.Throws<InvalidOperationException>(() =>
        {
            foreach (var row in registry.View<Position>())
            {
                registry.Pool<Position>().Clear();
            }
        });
    }

    [Fact]
    public void RemovingARequestedTypeFromAnotherEntity_IsRefused()
    {
        var registry = new Registry();
        var a = registry.Create();
        var b = registry.Create();

        // Health first, so that Destroy would reach the Health pool before the frozen Position pool.
        registry.Add(a, new Health(1));
        registry.Add(b, new Health(2));
        registry.Add(a, new Position(0, 0));
        registry.Add(b, new Position(0, 0));

        Assert.Throws<InvalidOperationException>(() =>
        {
            foreach (var row in registry.View<Position>())
            {
                registry.Remove<Position>(row.Entity == a ? b : a);
            }
        });

        // Destroying another entity would remove its requested component too. It is refused as a whole:
        // the entity keeps all its components, including those of types the view does not request.
        Assert.Throws<InvalidOperationException>(() =>
        {
            foreach (var row in registry.View<Position>())
            {
                registry.Destroy(row.Entity == a ? b : a);
            }
        });

        Assert.True(registry.IsAlive(a) && registry.IsAlive(b));
        Assert.Equal(2, registry.Pool<Position>().Count);
        Assert.Equal(2, registry.Pool<Health>().Count);
    }

    [Fact]
    public void TheFreeze_EndsWithTheLoop_AlsoOnBreakAndOnException()
    {
        var registry = new Registry();
        var pool = registry.Pool<Position>();
        var a = registry.Create();
        var b = registry.Create();
        registry.Add(a, new Position(0, 0));
        registry.Add(b, new Position(0, 0));

        foreach (var row in registry.View<Position>())
        {
            Assert.True(pool.IsLocked);
        }

        Assert.False(pool.IsLocked);

        foreach (var row in registry.View<Position>())
        {
            break;
        }

        Assert.False(pool.IsLocked);

        Assert.Throws<FormatException>(() =>
        {
            foreach (var row in registry.View<Position>())
            {
                throw new FormatException("from the loop body");
            }
        });

        Assert.False(pool.IsLocked);
        registry.Add(registry.Create(), new Position(1, 1)); // changes work again
        registry.Remove<Position>(a);
    }

    [Fact]
    public void NestedLoops_Work_AndRemovalNeedsEveryLoopToStandOnThatEntity()
    {
        var registry = new Registry();
        var entities = new List<Entity>();
        for (var i = 0; i < 6; i++)
        {
            var entity = registry.Create();
            registry.Add(entity, new Health(i));
            entities.Add(entity);
        }

        var pairs = 0;
        var refusals = 0;
        foreach (var outer in registry.View<Health>())
        {
            foreach (var inner in registry.View<Health>())
            {
                pairs++;
                if (inner.Entity == outer.Entity)
                {
                    continue;
                }

                // The inner loop stands on this entity but the outer loop does not: removing it would corrupt
                // the outer loop, so it is refused.
                try
                {
                    registry.Remove<Health>(inner.Entity);
                }
                catch (InvalidOperationException)
                {
                    refusals++;
                }
            }
        }

        Assert.Equal(36, pairs);
        Assert.Equal(30, refusals);
        Assert.Equal(6, registry.Pool<Health>().Count);
        Assert.False(registry.Pool<Health>().IsLocked);

        // Both loops on the same entity: allowed.
        foreach (var outer in registry.View<Health>())
        {
            foreach (var inner in registry.View<Health>())
            {
                if (inner.Entity == outer.Entity && outer.Entity == entities[2])
                {
                    registry.Remove<Health>(inner.Entity);
                }
            }
        }

        Assert.False(registry.Has<Health>(entities[2]));
        Assert.Equal(5, registry.Pool<Health>().Count);
    }

    [Fact]
    public void RandomViews_MatchABruteForceFilter()
    {
        var random = new Random(2024);
        var registry = new Registry();
        var entities = new List<Entity>();
        for (var i = 0; i < 500; i++)
        {
            var entity = registry.Create();
            entities.Add(entity);
            if (random.Next(2) == 0) registry.Add(entity, new Position(i, i));
            if (random.Next(3) == 0) registry.Add(entity, new Velocity(i, i));
            if (random.Next(4) == 0) registry.Add<Hidden>(entity);
        }

        // Churn, so that dense orders are well shuffled by swap-removes.
        for (var i = 0; i < 300; i++)
        {
            var entity = entities[random.Next(entities.Count)];
            if (!registry.Remove<Position>(entity)) registry.Add(entity, new Position(-1, -1));
            entity = entities[random.Next(entities.Count)];
            if (!registry.Remove<Hidden>(entity)) registry.Add<Hidden>(entity);
        }

        var expected = entities
            .Where(e => registry.Has<Position>(e) && registry.Has<Velocity>(e) && !registry.Has<Hidden>(e))
            .ToHashSet();
        var actual = registry.View<Position, Velocity>().Exclude<Hidden>().ToList();

        Assert.NotEmpty(expected);
        Assert.Equal(expected.Count, actual.Count);
        Assert.Equal(expected, actual.ToHashSet());
    }
}
