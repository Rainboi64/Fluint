//
// CameraPointTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Linq;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Xunit;
using static Fluint.Editor.Map.Tests.MapDriver;

namespace Fluint.Editor.Map.Tests;

/// <summary>The 3D view turns around the selection, or else around the middle of the view, and zooms to what is under the pointer.</summary>
public class CameraPointTests
{
    private const string Spatial = "2";

    private static MapView View(MapDriver map)
    {
        return map.Map.ViewOf(Spatial)!;
    }

    private static void Look(MapDriver map, Vector3 from, Vector3 to)
    {
        map.Session.Cameras[Spatial] = new LevelCamera(from, to, 60) { View = LevelView.Perspective };
        map.Input.MouseLocation = map.Map.State.Panes[Spatial].Position + map.Map.State.Panes[Spatial].Size / 2;
        map.Frame(40); // Longer than a movement lasts.
    }

    // Moves the mouse in small steps with a button down, and says how far a place moved on the screen, relative to the mouse going nowhere.
    private static void Turn(MapDriver map, Vector2 by, Vector3 still, params Key[] held)
    {
        var at = View(map).ToScreen(still);
        map.Input.Press(held).Press(MouseButton.Middle);
        map.Frame();
        Assert.True(Vector2.Distance(at, View(map).ToScreen(still)) < 0.05f, "It jumped when the button went down.");
        for (var i = 0; i < 10; i++)
        {
            map.Input.MouseLocation += by / 10;
            map.Frame();
            Assert.True(Vector2.Distance(at, View(map).ToScreen(still)) < 0.1f, $"After step {i} it was at {View(map).ToScreen(still)} and not {at}.");
        }

        map.Input.Release(MouseButton.Middle).Release(held);
        map.Frame();
    }

    private static LevelCamera TurnedFrom(MapDriver map, Vector2 mouse, Action<MapDriver> turn)
    {
        var before = map.Session.Cameras[Spatial];
        map.Input.MouseLocation = map.Map.State.Panes[Spatial].Position + mouse;
        map.Frame(40);
        turn(map);
        var after = map.Session.Cameras[Spatial];
        Assert.True(Vector3.Distance(before.Position, after.Position) > 0.5f);
        map.Session.Cameras[Spatial] = before;
        map.Frame(40);
        return after;
    }

    private static void Drag(MapDriver map, MouseButton button, params Key[] held)
    {
        map.Input.Press(held).Press(button);
        map.Frame();
        for (var i = 0; i < 6; i++)
        {
            map.Input.MouseLocation += new Vector2(12, 3);
            map.Frame();
        }

        map.Input.Release(button).Release(held);
        map.Frame();
    }

    private static void Slide(MapDriver map)
    {
        for (var i = 0; i < 6; i++)
        {
            map.Fingers = new GestureSnapshot { PanDelta = new Vector2(12, -3), IsTouchpadScroll = true, HasBegun = i == 0 };
            map.Frame();
            map.Input.MouseLocation += new Vector2(3, 0); // A thumb on the pad changes nothing.
        }
    }

    private static void Rotate(MapDriver map)
    {
        map.Fingers = new GestureSnapshot { RotationDelta = 0.4f, HasBegun = true };
        map.Frame();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhereTheMouseIsDoesNotMatter(bool isSelected)
    {
        using var map = new MapDriver();
        map.Box("near", new Vector3(2, 0, 3), new Vector3(3, 2, 4));
        map.Box("far", new Vector3(-6, 0, -6), new Vector3(-4, 3, -5));
        if (isSelected)
        {
            Select(map, "far");
        }

        foreach (var turn in (Action<MapDriver>[])[map => Drag(map, MouseButton.Middle), map => Drag(map, MouseButton.Right, Key.LeftAlt), Slide, Rotate])
        {
            var first = TurnedFrom(map, new Vector2(199, 149), turn);
            foreach (var mouse in (Vector2[])[new(20, 20), new(300, 40), new(60, 250), View(map).ToScreen(new Vector3(2.5f, 1, 4))])
            {
                Assert.Equal(first, TurnedFrom(map, mouse, turn));
            }
        }
    }

    private static void Select(MapDriver map, params string[] names)
    {
        map.Session.Selection = LevelSelection.Of([.. names.Select(name => map.Document.IdOf(map.Document.FindByName(name).Single()))]);
        map.Frame();
    }

    [Fact]
    public void ItTurnsAroundTheSelection_AlsoAroundSeveralThings_AndSelectingMovesNothing()
    {
        using var map = new MapDriver();
        map.Box("a", new Vector3(-4, 0, -1), new Vector3(-2, 2, 1));
        map.Box("b", new Vector3(2, 0, -1), new Vector3(3, 4, 1));
        map.MoveTo(LevelView.Perspective, new Vector3(3, 0, 4));
        var before = map.Session.Cameras[Spatial];
        Select(map, "a");
        Assert.Equal(before, map.Session.Cameras[Spatial]);
        Turn(map, new Vector2(80, 30), new Vector3(-3, 1, 0));
        Select(map, "a", "b");
        Turn(map, new Vector2(80, 30), new Vector3(-0.5f, 2, 0));
        Assert.Equal(["a", "b"], map.Selected());
    }

    [Fact]
    public void WhatIsPartlyInTheViewCounts_AndWhatIsOutsideDoesNot()
    {
        using var map = new MapDriver();
        map.Box("wall", new Vector3(1, 0, -1), new Vector3(11, 1, 0));
        map.Box("away", new Vector3(30, 0, 0), new Vector3(31, 1, 1));
        map.Box("behind", new Vector3(-1, 0, 20), new Vector3(1, 2, 22));
        Look(map, new Vector3(0, 1, 6), new Vector3(0, 1, 0));
        Select(map, "wall");
        var middle = new Vector3(6, 0.5f, -0.5f);
        Assert.True(View(map).ToScreen(middle).X > View(map).Size.X); // Only its end is in the picture.
        Turn(map, new Vector2(-20, 0), middle);

        foreach (var name in (string[])["away", "behind"])
        {
            Look(map, new Vector3(0, 1, 6), new Vector3(0, 1, 0));
            Select(map, name);
            Turn(map, new Vector2(40, 10), new Vector3(0, 1, 0));
        }
    }

    [Fact]
    public void FromInsideOfTheSelectionItIsTheMiddleOfTheView_AndASideThatFillsTheViewCounts()
    {
        using var map = new MapDriver();
        map.Box("hall", new Vector3(-10, 0, -10), new Vector3(20, 6, 10));
        Select(map, "hall");
        Look(map, new Vector3(0, 2, 5), new Vector3(0, 2, 0));
        Turn(map, new Vector2(40, 10), new Vector3(0, 2, 0));
        Look(map, new Vector3(3, 3, 12), new Vector3(3, 3, 0)); // No corner and no edge of it is in the picture.
        Turn(map, new Vector2(40, 10), new Vector3(5, 3, 0));
    }

    [Fact]
    public void WithNothingSelectedItIsTheMiddle_AlsoAfterMovingAside()
    {
        using var map = new MapDriver();
        map.Box("a", new Vector3(-1, 0, 3), new Vector3(1, 1, 4)); // In front of the middle, and nobody asked for it.
        Look(map, new Vector3(0, 3, 12), new Vector3(0, 1, 0));
        Turn(map, new Vector2(40, 10), new Vector3(0, 1, 0));
        var before = View(map);
        Drag(map, MouseButton.Middle, Key.LeftShift);
        var after = View(map);
        Near(after.Camera.Position - before.Camera.Position, after.Camera.Target - before.Camera.Target);
        Assert.True(Vector3.Distance(before.Camera.Target, after.Camera.Target) > 0.3f);
        Turn(map, new Vector2(40, 10), after.Camera.Target);
    }

    [Fact]
    public void ShowingSomethingSetsThePoint()
    {
        using var map = new MapDriver();
        map.Box("a", new Vector3(20, 0, 20), new Vector3(24, 2, 21));
        Select(map, "a");
        map.Press(Key.F);
        map.Session.Selection = LevelSelection.Empty;
        Turn(map, new Vector2(40, 10), new Vector3(22, 1, 20.5f));
    }

    [Fact]
    public void AfterZoomingItIsAsDeepAsWhatIsInTheMiddle_AndStaysThere()
    {
        using var map = new MapDriver();
        map.Box("wall", new Vector3(-20, 0, -1), new Vector3(20, 20, 0));
        map.Box("post", new Vector3(3, 0, 10), new Vector3(3.5f, 4, 10.5f));
        Look(map, new Vector3(0, 2, 20), new Vector3(0, 2, 19));
        map.MoveTo(LevelView.Perspective, new Vector3(3.2f, 2, 10.5f));
        map.Wheel(1);
        map.Wheel(1);
        var zoomed = View(map);
        map.Frame(40);
        Assert.Equal(zoomed.Camera, View(map).Camera); // Nothing happens by itself.
        var middle = zoomed.RayAt(zoomed.Size / 2);
        Turn(map, new Vector2(10, 0), middle.At(-middle.Origin.Z / middle.Direction.Z));

        // Something new is in the middle, and nobody has zoomed: the point is still on the wall.
        var target = View(map).Camera.Target;
        map.Box("new", new Vector3(-20, 0, 5), new Vector3(20, 20, 6));
        Turn(map, new Vector2(30, 5), target);
        Turn(map, new Vector2(30, 5), target);
    }

    [Fact]
    public void AfterFlyingItIsLookedUpToo_ButACommandSaysItItself()
    {
        using var map = new MapDriver();
        map.Box("wall", new Vector3(-50, 0, -1), new Vector3(50, 20, 0));
        Look(map, new Vector3(0, 2, 20), new Vector3(0, 2, 19));
        map.Input.Press(MouseButton.Right).Press(Key.W);
        map.Frame(20);
        map.Input.Release(MouseButton.Right).Release(Key.W);
        map.Frame();
        Turn(map, new Vector2(20, 0), new Vector3(0, 2, 0));
        Look(map, new Vector3(0, 2, 20), new Vector3(0, 2, 12));
        Turn(map, new Vector2(20, 0), new Vector3(0, 2, 12));
    }

    [Fact]
    public void WhereNothingIsInTheMiddle_TheDepthOfTheZoomStays()
    {
        using var map = new MapDriver();
        Look(map, new Vector3(0, 1, 10), new Vector3(0, 0.99f, 0)); // The ground is met a kilometre away.
        map.Wheel(1);
        var before = View(map).Camera;
        Turn(map, new Vector2(40, 0), before.Target);
        Assert.InRange(Vector3.Distance(before.Position, View(map).Camera.Position), 0.5f, 4);
    }

    [Fact]
    public void InEditModeItIsTheBlock()
    {
        using var map = new MapDriver();
        map.Box("block", new Vector3(-1, 0, -1), new Vector3(1, 2, 1));
        map.Press(Key.LeftSuper, Key.A);
        map.Press(Key.Tab);
        Assert.True(map.Map.Edit.IsOn);
        map.MoveTo(LevelView.Perspective, new Vector3(3, 0, 2));
        Turn(map, new Vector2(60, 20), new Vector3(0, 1, 0));
    }

    // ---- zooming ----

    // A wall across the way at z = 0, 20 cm thick, with a doorway in the middle and a second wall 6 metres behind it.
    private static MapDriver WithDoor()
    {
        var map = new MapDriver();
        map.Box("left", new Vector3(-5, 0, -0.2f), new Vector3(-0.5f, 3, 0));
        map.Box("right", new Vector3(0.5f, 0, -0.2f), new Vector3(5, 3, 0));
        map.Box("above", new Vector3(-0.5f, 2.1f, -0.2f), new Vector3(0.5f, 3, 0));
        map.Box("behind", new Vector3(-5, 0, -6.2f), new Vector3(5, 3, -6));
        return map;
    }

    [Fact]
    public void ZoomingGoesThroughADoorway()
    {
        using var map = WithDoor();
        Look(map, new Vector3(0, 1.5f, 5), new Vector3(0, 1.5f, 0));
        var before = 5f;
        for (var i = 0; i < 12; i++)
        {
            map.Wheel(1);
            var now = View(map).Camera.Position;
            Assert.Equal(0, now.X, 0.05f);
            Assert.InRange(before - now.Z, 0.2f, 1.5f); // Never stuck, and never a leap.
            before = now.Z;
        }

        Assert.InRange(before, -5.9f, -2);
    }

    [Fact]
    public void InFrontOfAWallItStops_AndTheNextNotchGoesThrough()
    {
        using var map = WithDoor();
        Look(map, new Vector3(2, 1.5f, 5), new Vector3(2, 1.5f, 0));
        map.Wheel(5);
        map.Wheel(5);
        map.Wheel(5);
        map.Wheel(5);
        Assert.Equal(0.15f, View(map).Camera.Position.Z, 2);
        map.Wheel(1);
        Assert.InRange(View(map).Camera.Position.Z, -0.2f, 0);
        map.Wheel(1); // Out of the wall, towards what can be seen behind it.
        Assert.InRange(View(map).Camera.Position.Z, -1.5f, -0.2f);
    }

    [Fact]
    public void WhatGlidesOnDoesNotGoThroughAWall()
    {
        using var map = WithDoor();
        Look(map, new Vector3(2, 1.5f, 2), new Vector3(2, 1.5f, 0));
        map.Input.Press(Key.LeftSuper);
        for (var i = 0; i < 60; i++)
        {
            map.Swipe(20, i == 0, i > 5);
        }

        Assert.Equal(0.15f, View(map).Camera.Position.Z, 2);
        map.Swipe(20, true);
        Assert.InRange(View(map).Camera.Position.Z, -0.2f, 0);
    }

    [Fact]
    public void InAndOutAgainEndsWhereItBegan_WithThePlaceUnderTheMouse()
    {
        using var map = WithDoor();
        Look(map, new Vector3(1, 4, 12), new Vector3(0, 1, 0));
        var place = new Vector3(3, 1.2f, 0);
        map.MoveTo(LevelView.Perspective, place);
        var before = View(map);
        var at = before.ToScreen(place);
        for (var i = 0; i < 4; i++)
        {
            map.Wheel(1);
            Assert.True(Vector2.Distance(at, View(map).ToScreen(place)) < 0.1f);
        }

        Assert.True(Vector3.Distance(View(map).Camera.Position, place) < Vector3.Distance(before.Camera.Position, place) * 0.65f);
        for (var i = 0; i < 4; i++)
        {
            map.Wheel(-1);
        }

        Near(before.Camera.Position, View(map).Camera.Position);
        Near(before.Forward, View(map).Forward);
    }

    [Fact]
    public void InTheSkyItGoesOnToo()
    {
        using var map = new MapDriver();
        Look(map, new Vector3(0, 2, 0), new Vector3(0, 3, -1));
        for (var i = 0; i < 30; i++)
        {
            var before = View(map).Camera.Position;
            map.Wheel(1);
            Assert.InRange(Vector3.Distance(before, View(map).Camera.Position), 0.2f, 2);
        }
    }
}
