//
// KeyTransformTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Editor.Map.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Levels.Tests;
using Xunit;
using static Fluint.Editor.Map.Tests.MapDriver;

namespace Fluint.Editor.Map.Tests;

/// <summary>G, R and S: the selection follows the mouse with no button held.</summary>
public class KeyTransformTests
{
    private static Vector3 V(float x, float y, float z)
    {
        return new Vector3(x, y, z);
    }

    /// <summary>A selected box "a" from (0, 0, 0) to <paramref name="size" />.</summary>
    private static MapDriver Selected(Vector3 size)
    {
        var map = new MapDriver();
        map.Box("a", V(0, 0, 0), size);
        map.Press(Key.LeftSuper, Key.A);
        return map;
    }

    private static void Type(MapDriver map, params Key[] keys)
    {
        foreach (var key in keys)
        {
            map.Press(key);
        }
    }

    private static void IsOver(MapDriver map, string label)
    {
        Assert.False(map.Map.Transform.IsRunning);
        Assert.Null(map.Session.History.Transaction);
        Assert.Equal(["create_box", label], map.Session.History.Undo.Select(step => step.Label));
    }

    [Theory]
    [InlineData(LevelView.Top, 1, 0, 2)]
    [InlineData(LevelView.Front, 1, 2, 0)]
    [InlineData(LevelView.Left, 0, 1, 2)]
    public void GMovesInEveryFlatView(LevelView view, float x, float y, float z)
    {
        using var map = Selected(V(1, 1, 1));
        map.MoveTo(view, V(0.5f, 0.5f, 0.5f));
        map.Press(Key.G);
        Assert.True(map.Map.Transform.IsRunning);
        map.MoveTo(view, V(0.5f + x + 0.03f, 0.5f + y + 0.03f, 0.5f + z + 0.03f));
        Near(V(x, y, z), map.Bounds("a").Min); // At once, and on the grid.
        map.Input.Press(MouseButton.Left);
        map.Frame();
        map.Input.Release(MouseButton.Left);
        map.Frame();
        IsOver(map, "move");
        Assert.Equal(["a"], map.Selected()); // The click confirmed, it did not select.
        map.MoveTo(view, V(-2, -2, -2));
        Near(V(x, y, z), map.Bounds("a").Min);
        map.Press(Key.LeftSuper, Key.Z);
        Near(V(0, 0, 0), map.Bounds("a").Min);
    }

    [Fact]
    public void AnAxisLimitsIt_AndTheSameKeyAgainLetsGo()
    {
        using var map = Selected(V(1, 1, 1));
        map.MoveTo(LevelView.Top, V(0.5f, 0, 0.5f));
        map.Press(Key.G);
        map.MoveTo(LevelView.Top, V(1.5f, 0, 2.5f));
        map.Press(Key.X);
        Near(V(1, 0, 0), map.Bounds("a").Min);
        map.Press(Key.Z);
        Near(V(0, 0, 2), map.Bounds("a").Min);
        map.Press(Key.Z);
        Near(V(1, 0, 2), map.Bounds("a").Min);
        map.Press(Key.Y); // The top view looks along it, so only a number says how far.
        Near(V(0, 0, 0), map.Bounds("a").Min);
        Type(map, Key.D3);
        Near(V(0, 3, 0), map.Bounds("a").Min);
        map.Press(Key.Enter);
        IsOver(map, "move");
        Assert.Single(map.Document.Objects()); // X was the axis and deleted nothing.
    }

    [Fact]
    public void NumbersSetTheAmount()
    {
        using var map = Selected(V(1, 1, 1));
        map.MoveTo(LevelView.Top, V(0.5f, 0, 0.5f));
        map.Press(Key.G);
        map.MoveTo(LevelView.Top, V(3, 0, 3));
        Type(map, Key.D1, Key.Period, Key.D3, Key.D5);
        Near(V(1.35f, 0, 0), map.Bounds("a").Min); // Exactly what was typed, along the view.
        Type(map, Key.Backspace);
        Near(V(1.3f, 0, 0), map.Bounds("a").Min);
        Type(map, Key.Z);
        Near(V(0, 0, 1.3f), map.Bounds("a").Min);
        Type(map, Key.Minus);
        Near(V(0, 0, -1.3f), map.Bounds("a").Min);
        Type(map, Key.Minus, Key.KeyPad5);
        Near(V(0, 0, 1.35f), map.Bounds("a").Min);
        Type(map, Key.Backspace, Key.Backspace, Key.Backspace, Key.Backspace, Key.Z);
        Near(V(2.5f, 0, 2.5f), map.Bounds("a").Min); // Without a number the mouse counts again.
        Type(map, Key.Minus);
        Near(V(0, 0, 0), map.Bounds("a").Min);
        Type(map, Key.D2, Key.KeyPadEnter);
        Near(V(-2, 0, 0), map.Bounds("a").Min);
        IsOver(map, "move");
        Assert.Single(map.Document.Objects());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RightClickAndEscapePutItBack(bool click)
    {
        using var map = Selected(V(1, 1, 1));
        var before = Level.State(map.Document);
        foreach (var key in new[] { Key.G, Key.R, Key.S })
        {
            map.MoveTo(LevelView.Top, V(1, 0, 0.5f));
            map.Press(key);
            map.MoveTo(LevelView.Top, V(1.5f, 0, 2.5f));
            Assert.NotEqual(before, Level.State(map.Document));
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

            Assert.False(map.Map.Transform.IsRunning);
            Assert.Equal(before, Level.State(map.Document));
            Assert.Null(map.Session.History.Transaction);
            Assert.Single(map.Session.History.Undo);
            Assert.Equal(["a"], map.Selected());
        }
    }

    [Theory]
    [InlineData(Key.LeftControl)]
    [InlineData(Key.LeftSuper)]
    public void CommandSwitchesSnappingOffWhileHeld(Key command)
    {
        using var map = Selected(V(1, 1, 1));
        map.MoveTo(LevelView.Top, V(0.5f, 0, 0.5f));
        map.Press(Key.G);
        map.Input.Press(command);
        map.MoveTo(LevelView.Top, V(1.6f, 0, 0.5f));
        Near(V(1.1f, 0, 0), map.Bounds("a").Min);
        map.Input.Release(command);
        map.Frame();
        Near(V(1, 0, 0), map.Bounds("a").Min);
        map.Press(Key.Enter);
        IsOver(map, "move");
    }

    [Theory]
    [InlineData(LevelView.Top)]
    [InlineData(LevelView.Front)]
    [InlineData(LevelView.Left)]
    public void RTurnsWithTheMouseAroundTheAxisTheViewLooksAlong(LevelView view)
    {
        using var map = new MapDriver();
        map.Box("a", V(-1, -1, -1), V(1, 1, 1));
        map.Press(Key.LeftSuper, Key.A);
        var flat = map.Map.ViewOf(view.Id())!;
        var center = map.Map.State.Panes[view.Id()].Position + flat.Size * 0.5f;
        map.Input.MouseLocation = center + new Vector2(0, -60);
        map.Frame();
        map.Press(Key.R);

        // Clockwise on the screen, by 62 degrees: 60 after rounding to 15.
        for (var i = 1; i <= 62; i++)
        {
            var angle = i * MathF.PI / 180;
            map.Input.MouseLocation = center + new Vector2(MathF.Sin(angle), -MathF.Cos(angle)) * 60;
            map.Frame();
        }

        map.Press(Key.Enter);
        IsOver(map, "rotate");
        Assert.True(map.Document.Registry.TryGet<Pose>(Assert.Single(map.Document.FindByName("a")), out var pose));
        var up = pose.DirectionToWorld(flat.Up).ToVector3();
        Assert.Equal(60, MathF.Atan2(Vector3.Dot(up, flat.Right), Vector3.Dot(up, flat.Up)) * 180 / MathF.PI, 2);
    }

    [Fact]
    public void RTakesAnAxisAndANumber()
    {
        using var map = Selected(V(4, 2, 1));
        map.MoveTo(LevelView.Top, V(3, 0, 0.5f));
        map.Press(Key.R);
        Type(map, Key.X, Key.D9, Key.D0, Key.Enter);
        Near(new LevelBounds(V(0, 0.5f, -0.5f), V(4, 1.5f, 1.5f)), map.Bounds("a"));
        IsOver(map, "rotate");
    }

    [Fact]
    public void SScalesAroundTheMiddle()
    {
        using var map = Selected(V(2, 2, 2));
        map.MoveTo(LevelView.Top, V(3, 0, 1)); // 2 m from the middle, and then 4 m.
        map.Press(Key.S);
        map.MoveTo(LevelView.Top, V(5 - 0.05f, 0, 1));
        Near(new LevelBounds(V(-1, -1, -1), V(3, 3, 3)), map.Bounds("a"));
        map.Press(Key.X);
        Near(new LevelBounds(V(-1, 0, 0), V(3, 2, 2)), map.Bounds("a"));
        Type(map, Key.D0, Key.Period, Key.D5);
        Near(new LevelBounds(V(0.5f, 0, 0), V(1.5f, 2, 2)), map.Bounds("a"));
        map.Press(Key.Enter);
        IsOver(map, "scale");
    }

    [Fact]
    public void AllThreeWorkIn3D()
    {
        using var map = Selected(V(2, 2, 2));
        map.MoveTo(LevelView.Perspective, V(1, 1, 1));
        map.Press(Key.G);
        map.Press(Key.Y);
        map.MoveTo(LevelView.Perspective, V(1, 2, 1));
        var moved = map.Bounds("a").Min;
        Assert.InRange(moved.Y, 0.75f, 1.25f); // The picture is in perspective, so not to the millimetre.
        Near(V(0, moved.Y, 0), moved);
        map.Press(Key.Escape);

        map.MoveTo(LevelView.Perspective, V(1, 1, 1));
        map.Press(Key.G);
        map.MoveTo(LevelView.Perspective, V(3, 1, 1));
        Assert.True(map.Bounds("a").Min.X > 0.5f);
        map.Press(Key.Escape);

        map.MoveTo(LevelView.Perspective, V(3, 1, 1));
        map.Press(Key.R);
        map.MoveTo(LevelView.Perspective, V(1, 1, -1)); // From east to north: a positive turn around the upright axis.
        Assert.True(map.Document.Registry.TryGet<Pose>(Assert.Single(map.Document.FindByName("a")), out var pose));
        var east = pose.DirectionToWorld(Vector3.UnitX).ToVector3();
        Assert.True(east.Z < -0.5f && Math.Abs(east.Y) < 1e-3f, $"{east}");
        map.Press(Key.Escape);

        map.MoveTo(LevelView.Perspective, V(3, 1, 1));
        map.Press(Key.S);
        map.MoveTo(LevelView.Perspective, V(6, 1, 1));
        Assert.True(map.Bounds("a").Size.X > 2.2f);
        map.Press(Key.Enter);
        IsOver(map, "scale");
    }

    [Fact]
    public void WithoutASelectionNothingStarts()
    {
        using var map = new MapDriver();
        map.MoveTo(LevelView.Top, V(0, 0, 0));
        Type(map, Key.G, Key.R, Key.S);
        Assert.False(map.Map.Transform.IsRunning);
        Assert.Null(map.Session.History.Transaction);
    }

    [Fact]
    public void FlyingBackwardsDoesNotScale()
    {
        using var map = Selected(V(1, 1, 1));
        map.MoveTo(LevelView.Perspective, V(0, 0, 0));
        var camera = map.Map.ViewOf(LevelView.Perspective.Id())!.Camera;
        map.Input.Press(MouseButton.Right);
        map.Frame();
        map.Input.Press(Key.S);
        map.Frame(5);
        Assert.False(map.Map.Transform.IsRunning);
        Assert.NotEqual(camera, map.Map.ViewOf(LevelView.Perspective.Id())!.Camera);
        map.Input.Release(MouseButton.Right); // S is still down.
        map.Frame(3);
        Assert.False(map.Map.Transform.IsRunning);
        map.Input.Release(Key.S);
        map.Frame();
        Assert.Single(map.Session.History.Undo);
    }

    [Fact]
    public void ItWorksInTheBlockToolAndEndsTheAdjusting()
    {
        using var map = new MapDriver();
        map.Press(Key.B);
        map.Drag(LevelView.Top, V(0, 0, 0), V(1, 0, 1));
        map.Press(Key.G);
        Type(map, Key.D2, Key.Enter);
        Near(V(2, 0, 0), map.Bounds("box-1").Min);
        IsOver(map, "move");
        Assert.Equal("block", map.Map.State.Tool);
        map.Press(Key.LeftSuper, Key.Z);
        Near(V(0, 0, 0), map.Bounds("box-1").Min);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnAgentInterferesInTheMiddle(bool deletes)
    {
        using var map = Selected(V(1, 1, 1));
        var agent = map.Document.OpenSession("my-agent", LevelUserKind.Agent);
        map.MoveTo(LevelView.Top, V(0.5f, 0, 0.5f));
        map.Press(Key.G);
        map.MoveTo(LevelView.Top, V(1.5f, 0, 0.5f));
        map.Box("theirs", V(-3, 0, 0), V(-2, 1, 1), agent); // Something else: it goes on.
        map.MoveTo(LevelView.Top, V(2.5f, 0, 0.5f));
        Near(V(2, 0, 0), map.Bounds("a").Min);

        var result = map.Host.Editor.ExecuteJson(agent, deletes
            ? """{"op": "delete", "objects": ["a"]}"""
            : """{"op": "translate", "objects": ["a"], "by": [0, 3, 0]}""");
        Assert.True(result.Ok, result.Error?.Message);
        map.MoveTo(LevelView.Top, V(3.5f, 0, 0.5f));
        map.MoveTo(LevelView.Top, V(3.75f, 0, 0.5f));
        Assert.False(map.Map.Transform.IsRunning);
        Assert.Null(map.Session.History.Transaction);
        Assert.True(map.Map.Message.IsProblem);
        Assert.StartsWith("Stopped", map.Map.Message.Text);
        if (deletes)
        {
            Assert.Equal(["theirs"], map.Document.Objects().Select(map.Document.NameOf));
        }
        else
        {
            Assert.Contains("my-agent changed it", map.Map.Message.Text);
            Near(V(2, 3, 0), map.Bounds("a").Min); // Their version, not moved again.
        }
    }

    [Fact]
    public void ClosingTheEditorInTheMiddlePutsItBack()
    {
        using var map = Selected(V(1, 1, 1));
        var before = Level.State(map.Document);
        map.MoveTo(LevelView.Top, V(0.5f, 0, 0.5f));
        map.Press(Key.G);
        map.MoveTo(LevelView.Top, V(1.5f, 0, 0.5f));
        map.Map.Close();
        Assert.Equal(before, Level.State(map.Document));
        Assert.Null(map.Session.History.Transaction);
    }
}
