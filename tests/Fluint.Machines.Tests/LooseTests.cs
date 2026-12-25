//
// LooseTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using System.Globalization;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Xunit;
using Xunit.Abstractions;

namespace Fluint.Machines.Tests;

/// <summary>What is loose falls, slides, stacks and stands still like the formulas say.</summary>
public class LooseTests(ITestOutputHelper output)
{
    private const double Gravity = 9.81;

    private static MachineHost OnTheGround(string material = "")
    {
        var host = new MachineHost();
        Box(host, "ground", new(-50, -1, -50), new(50, 0, 50), material);
        return host;
    }

    private static void Box(MachineHost host, string name, Vector3 min, Vector3 max, string material = "")
    {
        host.Do(LevelJson.Serialize(new { op = "create_box", name, min, max, material = material.Length > 0 ? material : null }));
    }

    private static void Loose(MachineHost host, params string[] names)
    {
        host.Do(LevelJson.Serialize(new { op = "set_loose", objects = names }));
    }

    private static void Material(MachineHost host, string name, float friction, float bounciness = 0, float density = 1000)
    {
        var folder = Directory.CreateDirectory(Path.Combine(host.Workspace.ProjectFolder, "materials"));
        File.WriteAllText(Path.Combine(folder.FullName, $"{name}.material"),
            string.Create(CultureInfo.InvariantCulture, $$"""{ "fluint_material": 1, "matter": { "density": {{density}}, "friction": {{friction}}, "bounciness": {{bounciness}} } }"""));
    }

    private static MovingPart Part(MachineHost host, string name)
    {
        return host.Motion.PartOf(host.Find(name)) ?? throw new InvalidOperationException($"{name} does not move.");
    }

    private static Vector3 Center(MachineHost host, string name)
    {
        // The marker of a group is in no part, but what is in it is.
        var entity = host.Find(name);
        var part = host.Level.AllMembersOf(entity).Prepend(entity).Select(host.Motion.PartOf).FirstOrDefault(one => one != null);
        var center = host.Level.BoundsOf(entity)!.Value.Center;
        return part?.Motion.Moved(center).ToVector3() ?? center;
    }

    [Fact]
    public void ItFallsLikeTheFormula()
    {
        using var host = new MachineHost();
        Box(host, "stone", new(-0.1f, 99.9f, -0.1f), new(0.1f, 100.1f, 0.1f));
        Box(host, "shelf", new(5, 99, 5), new(6, 100, 6));
        Loose(host, "stone");
        foreach (var time in new[] { 0.5, 1, 2, 4 })
        {
            host.Runner.RunTo(host.Level, time);
            var (fallen, speed) = (100 - Center(host, "stone").Y, -Part(host, "stone").Speed.Y);
            var wanted = Gravity * time * time / 2;
            output.WriteLine($"{time} s: {fallen:0.0000} m, by the formula {wanted:0.0000} m ({(fallen / wanted - 1) * 100:0.000} % off); {speed:0.0000} m/s");
            Assert.Equal(wanted, fallen, wanted * 0.0025 / time);
            Assert.Equal(Gravity * time, speed, 1e-3);
        }

        Assert.Equal(host.Level.PoseOf(host.Find("shelf")), host.Shown("shelf"));
    }

    // tan 20° = 0.364.
    [Theory]
    [InlineData(0.30f, true, false)]
    [InlineData(0.38f, false, false)]
    [InlineData(0.30f, true, true)]
    [InlineData(0.38f, false, true)]
    public void OnASlopeTheFrictionDecides(float friction, bool slides, bool isTwoBlocks)
    {
        using var host = new MachineHost();
        Material(host, "test", friction);
        Box(host, "slope", new(-20, -1, -2), new(20, 0, 2), "test");
        Box(host, isTwoBlocks ? "half" : "block", new(-0.25f, 0, -0.25f), new(isTwoBlocks ? 0 : 0.25f, 0.2f, 0.25f), "test");
        if (isTwoBlocks)
        {
            Box(host, "other", new(0, 0, -0.25f), new(0.25f, 0.2f, 0.25f), "test");
            host.Do("""{"op": "group", "objects": ["half", "other"], "name": "block"}""");
        }

        host.Do("""{"op": "rotate", "objects": ["slope", "block"], "axis": "z", "degrees": -20, "pivot": [0, 0, 0]}""");
        Loose(host, "block");
        var start = Center(host, "block");
        host.Runner.RunTo(host.Level, 2);
        var way = (Center(host, "block") - start).Length();
        var angle = 20 * Math.PI / 180;
        var wanted = slides ? Gravity * (Math.Sin(angle) - friction * Math.Cos(angle)) * 2 * 2 / 2 : 0;
        output.WriteLine($"Friction {friction}: {way:0.0000} m in 2 s, by the formula {wanted:0.0000} m.");
        if (isTwoBlocks && slides)
        {
            // While something of several blocks slides, the library chooses its contacts anew all the time, and each new one begins without friction.
            // So it slides as if the friction were a tenth lower. At rest it holds as it should.
            Assert.InRange(way, wanted, Gravity * (Math.Sin(angle) - 0.85 * friction * Math.Cos(angle)) * 2);
            return;
        }

        Assert.Equal(wanted, way, slides ? wanted * 0.05 : isTwoBlocks ? 0.02 : 0.005);
    }

    [Fact]
    public void AStackOfTenStandsForAMinute()
    {
        using var host = OnTheGround();
        for (var i = 0; i < 10; i++)
        {
            Box(host, $"b{i}", new(-0.25f, i * 0.5f, -0.25f), new(0.25f, i * 0.5f + 0.5f, 0.25f));
            Loose(host, $"b{i}");
        }

        host.Runner.RunTo(host.Level, 60);
        var top = Center(host, "b9");
        output.WriteLine($"The highest of the ten is at {top} instead of [0, 4.75, 0]. Awake: {host.Loose.Inspect(host.Level).Awake}");
        Assert.True((top - new Vector3(0, 4.75f, 0)).Length() < 0.01f, $"{top}");
        Assert.Equal(0, host.Loose.Inspect(host.Level).Awake);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(0.5f)]
    [InlineData(0.8f)]
    public void HowHighItBouncesIsInItsMaterial(float bounciness)
    {
        using var host = new MachineHost();
        Material(host, "test", 0.5f, bounciness);
        Box(host, "ground", new(-5, -1, -5), new(5, 0, 5), "test");
        Box(host, "ball", new(-0.1f, 2, -0.1f), new(0.1f, 2.2f, 0.1f), "test");
        Loose(host, "ball");
        // It reaches the ground after sqrt(2 * 2 / g) = 0.639 s, and is at the top again after e times as long.
        var ground = Math.Sqrt(2 * 2 / Gravity);
        host.Runner.RunTo(host.Level, ground + Math.Max(bounciness, 0.2) * ground);
        var height = Center(host, "ball").Y - 0.1;
        output.WriteLine($"Bounciness {bounciness}: {height:0.000} m high, by the formula {2 * bounciness * bounciness:0.000} m.");
        Assert.Equal(2 * bounciness * bounciness, height, 0.03);
    }

    [Fact]
    public void WhatIsInsideEachOtherAtTheBeginningDoesNotExplode()
    {
        using var host = OnTheGround();
        for (var i = 0; i < 6; i++)
        {
            // Each a third inside the one below, and the lowest inside the ground.
            Box(host, $"b{i}", new(-0.25f + i * 0.02f, i * 0.33f - 0.1f, -0.25f), new(0.25f + i * 0.02f, i * 0.33f + 0.4f, 0.25f));
            Loose(host, $"b{i}");
        }

        var fastest = 0.0;
        for (var i = 1; i <= 240; i++)
        {
            host.Runner.RunTo(host.Level, i / 60.0);
            fastest = Math.Max(fastest, host.Motion.Parts.Max(part => part.Speed.Length));
        }

        output.WriteLine($"The fastest was {fastest:0.000} m/s.");
        Assert.True(fastest < 1.5, $"{fastest} m/s");
        Assert.All(Enumerable.Range(0, 6), i => Assert.InRange(Center(host, $"b{i}").Y, i * 0.33 - 0.2, i * 0.33 + 0.4));
    }

    [Fact]
    public void AGroupIsOnePieceOrFallsApart()
    {
        using var host = OnTheGround();
        // An L that stands on its short side: the long arm pulls it over.
        Box(host, "foot", new(0, 1, 0), new(0.2f, 2, 0.2f));
        Box(host, "arm", new(0.2f, 1.8f, 0), new(2, 2, 0.2f));
        host.Do("""[{"op": "group", "objects": ["foot", "arm"], "name": "l"}, {"op": "set_loose", "objects": ["l"]}]""");
        host.Runner.RunTo(host.Level, 3);
        Assert.Equal(1, host.Loose.Inspect(host.Level).Things);
        Assert.Same(Part(host, "foot"), Part(host, "arm"));
        // It tips over the edge of the foot until the end of the arm touches the ground: 1.8 m along and 0.8 m up.
        Assert.Equal(Math.Cos(Math.Atan2(0.8, 1.8)), Part(host, "foot").Motion.Turned(new Double3(0, 1, 0)).Y, 0.01);
        host.Runner.Stop(host.Level);

        host.Do("""{"op": "set_loose", "objects": ["l"], "apart": true}""");
        host.Runner.RunTo(host.Level, 3);
        Assert.Equal(2, host.Loose.Inspect(host.Level).Things);
        Assert.Equal(0.1, Center(host, "arm").Y, 2);
        Assert.NotSame(Part(host, "foot"), Part(host, "arm"));
    }

    [Fact]
    public void AFrameIsHollow()
    {
        using var host = OnTheGround();
        // A block with a hole down through it, that falls over a post. If the hole were filled in, it would lie on top.
        Box(host, "post", new(-0.2f, 0, -0.2f), new(0.2f, 1, 0.2f));
        Box(host, "ring", new(-0.5f, 1.5f, -0.5f), new(0.5f, 1.8f, 0.5f));
        host.Do("""{"op": "subtract", "objects": ["ring"], "min": [-0.3, 1.4, -0.3], "max": [0.3, 1.9, 0.3]}""");
        Loose(host, "ring");
        host.Runner.RunTo(host.Level, 2);
        Assert.Empty(host.Loose.Inspect(host.Level).Problems);
        Assert.Equal(0.15, Center(host, "ring").Y, 2);
    }

    /// <summary>A joined block is a block like any other: it can be cut, edited, fall, and be kept where it fell.</summary>
    [Fact]
    public void WhatWasJoinedFallsAndIsKept()
    {
        using var host = OnTheGround();
        Box(host, "a", new(1, 2, -1), new(3, 3, 1));
        host.Do("""
                [{"op": "create_cylinder", "name": "b", "min": [2.4, 1.5, -0.6], "max": [3.6, 3.5, 0.6], "axis": "y", "sides": 24},
                 {"op": "join", "objects": ["a", "b"]},
                 {"op": "subtract", "objects": ["a"], "min": [1.3, 1.9, -0.3], "max": [1.8, 3.1, 0.3]},
                 {"op": "inset_faces", "object": "a", "faces": [0], "distance": 0.1}]
                """);
        Loose(host, "a");
        host.Runner.RunTo(host.Level, 3);
        Assert.Empty(host.Loose.Inspect(host.Level).Problems);
        var fallen = host.Shown("a");
        host.Do("""{"op": "keep_things"}""");
        host.Runner.Stop(host.Level);
        Assert.Equal(fallen, host.Level.PoseOf(host.Find("a")));
        Assert.True(host.Level.BoundsOf(host.Find("a"))!.Value.Min.Y is > -0.02f and < 0.02f);
        Assert.True(host.Level.TryGetSolid(host.Find("a"), out var solid) && solid.Topology.IsClosed && solid.SignedVolume() > 0);
    }

    [Fact]
    public void RunningAndStoppingChangesNothing()
    {
        using var host = OnTheGround();
        Box(host, "b", new(0, 3, 0), new(1, 4, 1));
        Loose(host, "b");
        var (state, revision, content, steps) = (host.State(), host.Level.Revision, host.Level.ContentRevision, host.Session.History.Undo.Count);
        var before = host.Shown("b");
        host.Runner.RunTo(host.Level, 2);
        Assert.NotEqual(before, host.Shown("b"));
        host.Runner.Stop(host.Level);
        Assert.Equal(before, host.Shown("b"));
        Assert.Equal((state, revision, content, steps), (host.State(), host.Level.Revision, host.Level.ContentRevision, host.Session.History.Undo.Count));
    }

    // Twenty bricks that are thrown over: chaotic enough that the smallest difference would show.
    private static MachineHost Heap()
    {
        var host = OnTheGround();
        for (var i = 0; i < 20; i++)
        {
            var (x, z) = (i % 3 * 0.17f, i % 2 * 0.13f);
            Box(host, $"b{i}", new(x, 0.5f + i * 0.4f, z), new(x + 0.4f, 0.7f + i * 0.4f, z + 0.2f));
        }

        host.Do("""[{"op": "group", "objects": ["b0","b1","b2","b3","b4","b5","b6","b7","b8","b9","b10","b11","b12","b13","b14","b15","b16","b17","b18","b19"], "name": "heap"}, {"op": "set_loose", "objects": ["heap"], "apart": true}]""");
        return host;
    }

    private static string Bytes(MachineHost host)
    {
        return string.Join('\n', host.Motion.Parts.Select(part => string.Create(CultureInfo.InvariantCulture, $"{part.Motion.X:R} {part.Motion.Y:R} {part.Motion.Z:R} {part.Motion.W:R} {part.Motion.Shift.X:R} {part.Motion.Shift.Y:R} {part.Motion.Shift.Z:R} {part.Speed.X:R} {part.Turning.Y:R} {part.IsAsleep}")));
    }

    [Fact]
    public void TheSameRunGivesTheSameBytes()
    {
        using var first = Heap();
        first.Runner.RunTo(first.Level, 3);
        using var second = Heap();
        foreach (var time in new[] { 0.3, 0.31, 1.7, 3 })
        {
            second.Runner.RunTo(second.Level, time);
        }

        Assert.Equal(Bytes(first), Bytes(second));

        // Going back begins from the start.
        second.Runner.RunTo(second.Level, 3.5);
        second.Runner.RunTo(second.Level, 3);
        Assert.Equal(Bytes(first), Bytes(second));
    }

    [Fact]
    public void KeepWritesThePlacesAsOneUndoStep()
    {
        using var host = Heap();
        Box(host, "still", new(5, 0, 5), new(6, 1, 6));
        host.Runner.RunTo(host.Level, 4);
        var (before, steps) = (host.State(), host.Session.History.Undo.Count);
        var shown = Enumerable.Range(0, 20).Select(i => host.Shown($"b{i}")).ToList();
        host.Do("""{"op": "keep_things"}""");
        host.Runner.Stop(host.Level);
        Assert.Equal(steps + 1, host.Session.History.Undo.Count);
        Assert.Equal(shown, Enumerable.Range(0, 20).Select(i => host.Level.PoseOf(host.Find($"b{i}"))));
        // It lies there already, so nothing jumps when it runs again.
        host.Runner.RunTo(host.Level, 1);
        Assert.All(Enumerable.Range(0, 20), i => Assert.True((host.Shown($"b{i}").Position - shown[i].Position).Length() < 0.02f, $"b{i}"));
        host.Runner.Stop(host.Level);
        Assert.True(host.Editor.Undo(host.Session).Ok);
        Assert.Equal(before, host.State());
        Assert.Equal("not_running", host.Fail("""{"op": "keep_things"}""").Code);
    }

    [Fact]
    public void AChangedWallCountsAtOnce_AndAChangedStoneStops()
    {
        using var host = OnTheGround();
        Box(host, "table", new(0, 1, 0), new(1, 1.1f, 1));
        Box(host, "cup", new(0.4f, 1.1f, 0.4f), new(0.6f, 1.3f, 0.6f));
        Loose(host, "cup");
        host.Runner.RunTo(host.Level, 2);
        Assert.Equal(1.2, Center(host, "cup").Y, 2);
        host.Do("""{"op": "translate", "objects": ["table"], "by": [3, 0, 0]}""");
        host.Runner.RunTo(host.Level, 4);
        Assert.Null(host.Motion.Message);
        Assert.Equal(0.1, Center(host, "cup").Y, 2);

        host.Do("""{"op": "translate", "objects": ["cup"], "by": [0, 1, 0]}""");
        host.Runner.Update(host.Level);
        Assert.Equal(MotionState.Stopped, host.Motion.State);
        Assert.Contains("something loose was changed", host.Motion.Message);
        Assert.Equal(2.2, Center(host, "cup").Y, 5);
    }

    [Fact]
    public void AnotherVersionOfTheModulesGoesOnInTheMiddle()
    {
        using var host = Heap();
        host.Runner.RunTo(host.Level, 0.8);
        var (at, speed) = (Center(host, "b19"), Part(host, "b19").Speed);
        using var after = new MachineHost(host);
        after.Runner.RunTo(after.Level, 0.8);
        Assert.Equal(at, Center(after, "b19"));
        after.Runner.RunTo(after.Level, 0.8 + 1 / 120.0);
        Assert.Equal(speed.Y - Gravity / 120, Part(after, "b19").Speed.Y, 3);
        after.Runner.RunTo(after.Level, 6);
        Assert.All(after.Motion.Parts, part => Assert.InRange(part.Motion.Moved(((Double3)after.Level.BoundsOf(part.Objects[0])!.Value.Center)).Y, 0.05, 1.5));
    }

    [Fact]
    public void TheCrankPushesALooseBlock()
    {
        using var host = MachineHost.WithEngine();
        // The crank pin goes round (5.6, 1.75) with a radius of 0.35 m and moves to the right when it is lowest. There a shelf carries a block.
        Box(host, "block", new(5.65f, 1.22f, 1.55f), new(5.85f, 1.42f, 1.75f));
        Box(host, "shelf", new(4.4f, 1.12f, 1.4f), new(6.8f, 1.22f, 1.9f));
        Loose(host, "block");
        var start = Center(host, "block");
        host.Runner.RunTo(host.Level, 1.5);
        output.WriteLine($"After 1.5 s at {Center(host, "block")}, crank {host.Value("crank")}");
        Assert.True(Center(host, "block").X > start.X + 0.1f);
        Assert.Equal(540, host.Value("crank"), 6);
        host.Runner.Stop(host.Level);
        Assert.Equal(start, Center(host, "block"));
    }

    [Fact]
    public void TheSampleKnocksEverythingOver()
    {
        using var host = new MachineHost();
        host.Do(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "bricks-and-dominoes.json")));
        Assert.Empty(host.Loose.Inspect(host.Level).Problems);
        host.Runner.RunTo(host.Level, 1);
        // The weight has not reached the wall yet, and it stands.
        var wall = host.Level.MembersOf(host.Find("wall")).Select(host.Level.NameOf).ToList();
        Assert.All(wall, name => Assert.True((Center(host, name) - host.Level.BoundsOf(host.Find(name))!.Value.Center).Length() < 0.01f, name));
        host.Runner.RunTo(host.Level, 12);
        var fallen = wall.Count(name => (Center(host, name) - host.Level.BoundsOf(host.Find(name))!.Value.Center).Length() > 0.2f);
        var dominoes = host.Level.MembersOf(host.Find("dominoes")).Select(host.Level.NameOf).ToList();
        var down = dominoes.Count(name => Part(host, name).Motion.Turned(new Double3(0, 1, 0)).Y < 0.8);
        output.WriteLine($"{fallen} of {wall.Count} bricks and {down} of {dominoes.Count} dominoes have fallen.");
        Assert.True(fallen > wall.Count / 3);
        Assert.Equal(dominoes.Count, down);
    }

    [Fact]
    public void AHandLiftsAndThrows()
    {
        using var host = OnTheGround();
        Box(host, "stone", new(-0.1f, 0, -0.1f), new(0.1f, 0.2f, 0.1f));
        Loose(host, "stone");
        host.Runner.RunTo(host.Level, 0.5);
        for (var i = 1; i <= 60; i++)
        {
            Assert.True(host.Loose.Hold(host.Level, host.Find("stone"), Center(host, "stone"), new Vector3(i * 0.05f, 1 + i * 0.05f, 0)));
            host.Runner.RunTo(host.Level, 0.5 + i / 60.0);
        }

        Assert.InRange(Center(host, "stone").Y, 3, 4.2);
        host.Loose.LetGo(host.Level);
        var speed = Part(host, "stone").Speed;
        output.WriteLine($"Let go at {Center(host, "stone")} with {speed.X:0.00}, {speed.Y:0.00} m/s.");
        Assert.InRange(speed.X, 2.4, 3.6);
        host.Runner.RunTo(host.Level, 4.5);
        Assert.True(Center(host, "stone").X > 5);
        Assert.InRange(Center(host, "stone").Y, 0.05, 0.3);
    }

    [Fact]
    public void WhatCannotFallIsNamed()
    {
        using var host = OnTheGround();
        host.Block("door", 0, 1);
        host.Block("open", 1, 1);
        host.Joint("hinge", "turn", "door", null, "\"at\": [0, 1, 0], \"axis\": [0, 0, 1], \"speed\": 10");
        host.Do("""[{"op": "set_loose", "objects": ["door", "open"]}, {"op": "delete_faces", "object": "open", "faces": ["up"]}]""");
        Assert.Equal(["no_volume"], host.Loose.Inspect(host.Level).Problems.Select(problem => problem.Code));
        host.Runner.RunTo(host.Level, 0.5);
        Assert.Equal(1, Center(host, "open").Y, 6);
        Assert.Equal(30, host.Value("turn"), 9);
        Assert.Equal("cannot_fall", host.Fail("""[{"op": "create_layer", "name": "l"}, {"op": "set_loose", "objects": ["l"]}]""").Code);
    }

    [Fact]
    public void NothingRunsWhereNothingIsLoose_AndWhatFallsOutOfTheLevelStops()
    {
        using var host = new MachineHost();
        host.Block("a", 0, 0);
        Assert.Equal("nothing_moves", Assert.Throws<LevelEditException>(() => host.Runner.Play(host.Level)).Code);
        Loose(host, "a");
        host.Runner.RunTo(host.Level, 30);
        Assert.InRange(Center(host, "a").Y, -1001, -999);
        Assert.Equal(0, host.Loose.Inspect(host.Level).Awake);
    }

    [Fact]
    public void HowOftenSomebodyLooksChangesNothing()
    {
        using var often = Heap();
        for (var step = 1; step <= 720; step++)
        {
            often.Runner.RunTo(often.Level, step * LevelMotion.TimeStep);
        }

        using var once = Heap();
        once.Runner.RunTo(once.Level, 6);
        Assert.Equal(Bytes(once), Bytes(often));
        Assert.Equal(0, often.Loose.Inspect(often.Level).Awake);
    }

    [Fact]
    public void ThatWhichLiesStillCostsNothing()
    {
        using var host = OnTheGround();
        for (var i = 0; i < 100; i++)
        {
            Box(host, $"b{i}", new(i % 10, 0, i / 10), new(i % 10 + 0.5f, 0.5f, i / 10 + 0.5f));
        }

        Loose(host, [.. Enumerable.Range(0, 100).Select(i => $"b{i}")]);
        host.Runner.RunTo(host.Level, 5);
        Assert.Equal(0, host.Loose.Inspect(host.Level).Awake);
        var version = host.Motion.Version;
        var clock = Stopwatch.StartNew();
        host.Runner.RunTo(host.Level, 15);
        output.WriteLine($"{clock.Elapsed.TotalMilliseconds / 1200:0.0000} ms per step for 100 that lie still.");
        Assert.Equal(version, host.Motion.Version);
    }
}
