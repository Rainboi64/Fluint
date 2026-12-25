//
// CountTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Editor.Map.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Levels.Tests;
using Xunit;
using static Fluint.Editor.Map.Tests.MapDriver;

namespace Fluint.Editor.Map.Tests;

/// <summary>N, and then scrolling or digits: how many corners what is drawn has.</summary>
public class CountTests
{
    private const LevelView Space = LevelView.Perspective;

    private static Vector3 V(float x, float y, float z)
    {
        return new Vector3(x, y, z);
    }

    private static MapDriver Tool(BlockTool? tool = null)
    {
        var map = new MapDriver(tools: [new SelectTool(), tool ?? new BlockTool(), new ElementTool()]);
        map.Session.Grid = new LevelGrid(0.5f, true);
        map.Press(Key.B);
        return map;
    }

    private static Solid SolidOf(MapDriver map, string name)
    {
        Assert.True(map.Document.TryGetSolid(Assert.Single(map.Document.FindByName(name)), out var solid));
        return solid;
    }

    /// <summary>That it is closed, looks outwards everywhere, and that nothing is left open.</summary>
    private static double Volume(MapDriver map, string name)
    {
        var solid = SolidOf(map, name);
        var report = map.Host.Packet.GetSingleton<ILevelQueries>().Validate(solid);
        Assert.True(report.IsClosed && report.Problems.Length == 0, string.Join("; ", report.Problems));
        Assert.Empty(map.Host.Packet.GetSingleton<ILevelChecker>().Check(map.Document).Findings);
        Assert.Null(map.Session.History.Transaction);
        Assert.True(solid.SignedVolume() > 0);
        return solid.SignedVolume();
    }

    /// <summary>How much of its rectangle a shape with so many corners covers.</summary>
    private static double Part(int corners)
    {
        var points = EvenOutline.Of(corners);
        return Math.Abs(Enumerable.Range(0, points.Length).Sum(i => points[i].X * points[(i + 1) % points.Length].Y - points[(i + 1) % points.Length].X * points[i].Y)) / 2;
    }

    private static void Finish(MapDriver map)
    {
        map.Press(Key.Enter);
        map.Frame();
    }

    private static void Release(MapDriver map)
    {
        map.Input.Release(MouseButton.Left);
        map.Frame(2);
    }

    [Theory]
    [InlineData(LevelView.Top)]
    [InlineData(LevelView.Front)]
    [InlineData(LevelView.Left)]
    public void InTheMiddleOfADragScrollingChangesTheNumber(LevelView view)
    {
        using var map = Tool();
        var flat = map.Map.ViewOf(view.Id())!;
        map.Hold(map.On(view, Vector3.Zero), map.On(view, flat.Right * 3 + flat.Up * 2));
        map.Press(Key.N);
        map.Wheel(2); // 6
        map.Input.MouseLocation = map.On(view, flat.Right * 4 + flat.Up * 2); // The mouse still says how large.
        map.Frame();
        Assert.Empty(map.Document.Objects());
        Release(map);

        Assert.Equal(8 * Part(6), Volume(map, "block-1"), 3);
        Assert.Equal(8, SolidOf(map, "block-1").Faces.Length);
        var size = map.Bounds("block-1").Size;
        Assert.Equal(4, Math.Abs(Vector3.Dot(size, flat.Right)), 3);
        Assert.Equal(2, Math.Abs(Vector3.Dot(size, flat.Up)), 3);
        Assert.Single(map.Session.History.Undo);

        // It goes on while the block can be adjusted, and is still one step.
        map.Wheel(-3);
        Assert.Equal(5, SolidOf(map, "block-1").Faces.Length); // A triangle.
        Assert.Equal(8 * Part(3), Volume(map, "block-1"), 3);
        Assert.Single(map.Session.History.Undo);
        map.Press(Key.LeftSuper, Key.Z);
        Assert.Empty(map.Document.Objects());
        map.Press(Key.LeftSuper, Key.LeftShift, Key.Z);
        Assert.Equal(8 * Part(3), Volume(map, "block-1"), 3);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(8)]
    [InlineData(12)]
    [InlineData(128)]
    public void DigitsAreExact_InAFlatViewAndIn3D(int corners)
    {
        using var map = Tool();
        map.Drag(LevelView.Top, V(0, 0, 0), V(2, 0, 1));
        map.Press(Key.N);
        Type(map, corners);
        var name = corners == 4 ? "box-1" : "block-1";
        Near(new LevelBounds(V(0, 0, 0), V(2, 1, 1)), map.Bounds(name));
        Assert.Equal(2 * Part(corners), Volume(map, name), 3);
        Finish(map);

        map.Drag(Space, V(-3, 0, -2), V(-1, 0, 0));
        Assert.True(map.Map.Transform.IsRunning);
        map.Wheel(3); // The height.
        map.Press(Key.N);
        Type(map, corners);
        Finish(map);
        name = corners == 4 ? "box-2" : "block-2";
        Near(new LevelBounds(V(-3, 0, -2), V(-1, 1.5f, 0)), map.Bounds(name));
        Assert.Equal(6 * Part(corners), Volume(map, name), 3);
        Assert.Equal(2, map.Session.History.Undo.Count);
    }

    private static void Type(MapDriver map, int number)
    {
        foreach (var digit in number.ToString())
        {
            map.Press(Key.D0 + (digit - '0'));
        }
    }

    [Fact]
    public void WhilePullingScrollingIsForTheNumberUntilNIsPressedAgain_AndTheMouseForTheHeight()
    {
        using var map = Tool();
        map.Drag(Space, V(0, 0, 0), V(2, 0, 2));
        map.Wheel(2); // 1 m
        map.Press(Key.N);
        map.Wheel(4);
        Assert.Equal(1, map.Bounds("block-1").Size.Y, 4);
        Assert.Equal(10, SolidOf(map, "block-1").Faces.Length);
        map.Input.MouseLocation += new Vector2(0, -60);
        map.Frame();
        var pulled = map.Bounds("block-1").Size.Y;
        Assert.True(pulled > 1.2f, $"{pulled}");
        map.Press(Key.N);
        map.Press(Key.N);
        map.Press(Key.D2);
        Assert.Equal(2, map.Bounds("block-1").Size.Y, 4);
        Finish(map);
        Assert.Equal(8 * Part(8), Volume(map, "block-1"), 3);
        Assert.Single(map.Session.History.Undo);

        // Now scrolling is for the view again.
        var camera = map.Session.Cameras["2"];
        map.Wheel(1);
        Assert.NotEqual(camera, map.Session.Cameras["2"]);
        Assert.Equal(10, SolidOf(map, "block-1").Faces.Length);
    }

    [Fact]
    public void WhatWasSaidInTheDragGoesOnInThePull()
    {
        using var map = Tool();
        map.Hold(map.On(Space, V(0, 0, 0)), map.On(Space, V(2, 0, 2)));
        map.Press(Key.N);
        map.Wheel(1);
        Release(map);
        Assert.True(map.Map.Transform.IsRunning);
        map.Wheel(1);
        map.Input.MouseLocation += new Vector2(0, -60);
        map.Frame();
        Finish(map);
        Assert.Equal(8, SolidOf(map, "block-1").Faces.Length);
        Volume(map, "block-1");
    }

    [Fact]
    public void TheNextBlockIsAPlainOne()
    {
        using var map = Tool();
        map.Drag(LevelView.Top, V(0, 0, 0), V(1, 0, 1));
        map.Press(Key.N);
        map.Wheel(3);
        map.Drag(LevelView.Top, V(2, 0, 2), V(3, 0, 3));
        Assert.Equal(7 + 2, SolidOf(map, "block-1").Faces.Length);
        Assert.Equal(6, SolidOf(map, "box-1").Faces.Length);
        map.Wheel(1); // The depth, like always.
        Assert.Equal(1.5f, map.Bounds("box-1").Size.Y, 4);
    }

    [Fact]
    public void TheLimitsHold()
    {
        using var map = Tool();
        map.Drag(LevelView.Top, V(0, 0, 0), V(2, 0, 2));
        map.Press(Key.N);
        map.Wheel(-20);
        Assert.Equal(EvenOutline.Of(1).Length + 2, SolidOf(map, "block-1").Faces.Length);
        Type(map, 999);
        Assert.Equal(EvenOutline.Most + 2, SolidOf(map, "block-1").Faces.Length);
        Assert.False(map.Map.Message.IsProblem);
        Assert.Single(map.Session.History.Undo);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(6)]
    [InlineData(128)]
    public void AHoleHasThemToo_InOneStep(int corners)
    {
        using var map = Tool();
        map.Box("a", V(-2, 0, -2), V(2, 1, 2));
        map.Drag(Space, V(-1, 1, -1), V(1, 1, 1));
        map.Press(Key.Minus);
        map.Press(Key.D0);
        map.Press(Key.Period);
        map.Press(Key.D5);
        map.Press(Key.N);
        Type(map, corners);
        Finish(map);
        Assert.Equal(16 - 2 * Part(corners), Volume(map, "a"), 3);
        Assert.Equal(2, map.Session.History.Undo.Count);
        map.Press(Key.LeftSuper, Key.Z);
        Assert.Equal(16, Volume(map, "a"), 3);
    }

    [Fact]
    public void OnASlopeItFillsTheRectangleToo()
    {
        using var map = Tool();
        var made = map.Host.Editor.ExecuteJson(map.Session, """{"op":"create_wedge","name":"a","min":[-2,0,-2],"max":[2,2,2]}""");
        Assert.True(made.Ok, made.Error?.Message);
        map.Frame();
        var solid = SolidOf(map, "a");
        var pose = map.Document.PoseOf(Assert.Single(map.Document.FindByName("a")));
        var slope = solid.Faces.Single(face => solid.Normal(face) is var n && Math.Abs(n.Y) is > 0.1 and < 0.99);
        var outline = solid.Loops(slope)[0];
        var middle = pose.ToWorld(outline.Aggregate(Double3.Zero, (sum, id) => sum + solid.Position(id)) / outline.Length).ToVector3();
        var normal = solid.Normal(slope).ToVector3();
        var up = Vector3.Normalize(Vector3.UnitY - normal * normal.Y);
        var right = Vector3.Cross(up, normal);
        // From where the slope is seen.
        map.Session.Cameras["2"] = new LevelCamera(middle + normal * 9 + right * 2, middle, 60) { View = Space };
        map.Frame();
        map.Drag(Space, middle - right - up * 0.5f, middle + right + up * 0.5f);
        map.Press(Key.N);
        map.Wheel(-1);
        map.Press(Key.N);
        map.Press(Key.N);
        map.Press(Key.D1);
        Finish(map);
        var name = map.Document.Objects().Select(map.Document.NameOf).Single(name => name != "a");
        Volume(map, name);
        Assert.Equal(5, SolidOf(map, name).Faces.Length);
    }

    [Fact]
    public void AShapeWithItsOwnCountChangesThat()
    {
        using var map = Tool();
        map.Map.State.Shape = "create_cylinder";
        map.Drag(LevelView.Top, V(0, 0, 0), V(2, 0, 2));
        map.Press(Key.N);
        Type(map, 7);
        Assert.Equal(9, SolidOf(map, "cylinder-1").Faces.Length);
        map.Wheel(-9);
        Assert.Equal(5, SolidOf(map, "cylinder-1").Faces.Length); // Three is the least.
        Assert.Contains("sides", map.Map.Hint);
        Assert.Single(map.Session.History.Undo);
    }

    [Fact]
    public void WhatWasDrawnWithLinesAndShapesWithoutANumberAreLeftAlone()
    {
        using var map = Tool();
        foreach (var point in new[] { V(0, 0, 0), V(2, 0, 0), V(0, 0, 2), V(0, 0, 0) })
        {
            map.Click(LevelView.Top, point);
        }

        map.Press(Key.N); // The parts, because it has the corners that were drawn.
        Assert.Contains("parts", map.Map.Hint);
        map.Press(Key.N);
        map.Wheel(2); // The depth.
        Assert.Equal(5, SolidOf(map, "block-1").Faces.Length);
        Assert.Equal(2, map.Bounds("block-1").Size.Y, 4);
        Finish(map);

        map.Map.State.Shape = "create_wedge";
        map.Drag(LevelView.Top, V(-3, 0, -3), V(-2, 0, -2));
        map.Press(Key.N);
        Assert.Contains("parts", map.Map.Hint);
        map.Press(Key.N);
        map.Wheel(2);
        Assert.Equal(5, SolidOf(map, "wedge-1").Faces.Length);
    }

    [Fact]
    public void ThePanelChangesItToo()
    {
        var tool = new BlockTool();
        using var map = Tool(tool);
        Assert.Null(tool.CountsOf(map.Map));
        map.Drag(LevelView.Top, V(0, 0, 0), V(2, 0, 2));
        Assert.Equal(4, tool.CountsOf(map.Map)!.Value.Corners);
        tool.Change(map.Map, new BlockCounts(5));
        map.Frame();
        Assert.Equal(7, SolidOf(map, "block-1").Faces.Length);
        Assert.Equal(5, tool.CountsOf(map.Map)!.Value.Corners);
        Assert.Single(map.Session.History.Undo);

        // The handles stretch what it has become.
        map.Drag(LevelView.Top, V(2, 0, 1), V(3, 0, 1));
        Assert.Equal(3, map.Bounds("block-1").Size.X, 3);
        Assert.Equal(6 * Part(5), Volume(map, "block-1"), 3);
    }

    [Fact]
    public void TheSameNumberBuildsNothingAgain()
    {
        using var map = Tool();
        map.Drag(Space, V(0, 0, 0), V(2, 0, 2));
        map.Wheel(2);
        map.Press(Key.N);
        Type(map, 128);
        var version = SolidOf(map, "block-1");
        map.Wheel(3);
        map.Frame(5);
        Assert.Same(version, SolidOf(map, "block-1"));
        Finish(map);
    }

    [Fact]
    public void EditModeWorksAfterwards()
    {
        using var map = Tool();
        map.Drag(LevelView.Top, V(0, 0, 0), V(2, 0, 2));
        map.Press(Key.N);
        map.Wheel(2);
        Finish(map);
        map.Press(Key.V);
        map.Click(LevelView.Top, V(1, 0, 1));
        map.Press(Key.Tab);
        Assert.True(map.Map.Edit.IsOn);
        Volume(map, "block-1");
    }

    [Fact]
    public void TheLineAtTheBottomSaysWhatItDoes()
    {
        using var map = Tool();
        map.Drag(LevelView.Top, V(0, 0, 0), V(2, 0, 2));
        Assert.Contains("N: how many corners", map.Map.Hint);
        map.Press(Key.N);
        Assert.Contains("Scroll or digits: how many corners   N: how many parts", map.Map.Hint);
        map.Press(Key.N);
        Assert.Contains("into how many parts   X, Y, Z: one direction   N: back", map.Map.Hint);
        map.Press(Key.N);
        Assert.Contains("N: how many corners", map.Map.Hint);
    }

    private static void Parts(MapDriver map)
    {
        map.Press(Key.N);
        map.Press(Key.N);
        Assert.Contains("into how many parts", map.Map.Hint);
    }

    [Theory]
    [InlineData(LevelView.Top)]
    [InlineData(LevelView.Front)]
    [InlineData(LevelView.Left)]
    public void ScrollingDividesTheBlock_AllDirectionsOrOne(LevelView view)
    {
        using var map = Tool();
        var flat = map.Map.ViewOf(view.Id())!;
        map.Drag(view, Vector3.Zero, flat.Right * 2 + flat.Up * 2);
        Parts(map);
        map.Wheel(3);
        Assert.Equal((98, 96), (SolidOf(map, "box-1").Vertices.Length, SolidOf(map, "box-1").Faces.Length));
        map.Press(Key.X);
        map.Press(Key.D2);
        Assert.Equal(2 * (2 * 4 + 2 * 4 + 4 * 4), SolidOf(map, "box-1").Faces.Length);
        Assert.Equal([-1, 0, 1], SolidOf(map, "box-1").Vertices.Select(vertex => vertex.Position.X * 2 / map.Bounds("box-1").Size.X).Distinct().Order());
        map.Press(Key.X); // All again.
        map.Wheel(1);
        Assert.Equal(2 * (3 * 5 + 3 * 5 + 5 * 5), SolidOf(map, "box-1").Faces.Length);
        Volume(map, "box-1");
        Assert.Single(map.Session.History.Undo);
        Assert.Equal("create_box", map.Session.History.Undo[0].Label);

        // The handles and the depth go on working, and it stays divided.
        map.Press(Key.N);
        map.Wheel(2);
        Assert.Equal(2, map.Bounds("box-1").Size[(int)flat.Depth], 3);
        Assert.Equal(110, SolidOf(map, "box-1").Faces.Length);
        map.Press(Key.LeftSuper, Key.Z);
        Assert.Empty(map.Document.Objects());
    }

    [Fact]
    public void InTheMiddleOfADragAndWhilePulling()
    {
        using var map = Tool();
        map.Hold(map.On(LevelView.Top, V(0, 0, 0)), map.On(LevelView.Top, V(2, 0, 2)));
        Parts(map);
        map.Wheel(1);
        Release(map);
        Assert.Equal(24, SolidOf(map, "box-1").Faces.Length);
        Assert.Equal("create_box", map.Session.History.Undo[0].Label);
        Finish(map);

        map.Drag(Space, V(-3, 0, -2), V(-1, 0, 0));
        map.Wheel(3);
        Parts(map);
        map.Wheel(1);
        Assert.Equal(24, SolidOf(map, "box-2").Faces.Length);
        Assert.Equal(1.5f, map.Bounds("box-2").Size.Y, 4);
        map.Input.MouseLocation += new Vector2(0, -60);
        map.Frame();
        Assert.True(map.Bounds("box-2").Size.Y > 1.6f);
        Finish(map);
        Volume(map, "box-2");
        Assert.Equal(24, SolidOf(map, "box-2").Faces.Length);
        Assert.Equal(2, map.Session.History.Undo.Count);
        map.Drag(LevelView.Top, V(3, 0, 3), V(4, 0, 4));
        Assert.Equal(6, SolidOf(map, "box-3").Faces.Length); // The next one is in one piece.
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(7)]
    [InlineData(12)]
    [InlineData(128)]
    public void CornersAndPartsGoTogether(int corners)
    {
        using var map = Tool();
        map.Drag(LevelView.Top, V(0, 0, 0), V(3, 0, 2));
        map.Press(Key.N);
        Type(map, corners);
        map.Press(Key.N);
        Type(map, 4);
        Assert.Equal(6 * Part(corners), Volume(map, "block-1"), 3);
        Assert.True(SolidOf(map, "block-1").Faces.Length > 30);
    }

    [Fact]
    public void AHoleIsNotDivided()
    {
        using var map = Tool();
        map.Box("a", V(-2, 0, -2), V(2, 1, 2));
        map.Drag(Space, V(-1, 1, -1), V(1, 1, 1));
        map.Press(Key.Minus);
        map.Press(Key.D0);
        map.Press(Key.Period);
        map.Press(Key.D5);
        map.Press(Key.N);
        Assert.Contains("N: back", map.Map.Hint);
        map.Press(Key.N);
        map.Wheel(-1); // The depth again.
        Finish(map);
        Assert.Equal(12, Volume(map, "a"), 3);
    }

    [Fact]
    public void OnASlopeThePartsFollowTheSlope()
    {
        using var map = Tool();
        var made = map.Host.Editor.ExecuteJson(map.Session, """{"op":"create_wedge","name":"a","min":[-2,0,-2],"max":[2,2,2]}""");
        Assert.True(made.Ok, made.Error?.Message);
        map.Frame();
        var solid = SolidOf(map, "a");
        var pose = map.Document.PoseOf(Assert.Single(map.Document.FindByName("a")));
        var slope = solid.Faces.Single(face => solid.Normal(face) is var n && Math.Abs(n.Y) is > 0.1 and < 0.99);
        var outline = solid.Loops(slope)[0];
        var middle = pose.ToWorld(outline.Aggregate(Double3.Zero, (sum, id) => sum + solid.Position(id)) / outline.Length).ToVector3();
        var normal = solid.Normal(slope).ToVector3();
        var up = Vector3.Normalize(Vector3.UnitY - normal * normal.Y);
        var right = Vector3.Cross(up, normal);
        map.Session.Cameras["2"] = new LevelCamera(middle + normal * 9 + right * 2, middle, 60) { View = Space };
        map.Frame();
        map.Drag(Space, middle - right - up * 0.5f, middle + right + up * 0.5f);
        map.Press(Key.D1);
        Parts(map);
        map.Press(Key.D3);
        Finish(map);
        var name = map.Document.Objects().Select(map.Document.NameOf).Single(name => name != "a");
        Assert.Equal((56, 54), (SolidOf(map, name).Vertices.Length, SolidOf(map, name).Faces.Length)); // Like a box: nothing is cut askew.
        Volume(map, name);
    }

    [Fact]
    public void AThinBlockHasNoMorePartsThanFit()
    {
        using var map = Tool();
        map.Drag(Space, V(0, 0, 0), V(2, 0, 2));
        map.Wheel(1);
        Parts(map);
        Type(map, 32);
        map.Press(Key.N);
        foreach (var key in new[] { Key.D0, Key.Period, Key.D0, Key.D1 })
        {
            map.Press(key); // 1 cm
        }

        Finish(map);
        Assert.False(map.Map.Message.IsProblem, map.Map.Message.Text);
        Assert.Equal(0.01f, map.Bounds("box-1").Size.Y, 4);
        Assert.InRange(SolidOf(map, "box-1").Vertices.Select(vertex => vertex.Position.Y).Distinct().Count(), 4, 6);
        Volume(map, "box-1");
    }

    [Fact]
    public void ThePanelDividesIt_AndEditModeHasTheCorners()
    {
        var tool = new BlockTool();
        using var map = Tool(tool);
        map.Drag(LevelView.Top, V(0, 0, 0), V(2, 0, 2));
        tool.Change(map.Map, tool.CountsOf(map.Map)!.Value with { PartsX = 2, PartsZ = 2 });
        map.Frame();
        Assert.Equal(2 * 4 + 4 * 2, SolidOf(map, "box-1").Faces.Length);
        Finish(map);
        map.Press(Key.V);
        map.Click(LevelView.Top, V(0, 0, 1));
        map.Press(Key.Tab);
        map.Press(Key.D1); // Corners.
        map.Click(LevelView.Top, V(1, 0, 1));
        Assert.True(map.Map.Edit.IsOn);
        Assert.NotEmpty(map.Session.Selection.Picked);
        Volume(map, "box-1");
    }
}
