using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Fluint.Layer.Ecs;
using Xunit;

namespace Fluint.Layer.Ecs.Tests;

public class PoolTests
{
    [Fact]
    public void Add_Has_Get_TryGet_Remove()
    {
        var registry = new Registry();
        var entity = registry.Create();

        Assert.False(registry.Has<Position>(entity));
        Assert.False(registry.TryGet<Position>(entity, out _));
        Assert.False(registry.Remove<Position>(entity));

        registry.Add(entity, new Position(1, 2));

        Assert.True(registry.Has<Position>(entity));
        Assert.Equal(new Position(1, 2), registry.Get<Position>(entity));
        Assert.True(registry.TryGet<Position>(entity, out var copy));
        Assert.Equal(new Position(1, 2), copy);

        Assert.True(registry.Remove<Position>(entity));
        Assert.False(registry.Has<Position>(entity));
        Assert.True(registry.IsAlive(entity)); // removing a component does not destroy the entity
    }

    [Fact]
    public void Add_Twice_Throws_AndGetOfMissing_Throws()
    {
        var registry = new Registry();
        var entity = registry.Create();
        registry.Add(entity, new Position(1, 2));

        Assert.Throws<InvalidOperationException>(() => registry.Add(entity, new Position(3, 4)));
        Assert.Throws<InvalidOperationException>(() => registry.Get<Velocity>(entity));
        Assert.Equal(new Position(1, 2), registry.Get<Position>(entity)); // the failed Add changed nothing
    }

    [Fact]
    public void Add_WithoutAValue_StoresTheDefault_WhichIsHowTagsAreUsed()
    {
        var registry = new Registry();
        var entity = registry.Create();

        registry.Add<Hidden>(entity);
        registry.Add<Health>(entity);

        Assert.True(registry.Has<Hidden>(entity));
        Assert.Equal(0, registry.Get<Health>(entity).Value);
    }

    [Fact]
    public void Get_ReturnsAReferenceIntoThePool_SoWritesNeedNoCopyBack()
    {
        var registry = new Registry();
        var entity = registry.Create();
        registry.Add(entity, new Position(1, 2));

        ref var position = ref registry.Get<Position>(entity);
        position.X = 50;

        Assert.Equal(new Position(50, 2), registry.Get<Position>(entity));
        Assert.Equal(new Position(50, 2), registry.Pool<Position>().Components[0]);

        // A plain local is a copy: writing to it changes nothing in the pool.
        var copy = registry.Get<Position>(entity);
        copy.X = -1;
        Assert.Equal(50, registry.Get<Position>(entity).X);
    }

    [Fact]
    public void Set_AddsWhenMissing_AndReplacesWhenPresent()
    {
        var registry = new Registry();
        var entity = registry.Create();

        registry.Set(entity, new Health(1));
        registry.Set(entity, new Health(2));

        Assert.Equal(2, registry.Get<Health>(entity).Value);
        Assert.Equal(1, registry.Pool<Health>().Count);
    }

    [Fact]
    public void Remove_SwapsTheLastEntryIntoTheHole_AndKeepsEveryOtherValue()
    {
        var registry = new Registry();
        var pool = registry.Pool<Health>();
        var entities = new Entity[5];
        for (var i = 0; i < entities.Length; i++)
        {
            entities[i] = registry.Create();
            pool.Add(entities[i], new Health(i * 10));
        }

        pool.Remove(entities[1]);

        // Dense order was 0,1,2,3,4. Entity 4 (the last) moved into position 1.
        Assert.Equal(new[] { entities[0], entities[4], entities[2], entities[3] }, pool.Entities.ToArray());
        Assert.Equal(new[] { new Health(0), new Health(40), new Health(20), new Health(30) },
            pool.Components.ToArray());

        foreach (var index in new[] { 0, 2, 3, 4 })
        {
            Assert.Equal(index * 10, pool.Get(entities[index]).Value);
        }

        Assert.False(pool.Contains(entities[1]));

        // Removing the last entry, and then the only entry, are the edge cases of swap-remove.
        pool.Remove(entities[3]);
        Assert.Equal(new[] { entities[0], entities[4], entities[2] }, pool.Entities.ToArray());
        pool.Remove(entities[0]);
        pool.Remove(entities[2]);
        pool.Remove(entities[4]);
        Assert.Equal(0, pool.Count);
        Assert.All(entities, entity => Assert.False(pool.Contains(entity)));
    }

    [Fact]
    public void Clear_RemovesTheComponentFromEveryEntity_ButKeepsTheEntities()
    {
        var registry = new Registry();
        var a = registry.Create();
        var b = registry.Create();
        registry.Add<Hidden>(a);
        registry.Add<Hidden>(b);
        var removed = 0;
        registry.Pool<Hidden>().Removed += (Entity _, in Hidden _) => removed++;

        registry.Pool<Hidden>().Clear();

        Assert.Equal(0, registry.Pool<Hidden>().Count);
        Assert.Equal(2, removed);
        Assert.True(registry.IsAlive(a));
        Assert.True(registry.IsAlive(b));
    }

    [Fact]
    public void PoolsOfDifferentRegistries_AreIndependent()
    {
        var first = new Registry();
        var second = new Registry();
        var entity = first.Create();
        first.Add(entity, new Health(1));
        var twin = second.Create(); // same slot index and version as `entity`, but another world

        Assert.Equal(entity, twin);
        Assert.False(second.Has<Health>(twin));
        Assert.NotSame(first.Pool<Health>(), second.Pool<Health>());
        Assert.Same(first.Pool<Health>(), first.Pool<Health>());
    }

    [Fact]
    public void ComponentsMayHoldManagedReferences_AndRemovalReleasesThem()
    {
        var registry = new Registry();
        var entity = registry.Create();
        var other = registry.Create();
        registry.Add(other, new MeshHandle("kept"));
        var weak = AddCollectableMesh(registry, entity);

        registry.Remove<MeshHandle>(entity);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        // If the pool had left the reference in its now unused array slot, the object would still be alive.
        Assert.False(weak.IsAlive);
        Assert.Equal("kept", registry.Get<MeshHandle>(other).Mesh);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference AddCollectableMesh(Registry registry, Entity entity)
    {
        var mesh = new object();
        registry.Add(entity, new MeshHandle(mesh));
        return new WeakReference(mesh);
    }

    [Theory]
    [InlineData(11)]
    [InlineData(12)]
    [InlineData(13)]
    [InlineData(14)]
    public void RandomOperations_MatchANaiveDictionaryModel(int seed)
    {
        var random = new Random(seed);
        var registry = new Registry();
        var pool = registry.Pool<Health>();
        var entities = new List<Entity>();
        var retired = new List<Entity>();
        var model = new Dictionary<Entity, int>();

        for (var step = 0; step < 20_000; step++)
        {
            var roll = random.Next(100);
            if (entities.Count == 0 || roll < 15)
            {
                entities.Add(registry.Create());
            }
            else if (roll < 25)
            {
                // Destroying exercises slot reuse: the next entity gets this index with a new version.
                var at = random.Next(entities.Count);
                registry.Destroy(entities[at]);
                model.Remove(entities[at]);
                retired.Add(entities[at]);
                entities.RemoveAt(at);
            }
            else if (roll < 60)
            {
                var entity = entities[random.Next(entities.Count)];
                var value = random.Next();
                if (model.ContainsKey(entity))
                {
                    Assert.Throws<InvalidOperationException>(() => pool.Add(entity, new Health(value)));
                    pool.Set(entity, new Health(value));
                }
                else
                {
                    pool.Add(entity, new Health(value));
                }

                model[entity] = value;
            }
            else if (roll < 85)
            {
                var entity = entities[random.Next(entities.Count)];
                Assert.Equal(model.Remove(entity), pool.Remove(entity));
            }
            else if (roll < 95)
            {
                var entity = entities[random.Next(entities.Count)];
                if (model.ContainsKey(entity))
                {
                    pool.Get(entity).Value += 1; // in-place write through the ref
                    model[entity] += 1;
                }
            }
            else if (retired.Count > 0)
            {
                // Stale handles must be inert.
                var stale = retired[random.Next(retired.Count)];
                Assert.False(pool.Contains(stale));
                Assert.False(pool.Remove(stale));
                Assert.Throws<InvalidOperationException>(() => pool.Add(stale, new Health(1)));
            }

            if (step % 97 == 0)
            {
                AssertMatches(pool, model, entities);
            }
        }

        AssertMatches(pool, model, entities);
    }

    private static void AssertMatches(Pool<Health> pool, Dictionary<Entity, int> model, List<Entity> entities)
    {
        Assert.Equal(model.Count, pool.Count);

        // Every model entry is in the pool with the right value...
        foreach (var (entity, value) in model)
        {
            Assert.True(pool.Contains(entity));
            Assert.Equal(value, pool.Get(entity).Value);
            Assert.True(pool.TryGet(entity, out var copy));
            Assert.Equal(value, copy.Value);
        }

        // ...every live entity outside the model is absent...
        foreach (var entity in entities)
        {
            Assert.Equal(model.ContainsKey(entity), pool.Contains(entity));
        }

        // ...and the two dense arrays are parallel, packed and free of duplicates.
        var dense = pool.Entities;
        var values = pool.Components;
        Assert.Equal(dense.Length, values.Length);
        var seen = new HashSet<Entity>();
        for (var i = 0; i < dense.Length; i++)
        {
            Assert.True(seen.Add(dense[i]));
            Assert.Equal(model[dense[i]], values[i].Value);
        }
    }

    [Fact]
    public void HotPaths_AllocateNothing_WhenNobodyListens()
    {
        var registry = new Registry();
        var entities = new Entity[1000];
        for (var i = 0; i < entities.Length; i++)
        {
            entities[i] = registry.Create();
        }

        // First pass grows the arrays and lets the JIT compile everything; the second pass is measured.
        long sum = 0;
        long allocated = 0;
        for (var pass = 0; pass < 2; pass++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();

            foreach (var entity in entities)
            {
                registry.Add(entity, new Position(1, 2));
                registry.Add(entity, new Name("shared string"));
                registry.Add<Hidden>(entity);
            }

            foreach (var entity in entities)
            {
                registry.Set(entity, new Position(3, 4));
                registry.Get<Position>(entity).X += 1;
                if (registry.Has<Hidden>(entity) && registry.TryGet<Name>(entity, out var name))
                {
                    sum += name.Value.Length;
                }
            }

            foreach (var row in registry.View<Position, Name>().Exclude<Scratch>())
            {
                sum += (long)row.Item1.X + row.Item2.Value.Length;
            }

            foreach (var entity in entities)
            {
                registry.Remove<Position>(entity);
                registry.Remove<Name>(entity);
                registry.Remove<Hidden>(entity);
            }

            allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        }

        Assert.True(sum > 0);
        Assert.Equal(0, allocated); // no boxing, no enumerator objects, no closures
    }
}
