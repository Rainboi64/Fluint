//
// LooseGroundTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Machines.Tests;

/// <summary>Loose things on a surface over a grid, which can change while they lie on it.</summary>
public sealed class LooseGroundTests : IDisposable
{
    private readonly MachineHost _host = new();

    public LooseGroundTests()
    {
        _host.Do("""{"op":"set_grid","grid":"ground","size":[200,1,150],"at":[-100,0,-75],"cell":1}""");
        _host.Do("""{"op":"set_value","value":"Height","grid":"ground","default":3}""");
        _host.Do("""{"op":"create_surface","name":"land","value":"Height"}""");
    }

    public void Dispose()
    {
        _host.Dispose();
    }

    private void Stone(float x, float y, float z)
    {
        _host.Do(LevelJson.Serialize(new { op = "create_box", name = "stone", min = new Vector3(x - 0.5f, y, z - 0.5f), max = new Vector3(x + 0.5f, y + 1, z + 0.5f) }));
        _host.Do("""{"op":"set_loose","objects":["stone"]}""");
    }

    private MovingPart Part => _host.Motion.PartOf(_host.Find("stone"))!;

    private Vector3 Middle => Part.Motion.Moved(_host.Level.BoundsOf(_host.Find("stone"))!.Value.Center).ToVector3();

    [Theory]
    [InlineData(0.3f, 0.2f)] // In the middle of a tile,
    [InlineData(-36, -11)] // where four meet,
    [InlineData(99.4f, 74.4f)] // and at the very edge.
    public void ItFallsOnIt_AndSleeps(float x, float z)
    {
        Stone(x, 12, z);
        _host.Runner.RunTo(_host.Level, 6);
        Assert.Equal(3.5f, Middle.Y, 0.02f);
        Assert.True(Part.IsAsleep);
    }

    [Theory]
    [InlineData("y", 0.1f)]
    [InlineData("y", 1)]
    [InlineData("x", 1.6f)]
    public void WhatIsRoundLiesOnItToo(string axis, float height)
    {
        _host.Do(LevelJson.Serialize(new { op = "create_cylinder", name = "stone", min = new Vector3(-0.5f, 4, -0.7f), max = new Vector3(1.1f, 4 + height, 0.9f), sides = 64, axis }));
        _host.Do("""{"op":"set_loose","objects":["stone"]}""");
        _host.Runner.RunTo(_host.Level, 8);
        Assert.Equal(3 + height / 2, Middle.Y, 0.01f);
        Assert.True(Part.IsAsleep);
    }

    [Fact]
    public void ItRollsIntoAValley()
    {
        _host.Do("""{"op":"shape_surface","surface":"land","how":"lower","points":[[0,0,0]],"size":60,"strength":25}""");
        Stone(18, 0, 0);
        _host.Runner.RunTo(_host.Level, 12);
        Assert.InRange(Math.Abs(Middle.X), 0, 13);
        Assert.InRange(Middle.Y, -23, -12);
    }

    [Fact]
    public void WhenTheGroundGoesOrComes_ItGoesAlong()
    {
        Stone(0, 3, 0);
        _host.Runner.RunTo(_host.Level, 3);
        Assert.True(Part.IsAsleep);

        // By hand while it plays, which is what a script does too.
        _host.Do("""{"op":"shape_surface","surface":"land","how":"lower","points":[[0,0,0]],"size":40,"strength":2}""");
        _host.Runner.RunTo(_host.Level, 6);
        Assert.InRange(Middle.Y, 1.4f, 1.7f);
        _host.Do("""{"op":"shape_surface","surface":"land","how":"raise","points":[[0,0,0]],"size":40,"strength":6}""");
        _host.Runner.RunTo(_host.Level, 6.1);
        Assert.True(Middle.Y > 6.9f, $"{Middle}"); // Not under it, where nothing would hold it.
        _host.Runner.RunTo(_host.Level, 12);
        Assert.True(Middle.Y > 3, $"{Middle}");
    }

    [Fact]
    public void ManyFast_NeverFallThrough()
    {
        for (var i = 0; i < 40; i++)
        {
            _host.Do(LevelJson.Serialize(new { op = "create_box", name = $"s{i}", min = new Vector3(i * 2 - 40, 400 + i * 10, 0), max = new Vector3(i * 2 - 39.8f, 400.2f + i * 10, 0.2f) }));
        }

        _host.Do(LevelJson.Serialize(new { op = "set_loose", objects = Enumerable.Range(0, 40).Select(i => $"s{i}") }));
        _host.Runner.RunTo(_host.Level, 20);
        Assert.All(_host.Motion.Parts, part => Assert.InRange(part.Motion.Moved(_host.Level.BoundsOf(part.Objects[0])!.Value.Center).Y, 2.9, 4));
    }
}
