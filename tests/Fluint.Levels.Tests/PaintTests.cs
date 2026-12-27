//
// PaintTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;
using Fluint.Tests;
using Xunit;
using Xunit.Abstractions;

namespace Fluint.Levels.Tests;

/// <summary>Strokes with the brush, through the operation that people and agents share.</summary>
public sealed class PaintTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("fluint-paint-").FullName;
    private readonly Level _level;
    private readonly ITestOutputHelper _output;

    public PaintTests(ITestOutputHelper output)
    {
        _output = output;
        _level = new Level(new TestHost(workspace: new LevelWorkspace(_folder)));
        foreach (var name in new[] { "post", "bush" })
        {
            _level.Do($$"""
                        [{"op":"create_box","name":"x","min":[-0.1,0,-0.1],"max":[0.1,1,0.1]},{"op":"make_prefab","objects":["x"],"prefab":"{{name}}","name":"first"},{"op":"delete","objects":["first"]}]
                        """);
        }
    }

    private LevelDocument Document => _level.Document;

    public void Dispose()
    {
        _level.Dispose();
        Directory.Delete(_folder, true);
    }

    private void Box(string name, string min, string max)
    {
        _level.Do($$"""{"op":"create_box","min":{{min}},"max":{{max}},"name":"{{name}}"}""");
    }

    private List<Pose> Copies(string prefab = "post")
    {
        return [.. Document.Objects().Where(entity => Document.Registry.TryGet<PrefabLink>(entity, out var link) && link.Path == $"prefabs/{prefab}.prefab").Select(Document.PoseOf)];
    }

    private static Double3 UpOf(Pose pose)
    {
        return pose.DirectionToWorld(new Double3(0, 1, 0));
    }

    [Fact]
    public void AStrokePlantsManyCopiesInOneUndoStep()
    {
        Box("floor", "[0,-1,0]", "[20,0,20]");
        var before = _level.State();
        _level.Do("""{"op":"paint","prefab":"post","points":[[1,0,1],[11,0,1]],"spacing":2}""");
        Assert.Equal([1f, 3, 5, 7, 9, 11], Copies().Select(pose => pose.Position.X));
        Assert.True(_level.Host.Editor.Undo(_level.Session).Ok);
        Assert.Equal(before, _level.State());
    }

    [Fact]
    public void WidthAndChanceSpreadThemAndNobodyStandsPastAnEdge()
    {
        Box("floor", "[0,-1,0]", "[20,0,4]");
        // Five rows from 4 m before the middle to 4 m behind it, and the floor ends after 3 and 1.
        _level.Do("""{"op":"paint","prefab":"post","points":[[1,0,1],[9,0,1]],"spacing":2,"width":8}""");
        Assert.Equal(5 * 2, Copies().Count);
        Assert.All(Copies(), pose => Assert.InRange(pose.Position.Z, 0, 4));

        _level.Do("""{"op":"paint","prefab":"bush","points":[[1,0,2],[19,0,2]],"spacing":1,"width":2,"chance":1,"on":["floor"]}""");
        var places = Copies("bush").Select(pose => pose.Position).ToList();
        Assert.True(places.Count > 25);
        Assert.Contains(places, place => Math.Abs(place.X - MathF.Round(place.X)) > 0.1f);
        Assert.All(places, place => Assert.All(places.Where(other => (other - place).Length() > 0), other => Assert.True((other - place).Length() > 0.49)));
    }

    [Fact]
    public void GoingBackOverAStrokePlantsNothingTwice()
    {
        _level.Do("""{"op":"paint","prefab":"post","points":[[0,0,0],[10,0,0],[0,0,0]],"spacing":1}""");
        Assert.Equal(11, Copies().Count);
    }

    [Fact]
    public void UpAWallAndBelowACeilingTheyLeadAwayFromIt()
    {
        Box("wall", "[0,0,0]", "[10,10,1]");
        Box("ceiling", "[0,10,0]", "[10,11,10]");
        _level.Do("""{"op":"paint","prefab":"post","points":[[5,1,1],[5,9,1]],"spacing":2}""");
        Assert.Equal(5, Copies().Count);
        Assert.All(Copies(), pose =>
        {
            Assert.Equal(1, UpOf(pose).Z, 5);
            Assert.Equal(1, pose.DirectionToWorld(new Double3(0, 0, -1)).Y, 5); // Its north is up.
        });
        _level.Do("""{"op":"paint","prefab":"bush","points":[[2,10,5],[8,10,5]],"spacing":2}""");
        Assert.Equal(4, Copies("bush").Count);
        Assert.All(Copies("bush"), pose => Assert.Equal(-1, UpOf(pose).Y, 5));
        _level.Do("""{"op":"paint","prefab":"bush","points":[[2,5,1]],"upright":true}""");
        Assert.Equal(1, UpOf(Copies("bush")[^1]).Y, 5);
    }

    [Fact]
    public void AStrokeGoesUpAStep_AndOverAHill()
    {
        Box("low", "[0,-1,0]", "[5,0,5]");
        Box("high", "[5,-1,0]", "[10,1,5]");
        _level.Do("""{"op":"paint","prefab":"post","points":[[1,0,2],[4.9,0,2],[5.1,1,2],[9,1,2]],"spacing":1}""");
        Assert.True(Copies().Count > 7);
        Assert.All(Copies(), pose => Assert.Equal(pose.Position.X < 5 ? 0 : 1, pose.Position.Y, 4));

        _level.Do("""[{"op":"create_ground","name":"land","position":[100,0,0]},{"op":"shape_ground","ground":"land","how":"raise","points":[[100,0,0]],"size":30,"strength":6}]""");
        _level.Do("""{"op":"paint","prefab":"bush","points":[[80,0,0],[120,0,0]],"spacing":2,"on":["land"]}""");
        var land = Document.GroundOf(Assert.Single(Document.FindByName("land")))!;
        Assert.True(Copies("bush").Max(pose => pose.Position.Y) > 5);
        Assert.All(Copies("bush"), pose =>
        {
            var under = land.Under(pose.Position)!.Value;
            Assert.Equal(under.Position.Y, pose.Position.Y, 1e-3f);
            Assert.Equal(1, Double3.Dot(UpOf(pose), under.Direction), 3);
        });
    }

    [Fact]
    public void ItLooksThroughCopiesOfTheSamePrefabAndCanBeToldOtherwise()
    {
        Box("floor", "[-5,-1,-5]", "[5,0,5]");
        _level.Do("""{"op":"place_copy","prefab":"post","position":[0,0,0],"name":"old"}""");
        // A copy of its own is not in the way, and one of another prefab is stood on. A place in the air stays where it is.
        _level.Do("""{"op":"paint","prefab":"post","points":[[3,0,3]]}""");
        _level.Do("""{"op":"paint","prefab":"bush","points":[[0.05,1.01,0]]}""");
        Assert.Equal(1, Copies("bush")[^1].Position.Y, 4);
        _level.Do("""{"op":"paint","prefab":"post","points":[[0,3,0]],"on":["old"]}""");
        Assert.Equal(1, Copies()[^1].Position.Y, 4);
        _level.Do("""{"op":"paint","prefab":"post","points":[[0,3,0]],"on":["floor"]}""");
        Assert.Equal(0, Copies()[^1].Position.Y, 4);

        // What is hidden cannot be painted on.
        var strokes = _level.Host.Packet.GetSingleton<IStrokes>();
        var floor = Document.IdOf(Assert.Single(Document.FindByName("floor")));
        Assert.True(strokes.CanPaintOn(Document, floor, "prefabs/post.prefab"));
        _level.Do("""{"op":"arrange","objects":["floor"],"hidden":true}""");
        Assert.False(strokes.CanPaintOn(Document, floor, "prefabs/post.prefab"));
        Assert.False(strokes.CanPaintOn(Document, Document.IdOf(Assert.Single(Document.FindByName("old"))), "prefabs/post.prefab"));
        Assert.True(strokes.CanPaintOn(Document, Document.IdOf(Assert.Single(Document.FindByName("old"))), "prefabs/bush.prefab"));
    }

    [Theory]
    [InlineData("unknown_prefab", """{"op":"paint","prefab":"nothing","points":[[0,0,0]]}""")]
    [InlineData("out_of_range", """{"op":"paint","prefab":"post","points":[]}""")]
    [InlineData("out_of_range", """{"op":"paint","prefab":"post","points":[[0,0,0],[1,0,0]],"spacing":0}""")]
    [InlineData("out_of_range", """{"op":"paint","prefab":"post","points":[[0,0,0],[1,0,0]],"chance":2}""")]
    [InlineData("too_many", """{"op":"paint","prefab":"post","points":[[0,0,0],[1000,0,0]],"spacing":0.1}""")]
    public void WhatCannotBePaintedChangesNothing(string code, string json)
    {
        Assert.Equal(code, _level.Fail(json).Code);
    }

    [Fact]
    public void ThePlanIsWhatIsBuilt()
    {
        Box("floor", "[-10,-1,-10]", "[10,0,10]");
        var stroke = new Stroke(new Brush("prefabs/post.prefab", 1, 3, 0.7f), [new Vector3(-8, 0, 0), new Vector3(8, 0, 3)]);
        var plan = _level.Host.Packet.GetSingleton<IStrokes>().Plan(Document, stroke);
        _level.Do("""{"op":"paint","prefab":"post","points":[[-8,0,0],[8,0,3]],"spacing":1,"width":3,"chance":0.7,"group":"stroke"}""");
        Assert.Equal(plan.ToArray(), Copies().ToArray());
        Assert.Equal(plan.Length, Document.MembersOf(Assert.Single(Document.FindByName("stroke"))).Count);
    }

    /// <summary>The limits are far away from what it takes, so that they only notice when something is done once for each pair.</summary>
    [Fact]
    public void AStrokeOf500CopiesOnLargeGroundStaysCheap()
    {
        _level.Do("""{"op":"create_ground","name":"land","size":[512,512]}""");
        var stroke = new Stroke(new Brush("prefabs/post.prefab", 1, 4, 0.5f), [new Vector3(5, 0, 5), new Vector3(45, 0, 50), new Vector3(8, 0, 90)]);
        var strokes = _level.Host.Packet.GetSingleton<IStrokes>();
        Assert.InRange(strokes.Plan(Document, stroke).Length, 400, 600);
        Time("the next previews, each", () => { for (var i = 0; i < 20; i++) { strokes.Plan(Document, stroke with { Seed = i }); } }, 20 * 250, 4_000, 20);
        Time("paint them", () => _level.Do("""{"op":"paint","prefab":"post","points":[[5,0,5],[45,0,50],[8,0,90]],"spacing":1,"width":4,"chance":0.5}"""), 5000, 170_000);

        void Time(string what, Action action, double most, long kilobytes, int times = 1)
        {
            var clock = Stopwatch.StartNew();
            var work = Measured.Bytes(action) / times;
            var took = clock.Elapsed.TotalMilliseconds;
            _output.WriteLine($"{what}: {took / times:0.0} ms, {work / 1000} kB");
            Assert.True(work / 1000 <= kilobytes, $"{what}: {work / 1000} kB, and it should be at most {kilobytes}.");
            Measured.Under(most, took, what);
        }
    }

    [Fact]
    public void AxesBecomeTheRotationThatHasThem()
    {
        var random = new Random(5);
        for (var i = 0; i < 1000; i++)
        {
            var (up, east) = (Any(), Any());
            var pose = new Pose(Vector3.Zero, Pose.RotationFromAxes(up, east));
            Assert.InRange((pose.DirectionToWorld(new Double3(0, 1, 0)) - up.Normalized()).Length, 0, 1e-5);
            Assert.InRange(Math.Abs(Double3.Dot(pose.DirectionToWorld(new Double3(0, 0, 1)), east)), 0, 1e-5);
            Assert.True(Double3.Dot(pose.DirectionToWorld(new Double3(1, 0, 0)), east) > 0);
        }

        Assert.Equal(Quaternion.Identity, Pose.RotationFromAxes(new Double3(0, 1, 0), new Double3(1, 0, 0)));

        Double3 Any()
        {
            return new Double3(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5);
        }
    }
}
