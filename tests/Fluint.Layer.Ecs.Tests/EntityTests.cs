using System;
using System.Collections.Generic;
using Fluint.Layer.Ecs;
using Xunit;

namespace Fluint.Layer.Ecs.Tests;

public class EntityTests
{
    [Fact]
    public void Null_IsDefault_AndNeverAlive()
    {
        var registry = new Registry();
        registry.Create(); // occupies slot 0, the slot a zeroed handle points at

        Assert.Equal(default, Entity.Null);
        Assert.True(Entity.Null.IsNull);
        Assert.False(registry.IsAlive(Entity.Null));
        Assert.False(registry.IsAlive(default));
    }

    [Fact]
    public void Create_GivesDistinctLiveHandles_StartingAtVersionOne()
    {
        var registry = new Registry();
        var a = registry.Create();
        var b = registry.Create();

        Assert.NotEqual(a, b);
        Assert.True(registry.IsAlive(a));
        Assert.True(registry.IsAlive(b));
        Assert.Equal(0, a.Index);
        Assert.Equal(1, b.Index);
        Assert.Equal(1u, a.Version);
        Assert.False(a.IsNull);
        Assert.Equal(2, registry.EntityCount);
    }

    [Fact]
    public void Destroy_MakesTheHandleStale()
    {
        var registry = new Registry();
        var entity = registry.Create();

        Assert.True(registry.Destroy(entity));

        Assert.False(registry.IsAlive(entity));
        Assert.Equal(0, registry.EntityCount);
        Assert.False(registry.Destroy(entity)); // destroying twice is refused, not an error
    }

    [Fact]
    public void RecycledSlot_GetsANewVersion_AndTheOldHandleStaysStale()
    {
        var registry = new Registry();
        var old = registry.Create();
        registry.Add(old, new Health(10));
        registry.Destroy(old);

        var reused = registry.Create();
        registry.Add(reused, new Health(99));

        Assert.Equal(old.Index, reused.Index);        // same slot
        Assert.Equal(old.Version + 1, reused.Version); // new generation
        Assert.NotEqual(old, reused);

        // The stale handle must not reach the new occupant's data.
        Assert.False(registry.IsAlive(old));
        Assert.False(registry.Has<Health>(old));
        Assert.False(registry.TryGet<Health>(old, out _));
        Assert.False(registry.Remove<Health>(old));
        Assert.Throws<InvalidOperationException>(() => registry.Get<Health>(old));
        Assert.Throws<InvalidOperationException>(() => registry.Add(old, new Position(1, 1)));
        Assert.Throws<InvalidOperationException>(() => registry.Set(old, new Health(5)));
        Assert.Equal(StableId.None, registry.GetStableId(old));

        Assert.Equal(99, registry.Get<Health>(reused).Value);
    }

    [Fact]
    public void Slots_AreRecycled_MostRecentlyDestroyedFirst()
    {
        var registry = new Registry();
        var a = registry.Create();
        var b = registry.Create();
        var c = registry.Create();

        registry.Destroy(a);
        registry.Destroy(c);

        Assert.Equal(c.Index, registry.Create().Index);
        Assert.Equal(a.Index, registry.Create().Index);
        Assert.Equal(3, registry.Create().Index); // no free slot left: a new one
        Assert.True(registry.IsAlive(b));
    }

    [Fact]
    public void Destroy_RemovesEveryComponent()
    {
        var registry = new Registry();
        var keep = registry.Create();
        var gone = registry.Create();
        registry.Add(keep, new Position(1, 1));
        registry.Add(gone, new Position(2, 2));
        registry.Add(gone, new Velocity(3, 3));
        registry.Add(gone, new Scratch(4));

        registry.Destroy(gone);

        Assert.Equal(1, registry.Pool<Position>().Count);
        Assert.Equal(0, registry.Pool<Velocity>().Count);
        Assert.Equal(0, registry.Pool<Scratch>().Count);
        Assert.Equal(new Position(1, 1), registry.Get<Position>(keep));
    }

    [Fact]
    public void Clear_DestroysEverything()
    {
        var registry = new Registry();
        var entities = new List<Entity>();
        for (var i = 0; i < 10; i++)
        {
            var entity = i % 2 == 0 ? registry.Create() : registry.CreateLocal();
            registry.Add(entity, new Health(i));
            entities.Add(entity);
        }

        registry.Clear();

        Assert.Equal(0, registry.EntityCount);
        Assert.Equal(0, registry.Pool<Health>().Count);
        Assert.All(entities, entity => Assert.False(registry.IsAlive(entity)));
        Assert.Empty(registry.TakeSnapshot().Entities);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void RandomCreateAndDestroy_MatchesANaiveModel(int seed)
    {
        var random = new Random(seed);
        var registry = new Registry();
        var alive = new List<Entity>();
        var everSeen = new HashSet<Entity>();
        var dead = new List<Entity>();

        for (var step = 0; step < 5000; step++)
        {
            if (alive.Count == 0 || random.Next(100) < 55)
            {
                var entity = registry.Create();
                Assert.True(everSeen.Add(entity), "a handle was handed out twice"); // index+version is unique forever
                alive.Add(entity);
            }
            else
            {
                var at = random.Next(alive.Count);
                Assert.True(registry.Destroy(alive[at]));
                dead.Add(alive[at]);
                alive.RemoveAt(at);
            }

            Assert.Equal(alive.Count, registry.EntityCount);
        }

        Assert.All(alive, entity => Assert.True(registry.IsAlive(entity)));
        Assert.All(dead, entity => Assert.False(registry.IsAlive(entity)));
        Assert.Equal(new HashSet<Entity>(alive), new HashSet<Entity>(registry.Entities.ToArray()));
    }
}
