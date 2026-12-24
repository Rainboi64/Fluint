//
// SketchTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Editor.Map.Tools;
using Fluint.Layer.Ecs;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Levels.Tests;
using Xunit;
using static Fluint.Editor.Map.Tests.MapDriver;

namespace Fluint.Editor.Map.Tests;

/// <summary>The block tool with lines: clicks set points, a closed shape is pulled up or into what it is on.</summary>
public class SketchTests
{
    private const LevelView Space = LevelView.Perspective;

    private static Vector3 V(float x, float y, float z)
    {
        return new Vector3(x, y, z);
    }

    /// <summary>The block tool with a grid of half a metre.</summary>
    private static MapDriver Tool()
    {
        var map = new MapDriver();
        map.Session.Grid = new LevelGrid(0.5f, true);
        map.Press(Key.B);
        return map;
    }

    /// <summary>The same with a slab "a" of 4 × 1 × 4 metres around the origin, its top at 1 m.</summary>
    private static MapDriver OnSlab()
    {
        var map = Tool();
        map.Box("a", V(-2, 0, -2), V(2, 1, 2));
        return map;
    }

    private static void Clicks(MapDriver map, LevelView view, params Vector3[] points)
    {
        foreach (var point in points)
        {
            map.Click(view, point);
        }
    }

    private static Solid SolidOf(MapDriver map, string name)
    {
        Assert.True(map.Document.TryGetSolid(Assert.Single(map.Document.FindByName(name)), out var solid));
        return solid;
    }

    private static double Volume(MapDriver map, string name)
    {
        return Math.Abs(SolidOf(map, name).SignedVolume());
    }

    private static void IsWell(MapDriver map)
    {
        Assert.Empty(map.Host.Packet.GetSingleton<ILevelChecker>().Check(map.Document).Findings);
        Assert.Null(map.Session.History.Transaction);
    }

    private static string Sketched(MapDriver map)
    {
        return map.Map.Hint;
    }

    [Theory]
    [InlineData(LevelView.Top)]
    [InlineData(LevelView.Front)]
    [InlineData(LevelView.Side)]
    public void InAFlatViewAClosedShapeIsThereAtOnce_AsDeepAsTheLastOne(LevelView view)
    {
        using var map = Tool();
        map.Map.State.LastBlock = new LevelBounds(V(0.5f, 0.5f, 0.5f), V(2, 2, 2));
        var flat = map.Map.ViewOf(view)!;
        var (right, up) = (flat.Right, flat.Up);
        Clicks(map, view, Vector3.Zero, right * 2, right * 2 + up, right + up, right + up * 2, up * 2);
        Assert.Empty(map.Document.Objects());
        map.Click(view, Vector3.Zero);

        Assert.Equal(3 * 1.5, Volume(map, "block-1"), 3); // An L of 3 square metres.
        var box = map.Bounds("block-1");
        Assert.Equal(0.5f, box.Min[(int)flat.Depth], 4);
        Assert.Equal(2, box.Max[(int)flat.Depth], 4);
        Assert.Equal(["block-1"], map.Selected());
        Assert.Single(map.Session.History.Undo);
        IsWell(map);
        map.Press(Key.LeftSuper, Key.Z);
        Assert.Empty(map.Document.Objects());
        map.Press(Key.LeftSuper, Key.LeftShift, Key.Z);
        Assert.Equal(4.5, Volume(map, "block-1"), 3);
    }

    [Fact]
    public void InAFlatViewScrollingChangesTheDepthUntilSomethingElseIsDone()
    {
        using var map = Tool();
        map.Drag(LevelView.Top, V(0, 0, 0), V(1, 0, 1));
        Assert.Equal(1, map.Bounds("box-1").Size.Y);
        map.Wheel(2);
        Near(new LevelBounds(V(0, 0, 0), V(1, 2, 1)), map.Bounds("box-1"));
        map.Wheel(-10); // One step is left.
        Assert.Equal(0.5f, map.Bounds("box-1").Size.Y);
        Assert.Single(map.Session.History.Undo);

        map.MoveTo(LevelView.Front, V(3, 3, 0));
        map.Wheel(1); // The front view shows the height, so this is for the view.
        Assert.Equal(0.5f, map.Bounds("box-1").Size.Y);
        Assert.NotEqual(1 / 40f, map.Session.Cameras["front"].Zoom);

        map.MoveTo(LevelView.Top, V(3, 0, 3));
        map.Press(Key.Enter);
        map.Wheel(1);
        Assert.Equal(0.5f, map.Bounds("box-1").Size.Y);
        Assert.NotEqual(1 / 40f, map.Session.Cameras["top"].Zoom);
    }

    [Fact]
    public void WhatWasDrawnWithLinesCanBeStretchedWithItsHandles()
    {
        using var map = Tool();
        Clicks(map, LevelView.Top, V(0, 0, 0), V(2, 0, 0), V(0, 0, 2), V(0, 0, 0));
        Assert.Equal(2, Volume(map, "block-1"), 3);
        map.Drag(LevelView.Top, V(2, 0, 1), V(4, 0, 1));
        Near(new LevelBounds(V(0, 0, 0), V(4, 1, 2)), map.Bounds("block-1"));
        Assert.Equal(4, Volume(map, "block-1"), 3); // Still a triangle.
        map.Drag(LevelView.Top, V(1, 0, 1), V(1, 0, 2)); // And moved.
        Near(new LevelBounds(V(0, 0, 1), V(4, 1, 3)), map.Bounds("block-1"));
        Assert.Single(map.Session.History.Undo);
        IsWell(map);
    }

    [Fact]
    public void TypedNumbersAreExactLengths_AndBackspaceGoesBack()
    {
        using var map = Tool();
        map.Click(LevelView.Top, V(0, 0, 0));
        map.MoveTo(LevelView.Top, V(1, 0, 0));
        foreach (var key in new[] { Key.D2, Key.Period, Key.D3, Key.D4, Key.Backspace, Key.D3 })
        {
            map.Press(key);
        }

        map.Press(Key.Enter); // 2.33 m along x.
        map.Click(LevelView.Top, V(0, 0, 2)); // A mistake.
        map.Press(Key.Backspace);
        map.MoveTo(LevelView.Top, V(2.33f, 0, 1));
        map.Press(Key.D1);
        map.Press(Key.Enter);
        map.Press(Key.Enter); // Closes.
        Assert.Equal(2.33 / 2, Volume(map, "block-1"), 3);
        Near(V(2.33f, 1, 1), map.Bounds("block-1").Max);
        IsWell(map);
    }

    [Fact]
    public void BackspaceAndUndoGoBackUntilNothingIsLeft_AndTouchNothingElse()
    {
        using var map = Tool();
        map.Box("a", V(3, 0, 3), V(4, 1, 4));
        var before = Level.State(map.Document);
        Clicks(map, LevelView.Top, V(0, 0, 0), V(1, 0, 0), V(1, 0, 1));
        map.Press(Key.Backspace);
        map.Press(Key.LeftSuper, Key.Z);
        map.Press(Key.Backspace);
        Assert.DoesNotContain("next point", Sketched(map));
        Assert.Equal(before, Level.State(map.Document));
        Assert.Single(map.Session.History.Undo);
        Assert.Equal("block", map.Map.State.Tool);
    }

    [Fact]
    public void AShapeThatCrossesItselfOrHasNoAreaStaysOpen_AndSaysWhy()
    {
        using var map = Tool();
        Clicks(map, LevelView.Top, V(0, 0, 0), V(2, 0, 2), V(2, 0, 0), V(0, 0, 2), V(0, 0, 0));
        Assert.True(map.Map.Message.IsProblem);
        Assert.Contains("cross", map.Map.Message.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(map.Document.Objects());
        map.Press(Key.Backspace); // And it can be put right.
        map.Press(Key.Enter);
        Assert.Equal(2, Volume(map, "block-1"), 3);

        map.Press(Key.Enter);
        Clicks(map, LevelView.Top, V(-1, 0, -1), V(-2, 0, -1), V(-3, 0, -1));
        map.Press(Key.Enter);
        Assert.True(map.Map.Message.IsProblem);
        Assert.Single(map.Document.Objects());
        map.Press(Key.Escape);
        map.Click(LevelView.Top, V(-1, 0, -1));
        map.Press(Key.Enter);
        Assert.Contains("three points", map.Map.Message.Text);
    }

    [Fact]
    public void ScrollingBendsTheLine()
    {
        using var map = Tool();
        map.Click(LevelView.Top, V(0, 0, 0));
        map.MoveTo(LevelView.Top, V(2, 0, 0));
        var camera = map.Session.Cameras["top"];
        map.Wheel(20); // At most a half circle, of radius 1.
        Assert.Equal(camera, map.Session.Cameras["top"]);
        map.Click(LevelView.Top, V(2, 0, 0));
        map.Press(Key.Enter);
        var area = Volume(map, "block-1");
        Assert.InRange(area, 1.5, Math.PI / 2);
        Near(V(0, 0, -1), map.Bounds("block-1").Min); // To the left of the line, which is up in the top view.
        IsWell(map);
        map.Press(Key.LeftSuper, Key.Z);

        // The last line can be bent as well.
        Clicks(map, LevelView.Top, V(0, 0, 0), V(2, 0, 0), V(2, 0, 2));
        map.MoveTo(LevelView.Top, V(0, 0, 0));
        map.Wheel(-1); // To the right: outwards or inwards, but not straight.
        map.Click(LevelView.Top, V(0, 0, 0));
        Assert.NotEqual(2, Volume(map, "block-1"), 2);
        Assert.True(SolidOf(map, "block-1").Faces.Length > 5);
    }

    [Fact]
    public void AnArcIsAPartOfACircle()
    {
        var points = Sketch.Arc(new Vector2(-1, 0), new Vector2(1, 0), 1).ToList();
        Assert.Equal(12, points.Count);
        Assert.All(points, point => Assert.Equal(1, point.Length(), 4));
        Assert.All(points.SkipLast(1), point => Assert.True(point.Y > 0));
        Assert.Equal(new Vector2(1, 0), points[^1]);
        Assert.Equal([new Vector2(1, 0)], Sketch.Arc(new Vector2(-1, 0), new Vector2(1, 0), 0));
        var flat = Sketch.Arc(new Vector2(0, 0), new Vector2(4, 0), -0.5f).ToList();
        Assert.Equal(-0.5f, flat.Min(point => point.Y), 2);
    }

    [Fact]
    public void AnEarlierPointThatIsNotOnTheGridAttractsTheMouse()
    {
        using var map = Tool();
        map.Click(LevelView.Top, V(0, 0, 0));
        map.MoveTo(LevelView.Top, V(1, 0, 0));
        map.Press(Key.D1);
        map.Press(Key.Period);
        map.Press(Key.D1);
        map.Press(Key.Enter); // At 1.1.
        Clicks(map, LevelView.Top, V(1, 0, 2), V(-0.5f, 0, 2)); // The first is 4 points beside 1.1, but on the grid.
        map.Press(Key.Backspace);
        map.Press(Key.Backspace);
        map.Click(LevelView.Top, V(1.12f, 0, 2)); // This one is nearer to it than to the grid.
        map.Press(Key.Enter);
        Assert.Equal(1.1f, map.Bounds("block-1").Max.X, 4);
        Assert.Equal(1.1, Volume(map, "block-1"), 3);
    }

    [Fact]
    public void WithCommandHeldNothingSnaps()
    {
        using var map = Tool();
        map.Click(LevelView.Top, V(0, 0, 0));
        map.Click(LevelView.Top, V(1.125f, 0, 0), Key.LeftSuper);
        map.Click(LevelView.Top, V(1.125f, 0, 1.375f), Key.LeftSuper);
        map.Press(Key.Enter);
        Near(V(1.125f, 1, 1.375f), map.Bounds("block-1").Max);
    }

    [Fact]
    public void In3DTheMouseAndScrollingPullItUp()
    {
        using var map = Tool();
        var camera = map.Session.Cameras["perspective"];
        Clicks(map, Space, V(0, 0, 0), V(2, 0, 0), V(2, 0, 1), V(1, 0, 1), V(1, 0, 2), V(0, 0, 2), V(0, 0, 0));
        Assert.True(map.Map.Transform.IsRunning);
        map.Wheel(3);
        Assert.Equal(1.5f, map.Bounds("block-1").Size.Y, 4);
        map.Input.MouseLocation += new Vector2(1, -2);
        map.Frame();
        Assert.Equal(1.5f, map.Bounds("block-1").Size.Y, 4);
        map.Input.MouseLocation += new Vector2(0, -60);
        map.Frame();
        Assert.True(map.Bounds("block-1").Size.Y > 1.9f);
        map.Press(Key.D2);
        map.Press(Key.Period);
        map.Press(Key.D7);
        Assert.Equal(2.7f, map.Bounds("block-1").Size.Y, 4);
        map.Press(Key.Enter);
        map.Frame();

        Assert.Equal(3 * 2.7, Volume(map, "block-1"), 2);
        Assert.Equal(camera, map.Session.Cameras["perspective"]);
        Assert.Equal(["block-1"], map.Selected());
        Assert.Single(map.Session.History.Undo);
        IsWell(map);

        // It can still be adjusted, like a box that was drawn.
        map.Drag(LevelView.Front, V(1, 2.7f, 0), V(1, 4, 0));
        Assert.Equal(12, Volume(map, "block-1"), 2);
        Assert.Single(map.Session.History.Undo);
        map.Press(Key.LeftSuper, Key.Z);
        Assert.Empty(map.Document.Objects());
        map.Press(Key.LeftSuper, Key.LeftShift, Key.Z);
        Assert.Equal(12, Volume(map, "block-1"), 2);
    }

    [Fact]
    public void In3DADragDrawsABox_OrAnotherShape()
    {
        using var map = Tool();
        map.Drag(Space, V(0, 0, 0), V(2, 0, 1));
        Assert.True(map.Map.Transform.IsRunning);
        map.Wheel(2);
        map.Press(Key.Enter);
        map.Frame();
        Near(new LevelBounds(V(0, 0, 0), V(2, 1, 1)), map.Bounds("box-1"));

        map.Press(Key.Enter);
        map.Map.State.Shape = "create_cylinder";
        map.Drag(Space, V(-2, 0, -1), V(-1, 0, 0));
        map.Wheel(4);
        map.Press(Key.Enter);
        map.Frame();
        Near(new LevelBounds(V(-2, 0, -1), V(-1, 2, 0)), map.Bounds("cylinder-1"));
        IsWell(map);
    }

    [Theory]
    [InlineData("enter")]
    [InlineData("escape")]
    [InlineData("right click")]
    public void PullingEnds(string how)
    {
        using var map = Tool();
        var before = Level.State(map.Document);
        map.Drag(Space, V(0, 0, 0), V(2, 0, 1));
        map.Wheel(how == "enter" ? 0 : 2); // Nothing is as good as given up.
        switch (how)
        {
            case "enter":
                map.Press(Key.Enter);
                break;
            case "escape":
                map.Press(Key.Escape);
                break;
            default:
                map.Input.Press(MouseButton.Right);
                map.Frame();
                map.Input.Release(MouseButton.Right);
                map.Frame();
                break;
        }

        map.Frame();
        Assert.False(map.Map.Transform.IsRunning);
        Assert.Equal(before, Level.State(map.Document));
        Assert.Empty(map.Session.History.Undo);
        Assert.Null(map.Session.History.Transaction);
        Assert.Null(map.Map.MenuView);
        Assert.Equal("block", map.Map.State.Tool);
        map.Press(Key.Escape);
        Assert.Equal("select", map.Map.State.Tool);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GivingUpTheLinesLeavesNothing(bool click)
    {
        using var map = Tool();
        Clicks(map, Space, V(0, 0, 0), V(2, 0, 0), V(2, 0, 1));
        if (click)
        {
            map.Input.Press(MouseButton.Right);
            map.Frame();
            map.Input.Release(MouseButton.Right);
            map.Frame();
        }
        else
        {
            map.Press(Key.Escape);
        }

        Assert.DoesNotContain("next point", Sketched(map));
        Assert.Empty(map.Document.Objects());
        Assert.Empty(map.Session.History.Undo);
        Assert.Null(map.Map.MenuView);
        Assert.Equal("block", map.Map.State.Tool);
    }

    [Fact]
    public void OnTopOfABlockItGoesUp_OrCutsAPocket_OrGoesRightThrough()
    {
        using var map = OnSlab();
        Vector3[] shape = [V(0, 1, 0), V(1, 1, 0), V(1, 1, 1), V(0, 1, 1), V(0, 1, 0)];
        Clicks(map, Space, shape);
        map.Wheel(1);
        map.Press(Key.Enter);
        map.Frame();
        Near(new LevelBounds(V(0, 1, 0), V(1, 1.5f, 1)), map.Bounds("block-1"));
        map.Press(Key.LeftSuper, Key.Z);

        Clicks(map, Space, shape);
        map.Wheel(-1);
        Assert.Equal(15.5, Volume(map, "a"), 3);
        map.Press(Key.Enter);
        map.Frame();
        Assert.Equal(["a"], map.Selected());
        Assert.Equal(["a"], map.Document.Objects().Select(map.Document.NameOf));
        Assert.Equal(2, map.Session.History.Undo.Count);
        IsWell(map);
        map.Press(Key.LeftSuper, Key.Z);
        Assert.Equal(16, Volume(map, "a"), 3);

        Clicks(map, Space, shape);
        map.Wheel(-20);
        map.Press(Key.Enter);
        map.Frame();
        Assert.Equal(15, Volume(map, "a"), 3);
        Assert.Equal(10, SolidOf(map, "a").Faces.Length);
        IsWell(map);
    }

    [Fact]
    public void OnAWallItStaysInTheWall()
    {
        using var map = OnSlab();
        map.Box("wall", V(-2, 1, -2), V(2, 4, -1.5f)); // Its south side can be seen.
        Clicks(map, Space, V(-1, 2, -1.5f), V(0, 2, -1.5f));
        Clicks(map, Space, V(0, 3, -1.5f), V(-1, 3, -1.5f), V(-1, 2, -1.5f));
        map.Wheel(-1);
        map.Press(Key.Enter);
        map.Frame();
        Assert.Equal(5.5, Volume(map, "wall"), 3); // A window.
        Assert.Equal(16, Volume(map, "a"), 3);
        map.Press(Key.Enter);

        map.Drag(Space, V(0.5f, 2, -1.5f), V(1, 3, -1.5f));
        map.Wheel(2);
        map.Press(Key.Enter);
        map.Frame();
        Near(new LevelBounds(V(0.5f, 2, -1.5f), V(1, 3, -0.5f)), map.Bounds("box-1"));

        // A round window: the cylinder lies the way it is pulled.
        map.Press(Key.Enter);
        map.Map.State.Shape = "create_cylinder";
        map.Drag(Space, V(1, 1.5f, -1.5f), V(1.5f, 2, -1.5f));
        map.Wheel(-1);
        map.Press(Key.Enter);
        map.Frame();
        Assert.False(map.Map.Message.IsProblem, map.Map.Message.Text);
        Assert.InRange(Volume(map, "wall"), 5.5 - 0.125, 5.5 - 0.08);
        IsWell(map);
    }

    [Fact]
    public void OnASlopeItIsPulledAwayFromTheSlope()
    {
        using var map = Tool();
        var made = map.Host.Editor.ExecuteJson(map.Session, """{"op": "create_wedge", "name": "ramp", "min": [-2, 0, -2], "max": [2, 2, 2], "rises": "north"}""");
        Assert.True(made.Ok, made.Error?.Message);
        map.Frame();
        var volume = Volume(map, "ramp");
        Vector3 On(float x, float z)
        {
            return V(x, (2 - z) / 2, z);
        }

        Clicks(map, Space, On(-1, 1), On(1, 1), On(1, -0.5f), On(-1, 1));
        Assert.True(map.Map.Transform.IsRunning, map.Map.Message.Text);
        map.Wheel(2);
        map.Press(Key.Enter);
        map.Frame();
        var solid = SolidOf(map, "block-1");
        Assert.Contains(solid.Faces, face => Double3.Dot(solid.Normal(face), new Double3(0, 2, 1).Normalized()) > 0.9999);
        IsWell(map);
        map.Press(Key.LeftSuper, Key.Z);

        map.Drag(Space, On(-1, 1), On(1, -0.5f));
        map.Wheel(-1);
        map.Press(Key.Enter);
        map.Frame();
        Assert.True(Volume(map, "ramp") < volume - 0.2);
        IsWell(map);
    }

    [Fact]
    public void NothingIsLeftOver_WhenAllOfABlockWouldBeCut()
    {
        using var map = OnSlab();
        Clicks(map, Space, V(-2, 1, -2), V(2, 1, -2), V(2, 1, 2), V(-2, 1, 2), V(-2, 1, -2));
        map.Wheel(-20);
        map.Press(Key.Enter);
        map.Frame();
        Near(new LevelBounds(V(-2, 0, -2), V(2, 0.5f, 2)), map.Bounds("a"));
    }

    [Fact]
    public void ADoubleClickPullsAFace()
    {
        using var map = OnSlab();
        void DoubleClick(Vector3 at)
        {
            map.MoveTo(Space, at);
            map.Click(Space, at);
            map.Click(Space, at);
        }

        DoubleClick(V(0, 1, 0));
        Assert.True(map.Map.Transform.IsRunning);
        map.Wheel(2);
        map.Press(Key.Enter);
        map.Frame();
        Near(new LevelBounds(V(-2, 0, -2), V(2, 2, 2)), map.Bounds("a"));
        Assert.Equal(6, SolidOf(map, "a").Faces.Length); // The sides go straight on.
        Assert.Equal(["a"], map.Selected());

        map.Press(Key.Escape);
        map.Press(Key.B);
        DoubleClick(V(0, 1, 2));
        map.Wheel(-3);
        map.Press(Key.Enter);
        map.Frame();
        Near(new LevelBounds(V(-2, 0, -2), V(2, 2, 0.5f)), map.Bounds("a"));
        Assert.Equal(3, map.Session.History.Undo.Count);
        IsWell(map);

        // The bottom of a pocket goes on until it is a hole.
        map.Press(Key.Enter);
        Clicks(map, Space, V(-1, 2, -1.5f), V(0, 2, -1.5f), V(0, 2, 0), V(-1, 2, 0), V(-1, 2, -1.5f));
        map.Wheel(-1);
        map.Press(Key.Enter);
        map.Frame();
        DoubleClick(V(-0.9f, 1.5f, -1.4f));
        map.Wheel(-1);
        Assert.Equal(20 - 1.5, Volume(map, "a"), 3);
        map.Wheel(-10);
        map.Press(Key.Enter);
        map.Frame();
        Assert.Equal(20 - 3, Volume(map, "a"), 3);
        IsWell(map);
    }

    [Fact]
    public void InTheMiddleOfLinesTheViewCanBeMoved()
    {
        using var map = Tool();
        Clicks(map, LevelView.Top, V(0, 0, 0), V(2, 0, 0));
        map.Input.Press(MouseButton.Right);
        map.Frame();
        map.Input.MouseLocation += new Vector2(40, 0);
        map.Frame();
        map.Input.Release(MouseButton.Right);
        map.Frame();
        Near(V(-1, 0, 0), map.Session.Cameras["top"].Target);
        map.Fingers = new GestureSnapshot { MagnificationDelta = 0.3f, HasBegun = true };
        map.Frame();
        Clicks(map, LevelView.Top, V(2, 0, 1), V(0, 0, 0));
        Assert.Equal(1, Volume(map, "block-1"), 3);
    }

    [Fact]
    public void LinesGoOnOnlyInTheirOwnView()
    {
        using var map = Tool();
        Clicks(map, LevelView.Top, V(0, 0, 0), V(2, 0, 0));
        map.Click(LevelView.Front, V(1, 1, 0));
        Assert.Contains("view where you began", map.Map.Message.Text);
        Clicks(map, LevelView.Top, V(2, 0, 1), V(0, 0, 0));
        Assert.Equal(1, Volume(map, "block-1"), 3);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AToolThatIsReplacedInTheMiddleLeavesNothing(bool isPulling)
    {
        List<IMapTool> tools = [new SelectTool(), new BlockTool()];
        using var map = new MapDriver(tools: tools);
        map.Press(Key.B);
        Clicks(map, Space, V(0, 0, 0), V(2, 0, 0), V(2, 0, 2));
        if (isPulling)
        {
            map.Click(Space, V(0, 0, 0));
            map.Wheel(3);
            Assert.Single(map.Document.Objects());
        }

        tools[1] = new BlockTool(); // As when its module is loaded again.
        map.Frame(2);
        Assert.False(map.Map.Transform.IsRunning);
        Assert.Empty(map.Document.Objects());
        Assert.Null(map.Session.History.Transaction);
        map.Drag(LevelView.Top, V(0, 0, 0), V(1, 0, 1));
        Assert.Equal(["box-1"], map.Selected());
    }

    [Fact]
    public void SomebodyElseDeletesTheBlockThatIsBeingCut()
    {
        using var map = OnSlab();
        var agent = map.Document.OpenSession("my-agent", LevelUserKind.Agent);
        Clicks(map, Space, V(0, 1, 0), V(1, 1, 0), V(1, 1, 1));
        Assert.True(map.Host.Editor.ExecuteJson(agent, """{"op": "delete", "objects": ["a"]}""").Ok);
        map.Press(Key.Enter); // The lines are still there, in the air.
        map.Wheel(1);
        map.Press(Key.Enter);
        map.Frame();
        Near(new LevelBounds(V(0, 1, 0), V(1, 1.5f, 1)), map.Bounds("block-1"));
        Assert.Null(map.Session.History.Transaction);
    }

    [Fact]
    public void WhatWasDrawnSurvivesSavingAndOpening()
    {
        using var map = OnSlab();
        Clicks(map, Space, V(0, 1, 0), V(1, 1, 0), V(1, 1, 1), V(0, 1, 0));
        map.Wheel(-20);
        map.Press(Key.Enter);
        map.Frame();
        var before = Level.State(map.Document);
        var path = $"sketch-{Guid.NewGuid():N}.level";
        map.Host.Documents.Save(map.Document, path);
        Assert.Equal(before, Level.State(map.Host.Documents.Open(path)));
    }
}
