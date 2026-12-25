//
// TouchpadTests.cs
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

public class TouchpadTests
{
    private static GestureSnapshot Swipe(float x, float y, bool hasBegun = true)
    {
        return new GestureSnapshot { PanDelta = new Vector2(x, y), IsTouchpadScroll = true, HasBegun = hasBegun };
    }

    private static void Do(MapDriver map, GestureSnapshot fingers)
    {
        map.Fingers = fingers;
        map.Input.MouseScrollDelta = fingers.PanDelta / 10; // It is reported as a wheel too.
        map.Frame();
    }

    [Fact]
    public void InAFlatViewThePictureFollowsTwoFingers_AndPinchingZoomsAtThePointer()
    {
        using var map = new MapDriver();
        map.MoveTo(LevelView.Top, new Vector3(1, 0, 1));
        Do(map, Swipe(40, 80));
        Assert.Equal(1 / 40f, map.Session.Cameras["1"].Zoom, 6);
        map.Frame();
        Near(new Vector3(0, 0, -1), map.Map.Cursor!.Value);

        Do(map, new GestureSnapshot { MagnificationDelta = 0.5f, HasBegun = true });
        map.Frame();
        Assert.True(map.Session.Cameras["1"].Zoom < 1 / 60f);
        Near(new Vector3(0, 0, -1), map.Map.Cursor!.Value);
        Do(map, new GestureSnapshot { MagnificationDelta = -0.5f });
        Assert.Equal(1 / 40f, map.Session.Cameras["1"].Zoom, 6);
    }

    [Fact]
    public void In3DTwoFingersCircleAroundWhatIsUnderThePointer_AndWithShiftTheyMoveTheView()
    {
        using var map = new MapDriver();
        map.Box("a", new Vector3(1, 0, 1), new Vector3(3, 2, 3));
        map.Press(Key.LeftSuper, Key.A);
        var center = new Vector3(2, 2, 2); // On top of the box.
        map.MoveTo(LevelView.Perspective, center);
        var before = map.Map.ViewOf(LevelView.Perspective.Id())!;
        Do(map, Swipe(80, 0));
        var after = map.Map.ViewOf(LevelView.Perspective.Id())!;
        Assert.True(Vector3.Distance(before.Camera.Position, after.Camera.Position) > 1);
        Assert.Equal(Vector3.Distance(before.Camera.Position, center), Vector3.Distance(after.Camera.Position, center), 3);
        Assert.True(Vector2.Distance(before.ToScreen(center), after.ToScreen(center)) < 0.1f);

        // The near side goes where the fingers go.
        var near = center + Vector3.Normalize(before.Camera.Position - center);
        Assert.True(after.ToScreen(near).X > before.ToScreen(near).X + 5);

        map.Input.Press(Key.LeftShift);
        Do(map, Swipe(30, -20));
        var panned = map.Map.ViewOf(LevelView.Perspective.Id())!;
        Near(after.Forward, panned.Forward);
        Assert.True(panned.ToScreen(center).X > after.ToScreen(center).X + 5);
    }

    [Fact]
    public void TurningTheFingersTurnsTheWorldTheSameWay()
    {
        using var map = new MapDriver();
        map.MoveTo(LevelView.Perspective, Vector3.Zero);
        var before = map.Map.ViewOf(LevelView.Perspective.Id())!;
        Do(map, new GestureSnapshot { RotationDelta = MathF.PI / 9, HasBegun = true });
        var after = map.Map.ViewOf(LevelView.Perspective.Id())!;

        // Seen from above, counter-clockwise: what was in front of the centre moves to the right.
        var front = new Vector3(before.Camera.Position.X, 0, before.Camera.Position.Z) * 0.2f;
        Assert.True(after.ToScreen(front).X > before.ToScreen(front).X + 5);
        var (from, to) = (before.Camera.Position, after.Camera.Position);
        Assert.Equal(20, Math.Abs(MathF.Atan2(from.X * to.Z - from.Z * to.X, from.X * to.X + from.Z * to.Z)) * 180 / MathF.PI, 1f);
        Assert.Equal(from.Y, to.Y, 3);
    }

    [Fact]
    public void AGestureStaysInTheViewWhereItBegan_UntilAClick()
    {
        using var map = new MapDriver();
        map.MoveTo(LevelView.Top, Vector3.Zero);
        Do(map, Swipe(10, 0));
        map.MoveTo(LevelView.Front, Vector3.Zero);
        var (top, front) = (map.Session.Cameras["1"], map.Session.Cameras["3"]);
        Do(map, Swipe(10, 0, false)); // Inertia.
        Assert.NotEqual(top, map.Session.Cameras["1"]);
        Assert.Equal(front, map.Session.Cameras["3"]);

        map.Input.Press(MouseButton.Left);
        map.Frame();
        map.Input.Release(MouseButton.Left);
        map.Frame();
        top = map.Session.Cameras["1"];
        Do(map, Swipe(10, 0, false));
        Assert.Equal(top, map.Session.Cameras["1"]);
        Assert.Equal(front, map.Session.Cameras["3"]);

        Do(map, Swipe(10, 0));
        Assert.NotEqual(front, map.Session.Cameras["3"]);
    }

    [Fact]
    public void OverAPanelTheViewsStayWhereTheyAre()
    {
        using var map = new MapDriver();
        map.MoveTo(LevelView.Top, Vector3.Zero);
        map.Frame(30);
        var before = map.Session.Cameras["1"];
        map.Map.Update(map.Input, 0.01, null, true, Swipe(10, 0));
        Do(map, Swipe(10, 0, false)); // Its inertia, with the mouse back over the view.
        Assert.Equal(before, map.Session.Cameras["1"]);
    }

    [Fact]
    public void ADoubleTapShowsTheSelection()
    {
        using var map = new MapDriver();
        map.Box("a", new Vector3(50, 0, 50), new Vector3(51, 1, 51));
        map.Press(Key.LeftSuper, Key.A);
        map.MoveTo(LevelView.Top, Vector3.Zero);
        Do(map, new GestureSnapshot { IsDoubleTap = true, HasBegun = true });
        var view = map.Map.ViewOf(LevelView.Perspective.Id())!;
        Assert.True(Vector2.Distance(view.ToScreen(new Vector3(50.5f, 0.5f, 50.5f)), view.Size * 0.5f) < 0.1f);
    }
}
