//
// GroundTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Multiplayer.Tests;

/// <summary>Ground that people shape together.</summary>
public sealed class GroundTests : IDisposable
{
    private readonly World _world = new();

    public void Dispose()
    {
        _world.Dispose();
    }

    private static float HeightAt(LevelDocument level, float x, float z)
    {
        return level.GroundOf(level.FindByName("land").Single())!.Under(new Vector3(x, 0, z))!.Value.Position.Y;
    }

    [Fact]
    public void AtTheSameMoment_TheFirstCounts()
    {
        _world.Must(_world.HostSession, """{"op":"create_ground","name":"land","size":[200,100]}""");
        var ann = _world.Join("Ann");
        _world.Settle();
        _world.Must(_world.HostSession, """{"op":"shape_ground","ground":"land","how":"raise","points":[[20,0,20]],"size":10,"strength":3}""");
        Assert.True(_world.Editor.ExecuteJson(ann.Session, """{"op":"shape_ground","ground":"land","how":"raise","points":[[-80,0,-30]],"size":10,"strength":3}""").Ok);
        _world.Settle();
        _world.AssertSame();
        Assert.InRange(HeightAt(ann.Level, 20, 20), 2, 3);
        Assert.Equal(0, HeightAt(ann.Level, -80, -30));
    }

    [Fact]
    public void TwoPeopleShapeOneGround_AndBothSeeAllOfIt()
    {
        _world.Must(_world.HostSession, """{"op":"create_ground","name":"land","position":[0,1,0],"size":[200,100],"material":"grass"}""");
        var ann = _world.Join("Ann");
        _world.Settle();
        Assert.Equal(1, HeightAt(ann.Level, 20, 20));

        _world.Must(_world.HostSession, """{"op":"shape_ground","ground":"land","how":"raise","points":[[20,0,20]],"size":10,"strength":3}""");
        _world.Settle();
        Assert.True(_world.Editor.ExecuteJson(ann.Session, """{"op":"shape_ground","ground":"land","how":"lower","points":[[-80,0,-30]],"size":10,"strength":3}""").Ok);
        _world.Settle();
        _world.AssertSame();
        foreach (var level in new[] { _world.Level, ann.Level })
        {
            Assert.InRange(HeightAt(level, 20, 20), 3, 4);
            Assert.InRange(HeightAt(level, -80, -30), -2, -1);
        }

        Assert.True(_world.Editor.Undo(ann.Session).Ok);
        _world.Settle();
        _world.AssertSame();
        Assert.InRange(HeightAt(_world.Level, 20, 20), 3, 4);
        Assert.Equal(1, HeightAt(_world.Level, -80, -30));
    }
}
