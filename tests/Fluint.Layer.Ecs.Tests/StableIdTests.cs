using System;
using System.Collections.Generic;
using Fluint.Layer.Ecs;
using Xunit;

namespace Fluint.Layer.Ecs.Tests;

public class StableIdTests
{
    [Fact]
    public void Create_AssignsPeerAndCounter_AndLooksUpBothWays()
    {
        var registry = new Registry(peerId: 42);
        var first = registry.Create();
        var second = registry.Create();

        Assert.Equal(new StableId(42, 1), registry.GetStableId(first));
        Assert.Equal(new StableId(42, 2), registry.GetStableId(second));
        Assert.True(registry.TryGetEntity(new StableId(42, 2), out var found));
        Assert.Equal(second, found);
        Assert.False(registry.TryGetEntity(new StableId(42, 3), out _));
        Assert.False(registry.TryGetEntity(StableId.None, out _));
    }

    [Fact]
    public void LocalEntities_HaveNoStableId()
    {
        var registry = new Registry(peerId: 42);
        var local = registry.CreateLocal();

        Assert.True(registry.IsAlive(local));
        Assert.True(registry.GetStableId(local).IsNone);
        Assert.Equal(new StableId(42, 1), registry.GetStableId(registry.Create())); // no counter value was spent
    }

    [Fact]
    public void StableId_SurvivesSlotReuse_WhileTheHandleDoesNot()
    {
        var registry = new Registry(peerId: 1);
        var a = registry.Create();
        var idOfA = registry.GetStableId(a);
        registry.Destroy(a);
        var b = registry.Create(); // reuses a's slot

        Assert.Equal(a.Index, b.Index);
        Assert.NotEqual(idOfA, registry.GetStableId(b)); // a stable id is never given to a different entity
        Assert.False(registry.TryGetEntity(idOfA, out _));
    }

    [Fact]
    public void CreateWithId_IsHowAnEntityArrivesFromAFileOrAnotherPeer()
    {
        var registry = new Registry(peerId: 1);
        var foreignId = new StableId(99, 1234);

        var entity = registry.Create(foreignId);

        Assert.Equal(foreignId, registry.GetStableId(entity));
        Assert.True(registry.TryGetEntity(foreignId, out var found));
        Assert.Equal(entity, found);
        Assert.Throws<InvalidOperationException>(() => registry.Create(foreignId));
        Assert.Throws<ArgumentException>(() => registry.Create(StableId.None));
    }

    [Fact]
    public void CreateWithId_OfOurOwnPeer_MovesTheCounterPastIt()
    {
        var registry = new Registry(peerId: 5);
        registry.Create(new StableId(5, 10)); // e.g. an entity brought back by undo, or a fixed peer id in tests

        Assert.Equal(new StableId(5, 11), registry.GetStableId(registry.Create()));
    }

    [Fact]
    public void TwoPeers_CreatingAtTheSameTime_NeverCollide()
    {
        var a = new Registry(peerId: 1);
        var b = new Registry(peerId: 2);
        var ids = new HashSet<StableId>();

        for (var i = 0; i < 1000; i++)
        {
            Assert.True(ids.Add(a.GetStableId(a.Create())));
            Assert.True(ids.Add(b.GetStableId(b.Create())));
        }
    }

    [Fact]
    public void DefaultPeerId_IsRandomAndNeverZero()
    {
        var peers = new HashSet<ulong>();
        for (var i = 0; i < 100; i++)
        {
            var registry = new Registry();
            Assert.NotEqual(0ul, registry.PeerId);
            peers.Add(registry.PeerId);
        }

        Assert.Equal(100, peers.Count);
    }

    [Fact]
    public void Text_RoundTrips()
    {
        var id = new StableId(0x9f3a61c2d4e5b701, 42);

        Assert.Equal("9f3a61c2d4e5b701-2a", id.ToString());
        Assert.Equal(id, StableId.Parse(id.ToString()));
        Assert.Equal(new StableId(ulong.MaxValue, ulong.MaxValue),
            StableId.Parse(new StableId(ulong.MaxValue, ulong.MaxValue).ToString()));
        Assert.Equal("none", StableId.None.ToString());

        Assert.False(StableId.TryParse("", out _));
        Assert.False(StableId.TryParse("12", out _));
        Assert.False(StableId.TryParse("-12", out _));
        Assert.False(StableId.TryParse("0-12", out _));  // peer 0 is reserved
        Assert.False(StableId.TryParse("xyz-1", out _));
        Assert.Throws<FormatException>(() => StableId.Parse("nope"));
        Assert.Throws<ArgumentOutOfRangeException>(() => new StableId(0, 1));
    }

    [Fact]
    public void Ordering_IsByPeerThenSequence()
    {
        var ids = new List<StableId> { new(2, 1), new(1, 9), new(1, 2), new(2, 0) };
        ids.Sort();

        Assert.Equal(new StableId[] { new(1, 2), new(1, 9), new(2, 0), new(2, 1) }, ids);
    }
}
