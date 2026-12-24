//
// ScrollTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Editor.Map.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Xunit;
using static Fluint.Editor.Map.Tests.MapDriver;

namespace Fluint.Editor.Map.Tests;

/// <summary>Scrolling belongs to what is being made, and to the view when nothing is.</summary>
public class ScrollTests
{
    private static Vector3 V(float x, float y, float z)
    {
        return new Vector3(x, y, z);
    }

    /// <summary>A selected box "a" of one metre at the origin, with a grid of a quarter of a metre, and the mouse on it.</summary>
    private static MapDriver Selected(LevelView view = LevelView.Top)
    {
        var map = new MapDriver();
        map.Session.Grid = new LevelGrid(0.25f, true);
        map.Box("a", V(0, 0, 0), V(1, 1, 1));
        map.Press(Key.LeftSuper, Key.A);
        map.MoveTo(view, V(0.5f, 0.5f, 0.5f));
        return map;
    }

    [Fact]
    public void GGoesFurtherTheWayItWasGoing_AndTheMouseCountsFromThere()
    {
        using var map = Selected();
        var camera = map.Session.Cameras["top"];
        map.Press(Key.G);
        map.MoveTo(LevelView.Top, V(0.5f, 0, 0));
        Near(V(0, 0, -0.5f), map.Bounds("a").Min);
        map.Wheel(1);
        Near(V(0, 0, -0.75f), map.Bounds("a").Min);
        map.Input.MouseLocation += new Vector2(2, 3); // A hand that shakes.
        map.Frame();
        Near(V(0, 0, -0.75f), map.Bounds("a").Min);
        map.Input.MouseLocation += new Vector2(0, -10); // A quarter of a metre more.
        map.Frame();
        Near(V(0, 0, -1), map.Bounds("a").Min);
        map.Wheel(-6); // Back, and through where it began.
        Near(V(0, 0, 0.5f), map.Bounds("a").Min);
        map.Wheel(1); // Still the same way.
        Near(V(0, 0, 0.25f), map.Bounds("a").Min);
        map.Press(Key.X);
        map.Wheel(2);
        Near(V(0.5f, 0, 0), map.Bounds("a").Min);
        map.Input.Press(Key.LeftShift);
        map.Wheel(1);
        map.Input.Release(Key.LeftShift);
        Near(V(0.5625f, 0, 0), map.Bounds("a").Min);
        map.Press(Key.Enter);
        Assert.Equal(2, map.Session.History.Undo.Count);
        Assert.Equal(camera, map.Session.Cameras["top"]);
    }

    [Fact]
    public void ScrollingGoesOnFromATypedNumber()
    {
        using var map = Selected();
        map.Press(Key.G);
        map.Press(Key.D2);
        map.Press(Key.Period);
        map.Press(Key.D1);
        Near(V(2.1f, 0, 0), map.Bounds("a").Min);
        map.Wheel(1);
        Near(V(2.25f, 0, 0), map.Bounds("a").Min);
        map.Press(Key.Escape);
        Near(V(0, 0, 0), map.Bounds("a").Min);
    }

    [Fact]
    public void RAndSGoInSteps()
    {
        using var map = Selected();
        map.Press(Key.R);
        map.Wheel(2);
        Assert.Equal(30, Degrees(map), 2);
        map.Input.Press(Key.LeftShift);
        map.Wheel(-1);
        map.Input.Release(Key.LeftShift);
        Assert.Equal(29, Degrees(map), 2);
        map.Press(Key.Escape);

        map.Press(Key.S);
        map.Wheel(2);
        Assert.Equal(1.2f, map.Bounds("a").Size.X, 3);
        map.Wheel(-30); // Never to nothing.
        Assert.Equal(0.1f, map.Bounds("a").Size.X, 3);
        map.Press(Key.Escape);
        Near(new LevelBounds(V(0, 0, 0), V(1, 1, 1)), map.Bounds("a"));

        static float Degrees(MapDriver map)
        {
            Assert.True(map.Document.Registry.TryGet<Pose>(Assert.Single(map.Document.FindByName("a")), out var pose));
            var x = pose.DirectionToWorld(Vector3.UnitX).ToVector3();
            return MathF.Atan2(-x.Z, x.X) * 180 / MathF.PI;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // "Natural" scrolling: the system gives everything the other way round.
    public void ATouchpadCollectsSmallMovements_AndItsGlideDoesNotCount(bool isInverted)
    {
        using var map = Selected();
        var camera = map.Session.Cameras["top"];
        map.Press(Key.G);
        map.Press(Key.X);
        for (var i = 0; i < 11; i++)
        {
            map.Swipe(4, i == 0, isInverted: isInverted);
        }

        Near(V(0.5f, 0, 0), map.Bounds("a").Min); // 44 points.
        for (var i = 0; i < 100; i++)
        {
            map.Swipe(20, glides: true, isInverted: isInverted);
        }

        Near(V(0.5f, 0, 0), map.Bounds("a").Min);
        map.Press(Key.Enter); // It still glides, and that is not for the view now.
        map.Swipe(20, glides: true, isInverted: isInverted);
        Assert.Equal(camera, map.Session.Cameras["top"]);
        map.Swipe(20, true, isInverted: isInverted);
        Assert.NotEqual(camera, map.Session.Cameras["top"]);
    }

    [Fact]
    public void WhatTheViewWasDoingDoesNotEndUpInTheTool()
    {
        using var map = Selected();
        map.Swipe(30, true);
        map.Press(Key.G);
        map.Press(Key.X);
        map.Swipe(30, glides: true);
        map.Swipe(30);
        Near(V(0, 0, 0), map.Bounds("a").Min);
        map.Frame(30);
        map.Swipe(30, true);
        Near(V(0.25f, 0, 0), map.Bounds("a").Min);
    }

    [Theory]
    [InlineData(3, 0.75f)]
    [InlineData(-1, -0.25f)]
    public void NotchesCountAsTheyAreTurned(int notches, float x)
    {
        using var map = Selected();
        map.Press(Key.G);
        map.Press(Key.X);
        map.Fingers = new GestureSnapshot { WheelNotches = notches, IsScrollInverted = true };
        map.Input.MouseScrollDelta = new Vector2(0, -0.1f * notches); // A slow turn on a Mac.
        map.Frame();
        Near(V(x, 0, 0), map.Bounds("a").Min);
    }

    [Theory]
    [InlineData(LevelView.Top)]
    [InlineData(LevelView.Perspective)]
    public void TheViewCanBeMovedMeanwhile(LevelView view)
    {
        using var map = Selected(view);
        map.Press(Key.G);
        map.Press(Key.X);
        map.Wheel(4);
        var name = MapView.NameOf(view);
        var camera = map.Session.Cameras[name];
        map.Input.Press(MouseButton.Right);
        map.Frame();
        for (var i = 0; i < 5; i++)
        {
            map.Input.MouseLocation += new Vector2(12, 5);
            map.Frame();
        }

        map.Input.Release(MouseButton.Right);
        map.Frame(2);
        Assert.True(map.Map.Transform.IsRunning);
        Assert.NotEqual(camera, map.Session.Cameras[name]);
        Near(V(1, 0, 0), map.Bounds("a").Min);

        camera = map.Session.Cameras[name];
        map.Fingers = new GestureSnapshot { MagnificationDelta = 0.2f, HasBegun = true };
        map.Frame(2);
        Assert.NotEqual(camera, map.Session.Cameras[name]);
        Near(V(1, 0, 0), map.Bounds("a").Min);

        camera = map.Session.Cameras[name];
        map.Input.Press(Key.LeftSuper);
        map.Wheel(1);
        map.Input.Release(Key.LeftSuper);
        map.Frame();
        Assert.NotEqual(camera, map.Session.Cameras[name]);
        Near(V(1, 0, 0), map.Bounds("a").Min);

        map.Input.Press(MouseButton.Right);
        map.Frame();
        map.Input.Release(MouseButton.Right);
        map.Frame();
        Assert.False(map.Map.Transform.IsRunning);
        Assert.Null(map.Map.MenuView);
        Near(V(0, 0, 0), map.Bounds("a").Min);
    }

    [Fact]
    public void ADragWithTheMouseTakesItToo()
    {
        using var map = Selected();
        map.Hold(map.On(LevelView.Top, V(0.5f, 0, 0.5f)), map.On(LevelView.Top, V(1.5f, 0, 0.5f)));
        Near(V(1, 0, 0), map.Bounds("a").Min);
        map.Wheel(3);
        Near(V(1.75f, 0, 0), map.Bounds("a").Min);
        map.Input.MouseLocation += new Vector2(1, 1);
        map.Frame();
        Near(V(1.75f, 0, 0), map.Bounds("a").Min);
        map.Input.MouseLocation += new Vector2(10, 0);
        map.Frame();
        Near(V(2, 0, 0), map.Bounds("a").Min);
        map.Input.Release(MouseButton.Left);
        map.Frame(2);
        Near(V(2, 0, 0), map.Bounds("a").Min);
        Assert.Equal(2, map.Session.History.Undo.Count);
    }

    [Theory]
    [InlineData("select")]
    [InlineData("block")]
    public void WhenNothingIsMadeScrollingZooms(string tool)
    {
        using var map = Selected();
        map.Map.State.Tool = tool;
        map.Frame();
        map.Wheel(1);
        Assert.True(map.Session.Cameras["top"].Zoom < 1 / 40f);
        Assert.Equal(0, map.Map.Scroll);
        var target = map.Session.Cameras["top"].Target;
        map.Swipe(30, true);
        Assert.NotEqual(target, map.Session.Cameras["top"].Target);
    }

    [Fact]
    public void AnotherToolInTheMiddleOfItPutsItBack()
    {
        using var map = Selected();
        map.Press(Key.G);
        map.Wheel(2);
        map.Map.State.Tool = "block";
        map.Frame(2);
        Assert.False(map.Map.Transform.IsRunning);
        Assert.Null(map.Session.History.Transaction);
        Near(V(0, 0, 0), map.Bounds("a").Min);
    }
}
