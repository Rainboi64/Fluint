//
// GuideTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Measuring;
using Xunit;

namespace Fluint.Measuring.Tests;

/// <summary>Lines and planes to snap to.</summary>
public sealed class GuideTests : IDisposable
{
    private readonly MeasuringHost _host = new();

    public void Dispose()
    {
        _host.Dispose();
    }

    private (bool IsPlane, Vector3 At, Vector3 Way) Guide(string name)
    {
        var entity = _host.Find(name);
        Assert.True(_host.Level.Registry.TryGet<Guide>(entity, out var guide));
        var pose = _host.Level.PoseOf(entity);
        return (guide.IsPlane, pose.Position, pose.DirectionToWorld(new Double3(0, 1, 0)).ToVector3());
    }

    private static void Near(Vector3 expected, Vector3 actual)
    {
        Assert.True(Vector3.Distance(expected, actual) < 1e-4f, $"Expected {expected}, found {actual}.");
    }

    [Fact]
    public void BesideAnEdge_ANumberSaysHowFar()
    {
        _host.Box();
        _host.Do($$"""{"op": "create_guide", "name": "line", "object": "box", "edge": {{_host.Edge("box", (2, 0, 0), (2, 0, 3))}} , "by": 0.75, "towards": [1, 0, 0.5]}""");
        var (isPlane, at, way) = Guide("line");
        Assert.False(isPlane);
        Assert.Equal((2.75f, 0f), (at.X, at.Y));
        Assert.Equal(1, Math.Abs(way.Z), 4);
    }

    [Fact]
    public void BesideAFace_ItIsAPlaneOnThatSide_AndAGuideCanBeginAtAnother()
    {
        _host.Box();
        _host.Do($$"""{"op": "create_guide", "name": "plane", "object": "box", "face": {{_host.Face("box", 0, 1, 0)}}, "by": 0.5}""");
        var (isPlane, at, way) = Guide("plane");
        Assert.True(isPlane);
        Assert.Equal(1.5f, at.Y, 4);
        Near(Vector3.UnitY, way);

        _host.Do("""{"op": "create_guide", "name": "second", "object": "plane", "by": 1}""");
        Assert.Equal(2.5f, Guide("second").At.Y, 4);
    }

    [Theory]
    [InlineData("""{"at": [0,0,0]}""", "missing_parameter")]
    [InlineData("""{"at": [0,0,0], "along": [0,0,0]}""", "no_direction")]
    [InlineData("""{"at": [0,0,0], "along": [1,0,0], "by": 1}""", "missing_parameter")]
    [InlineData("""{"at": [0,0,0], "along": [1,0,0], "by": 1, "towards": [2,0,0]}""", "no_direction")]
    [InlineData("""{"object": "box"}""", "missing_parameter")]
    public void WhatIsNoGuide_IsRefusedWithAReason(string request, string code)
    {
        _host.Box();
        Assert.Equal(code, _host.Fail("""{"op": "create_guide", """ + request[1..]).Code);
    }

    [Fact]
    public void TheyMoveTurnAndGoTogether()
    {
        _host.Do("""{"op": "create_guide", "name": "line", "at": [0, 0, 0], "along": [1, 0, 0]}""");
        _host.Do("""{"op": "translate", "objects": ["line"], "by": [0, 0, 2]}""");
        Assert.Equal(2, Guide("line").At.Z, 4);
        _host.Do("""{"op": "rotate", "objects": ["line"], "axis": "y", "degrees": 90, "pivot": [0, 0, 2]}""");
        Assert.Equal(1, Math.Abs(Guide("line").Way.Z), 4);
        _host.Do("""{"op": "set_guide", "guide": "line", "along": [0, 1, 0], "at": [3, 0, 0]}""");
        Near(new Vector3(3, 0, 0), Guide("line").At);
        Near(Vector3.UnitY, Guide("line").Way);

        _host.Do("""{"op": "create_guide", "name": "plane", "at": [0, 0, 0], "facing": [1, 0, 0]}""");
        _host.Do("""{"op": "delete_guides"}""");
        Assert.Empty(_host.Level.Objects());
        Assert.Equal("no_guides", _host.Fail("""{"op": "delete_guides"}""").Code);
        _host.Editor.Undo(_host.Session);
        Assert.Equal(2, _host.Level.Objects().Count());
    }
}
