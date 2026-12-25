//
// SharedValueTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Multiplayer.Tests;

/// <summary>The values that belong to a level, and a ground that people shape together.</summary>
public sealed class SharedValueTests : IDisposable
{
    private readonly World _world = new();

    public void Dispose()
    {
        _world.Dispose();
    }

    private static float HeightAt(LevelDocument level, float x, float z)
    {
        return level.Values.SurfaceOf(level.FindByName("land").Single())!.Under(new Vector3(x, 0, z))!.Value.Position.Y;
    }

    [Fact]
    public void TwoPeopleShapeOneGround_AndBothSeeAllOfIt()
    {
        _world.Must(_world.HostSession, """{"op":"set_grid","grid":"ground","size":[200,1,100]}""");
        _world.Must(_world.HostSession, """{"op":"set_value","value":"Height","grid":"ground","default":1,"about":"How high it is"}""");
        _world.Must(_world.HostSession, """{"op":"create_surface","name":"land","value":"Height","material":"grass"}""");
        var ann = _world.Join("Ann");
        _world.Settle();
        Assert.Equal(1, HeightAt(ann.Level, 20, 20));

        // Far enough apart that they are in different tiles.
        _world.Must(_world.HostSession, """{"op":"shape_surface","surface":"land","how":"raise","points":[[20,0,20]],"size":10,"strength":3}""");
        Assert.True(_world.Editor.ExecuteJson(ann.Session, """{"op":"shape_surface","surface":"land","how":"lower","points":[[180,0,80]],"size":10,"strength":3}""").Ok);
        _world.Settle();
        _world.AssertSame();
        foreach (var level in new[] { _world.Level, ann.Level })
        {
            Assert.InRange(HeightAt(level, 20, 20), 3, 4);
            Assert.InRange(HeightAt(level, 180, 80), -2, -1);
        }

        Assert.True(_world.Editor.Undo(ann.Session).Ok);
        _world.Settle();
        _world.AssertSame();
        Assert.InRange(HeightAt(_world.Level, 20, 20), 3, 4);
        Assert.Equal(1, HeightAt(_world.Level, 180, 80));
    }
}
