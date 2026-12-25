//
// CameraPointTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Xunit;
using static Fluint.Editor.Map.Tests.MapDriver;

namespace Fluint.Editor.Map.Tests;

/// <summary>What the 3D view turns around and zooms to: what is under the pointer.</summary>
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

    [Fact]
    public void ItTurnsAroundWhatIsUnderTheMouse_AlsoWhenSomethingElseIsSelected()
    {
        using var map = new MapDriver();
        map.Box("far", new Vector3(20, 0, 20), new Vector3(21, 1, 21));
        map.Press(Key.LeftSuper, Key.A);
        map.Box("near", new Vector3(-1, 0, -1), new Vector3(1, 2, 1));
        var corner = new Vector3(0.7f, 2, 0.6f); // On its top.
        map.MoveTo(LevelView.Perspective, corner);
        var before = View(map);
        Turn(map, new Vector2(80, 30), corner);
        Assert.True(Vector3.Distance(before.Camera.Position, View(map).Camera.Position) > 1);
        Assert.Equal(Vector3.Distance(before.Camera.Position, corner), Vector3.Distance(View(map).Camera.Position, corner), 2);
        Assert.Equal(["far"], map.Selected());
    }

    [Fact]
    public void OverNothingItIsTheGround_AndInTheSkyWhatItWasLast()
    {
        using var map = new MapDriver();
        var ground = new Vector3(2, 0, 1);
        map.MoveTo(LevelView.Perspective, ground);
        Turn(map, new Vector2(40, 0), ground);

        // As flat as it goes: the horizon is in the picture, with the last place still in it.
        Look(map, new Vector3(2, 1, 12), new Vector3(2, 1, 0));
        map.Input.MouseLocation = map.Map.State.Panes[Spatial].Position + new Vector2(200, 40);
        map.Frame();
        Turn(map, new Vector2(40, 0), ground);
    }

    [Fact]
    public void TheHorizonIsNoPlaceToTurnAround()
    {
        using var map = new MapDriver();
        Look(map, new Vector3(0, 1, 10), new Vector3(0, 0.99f, 0)); // The ground is met a kilometre away.
        var before = View(map).Camera.Position;
        Turn(map, new Vector2(40, 0), View(map).Camera.Target);
        Assert.InRange(Vector3.Distance(before, View(map).Camera.Position), 0.5f, 4);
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

    [Fact]
    public void TheTouchpadKeepsItsPlaceUntilTheNextMovement()
    {
        using var map = new MapDriver();
        map.Box("a", new Vector3(-1, 0, -1), new Vector3(1, 2, 1));
        var top = new Vector3(0.5f, 2, 0.5f);
        map.MoveTo(LevelView.Perspective, top);
        var at = View(map).ToScreen(top);
        for (var i = 0; i < 8; i++)
        {
            map.Fingers = new GestureSnapshot { PanDelta = new Vector2(20, -6), IsTouchpadScroll = true, HasBegun = i == 0 };
            map.Frame();
            Assert.True(Vector2.Distance(at, View(map).ToScreen(top)) < 0.1f);
            map.Input.MouseLocation += new Vector2(3, 0); // A thumb on the pad changes nothing.
        }

        var ground = new Vector3(3, 0, 3);
        map.MoveTo(LevelView.Perspective, ground);
        at = View(map).ToScreen(ground);
        map.Fingers = new GestureSnapshot { PanDelta = new Vector2(60, 0), IsTouchpadScroll = true, HasBegun = true };
        map.Frame();
        Assert.True(Vector2.Distance(at, View(map).ToScreen(ground)) < 0.1f);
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
