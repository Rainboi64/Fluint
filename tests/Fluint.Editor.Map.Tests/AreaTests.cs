//
// AreaTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>As many views as somebody likes, some with the same direction: everything works in each, and only the camera is its own.</summary>
public class AreaTests
{
    private static readonly LevelView[] Flat = [LevelView.Top, LevelView.Bottom, LevelView.Front, LevelView.Back, LevelView.Left, LevelView.Right];

    public static TheoryData<LevelView> FlatViews => [.. Flat];

    private static Vector3 V(float x, float y, float z)
    {
        return new Vector3(x, y, z);
    }

    // Twice as large as the first one with this direction, and somewhere else.
    private static LevelCamera Near(Vector3 target)
    {
        return new LevelCamera(target, target, 1 / 80f);
    }

    [Theory]
    [MemberData(nameof(FlatViews))]
    public void EveryDirectionIsAPicture_AndNotMirrored(LevelView direction)
    {
        var view = new MapView(direction, new LevelCamera(default, V(1, 2, 3), 0.02f), new Vector2(400, 300));
        // Right, up and towards the viewer are a right-handed system. Otherwise letters would be read from behind.
        Assert.True(Vector3.Distance(Vector3.Cross(view.Right, view.Up), -view.Forward) < 1e-6f);
        Assert.Equal(1, Math.Abs(view.Right[(int)view.Across]));
        Assert.Equal(1, Math.Abs(view.Up[(int)view.Along]));
        Assert.Equal(1, Math.Abs(view.Forward[(int)view.Depth]));
        MapDriver.Near(V(1, 2, 3) + view.Right * 2 + view.Up, view.ToWorld(view.ToScreen(V(1, 2, 3) + view.Right * 2 + view.Up)));
    }

    [Fact]
    public void ADirectionHasItsOldNamesToo()
    {
        Assert.True(LevelViews.TryParse("side", out var left));
        Assert.Equal(LevelView.Left, left);
        Assert.Equal(V(0, 0, 1), new MapView(left, default, Vector2.One).Right); // As the side view always was.
        foreach (var name in new[] { "3d", "3D", "perspective" })
        {
            Assert.True(LevelViews.TryParse(name, out var spatial));
            Assert.Equal(LevelView.Perspective, spatial);
        }

        Assert.All(LevelViews.All, view => Assert.True(LevelViews.TryParse(LevelViews.NameOf(view), out var same) && same == view));
        Assert.False(LevelViews.TryParse("inside", out _));
        Assert.False(LevelViews.TryParse(null, out _));
    }

    [Theory]
    [InlineData(LevelView.Top, LevelView.Front)]
    [InlineData(LevelView.Front, LevelView.Back)]
    [InlineData(LevelView.Front, LevelView.Perspective)]
    [InlineData(LevelView.Perspective, LevelView.Left)]
    public void AViewThatLooksFromSomewhereElse_ShowsTheSamePlaceAsLarge(LevelView from, LevelView to)
    {
        using var map = new MapDriver();
        var camera = from == LevelView.Perspective ? new LevelCamera(V(9, 5, 9), V(3, 1, 3), 60) : new LevelCamera(V(3, 1, 3), V(3, 1, 3), 0.03f);
        var id = map.Open(from, camera);
        var before = map.Map.ViewOf(id)!;
        map.Map.State.Views[id] = new MapViewInfo(to);
        map.Frame();
        var after = map.Map.ViewOf(id)!;
        Assert.Equal((to, id), (after.Direction, after.Id));
        MapDriver.Near(V(3, 1, 3), after.Camera.Target);
        Assert.Equal(before.MetresPerPoint(V(3, 1, 3)), after.MetresPerPoint(V(3, 1, 3)), 4);
        Assert.True(Vector2.Distance(after.ToScreen(V(3, 1, 3)), after.Size / 2) < 0.1f);
    }

    [Fact]
    public void TwoViewsOfOneDirectionHaveTheirOwnCameras()
    {
        using var map = new MapDriver();
        var second = map.Open(LevelView.Top, Near(V(10, 0, 0)));
        var spatial = map.Open(LevelView.Perspective, new LevelCamera(V(0, 3, 10), V(0, 1, 0), 60));
        var before = map.Session.Cameras.ToDictionary();
        map.Input.MouseLocation = map.On(second, V(10, 0, 0));
        map.Wheel(2);
        Assert.Equal(second, map.Map.State.ActiveView);
        Assert.NotEqual(before[second], map.Session.Cameras[second]);
        Assert.Equal(before["1"], map.Session.Cameras["1"]);

        map.Input.MouseLocation = map.On(spatial, V(0, 1, 0));
        map.Wheel(2);
        Assert.NotEqual(before[spatial], map.Session.Cameras[spatial]);
        Assert.Equal(before["2"], map.Session.Cameras["2"]);
    }

    [Fact]
    public void A3DViewThatIsTurnedStraightAlongAnAxisStays3D()
    {
        using var map = new MapDriver();
        map.Session.Cameras["2"] = new LevelCamera(V(0, 0, 10), Vector3.Zero, 60) { View = LevelView.Perspective };
        map.Frame(3);
        Assert.False(map.Map.ViewOf("2")!.IsFlat);
        Assert.Equal(LevelView.Perspective, map.Map.State.Views["2"].Direction);
    }

    [Theory]
    [MemberData(nameof(FlatViews))]
    public void PickingAndDraggingWorkInEveryDirection(LevelView direction)
    {
        using var map = new MapDriver();
        map.Box("a", V(-1, -1, -1), V(1, 1, 1));
        map.Box("far", V(20, 20, 20), V(21, 21, 21));
        map.Session.Selection = LevelSelection.Empty;
        var id = map.Open(direction, Near(Vector3.Zero));
        var view = map.Map.ViewOf(id)!;
        var line = view.Right; // The middle of its right line.
        map.Drag(map.On(id, line), map.On(id, line + view.Right * 0.5f + view.Up));
        Assert.Equal(["a"], map.Selected());
        MapDriver.Near(new LevelBounds(V(-1, -1, -1) + view.Right * 0.5f + view.Up, V(1, 1, 1) + view.Right * 0.5f + view.Up), map.Bounds("a"));
        map.Press(Key.LeftSuper, Key.Z);

        // The handle in the middle of the right side pulls that side and no other.
        map.Drag(map.On(id, view.Right), map.On(id, view.Right * 2));
        var box = map.Bounds("a");
        Assert.Equal(3, box.Size[(int)view.Across], 3);
        Assert.Equal(1.5f, box.Center[(int)view.Across] * view.Right[(int)view.Across] + 1, 3);
        map.Press(Key.LeftSuper, Key.Z);

        // And the one above pulls upwards.
        map.Drag(map.On(id, view.Up), map.On(id, view.Up * 2));
        box = map.Bounds("a");
        Assert.Equal(3, box.Size[(int)view.Along], 3);
        Assert.Equal(1.5f, box.Center[(int)view.Along] * view.Up[(int)view.Along] + 1, 3);
        map.Press(Key.LeftSuper, Key.Z);

        // A box around it.
        map.Session.Selection = LevelSelection.Empty;
        map.Drag(map.On(id, (view.Up - view.Right) * 1.6f), map.On(id, (view.Right - view.Up) * 1.6f));
        Assert.Equal(["a"], map.Selected());

        // G, and a number: to the right on the screen.
        map.Press(Key.G);
        map.Press(Key.D2);
        map.Press(Key.Enter);
        MapDriver.Near(view.Right * 2, map.Bounds("a").Center);
    }

    [Theory]
    [MemberData(nameof(FlatViews))]
    public void BlocksAreDrawnInEveryDirection_AsRectanglesAndAsShapes(LevelView direction)
    {
        using var map = new MapDriver();
        map.Session.Grid = new LevelGrid(0.5f, true);
        map.Map.State.LastBlock = new LevelBounds(V(0.5f, 0.5f, 0.5f), V(2, 2, 2));
        var id = map.Open(direction, Near(Vector3.Zero));
        var view = map.Map.ViewOf(id)!;
        map.Press(Key.B);
        map.Drag(map.On(id, Vector3.Zero), map.On(id, view.Right + view.Up));
        var box = map.Bounds("box-1");
        Assert.Equal((1, 1, 1.5f), (box.Size[(int)view.Across], box.Size[(int)view.Along], box.Size[(int)view.Depth]));

        // Scrolling makes it deeper towards the viewer.
        var near = Vector3.Dot(box.Center, -view.Forward);
        map.Wheel(1);
        Assert.Equal(2, map.Bounds("box-1").Size[(int)view.Depth], 3);
        Assert.True(Vector3.Dot(map.Bounds("box-1").Center, -view.Forward) > near);

        foreach (var point in new[] { -view.Right, -view.Right * 2, -view.Right * 2 - view.Up, -view.Right })
        {
            map.Input.MouseLocation = map.On(id, point);
            map.Frame();
            map.Input.Press(MouseButton.Left);
            map.Frame();
            map.Input.Release(MouseButton.Left);
            map.Frame(30);
        }

        Assert.Equal(2, map.Document.Objects().Count);
        Assert.Empty(map.Document.Objects().Where(thing => map.Document.TryGetSolid(thing, out var solid) && solid.SignedVolume() <= 0));
    }

    [Fact]
    public void ADragBelongsToTheViewWhereItBegan_AlsoWhenItEndsInAnotherOfTheSameDirection()
    {
        using var map = new MapDriver();
        map.Box("a", V(-1, 0, -1), V(1, 1, 1));
        map.Session.Selection = LevelSelection.Empty;
        var second = map.Open(LevelView.Top, Near(V(50, 0, 50)));
        var from = map.On("1", V(1, 0, 0));
        var to = map.On(second, V(50, 0, 50));
        var by = map.Map.ViewOf("1")!.ToWorld(to - map.Map.State.Panes["1"].Position) - V(1, 0, 0);
        map.Hold(from, to);
        Assert.Equal("1", map.Map.State.ActiveView);
        Assert.True(map.Map.IsDragging);
        map.Input.Release(MouseButton.Left);
        map.Frame();
        Assert.True(Vector3.Distance(V(0, 0.5f, 0) + by * V(1, 0, 1), map.Bounds("a").Center) < 0.6f); // On the grid.
        Assert.Equal(second, Frame());
        return;

        string Frame()
        {
            map.Frame();
            return map.Map.State.ActiveView;
        }
    }

    [Fact]
    public void EditModeWorksInTheSecondViewOfADirection()
    {
        using var map = new MapDriver();
        map.Box("a", V(0, 0, 0), V(2, 2, 2));
        map.Press(Key.LeftSuper, Key.A);
        var id = map.Open(LevelView.Back, Near(V(1, 1, 0)));
        map.Input.MouseLocation = map.On(id, V(2.4f, 1, 0));
        map.Press(Key.Tab);
        map.Press(Key.D1);
        var view = map.Map.ViewOf(id)!;
        // The upper corners, with a box from the upper left to the right.
        map.Drag(map.On(id, V(2.3f, 2.3f, 0)), map.On(id, V(-0.3f, 1.7f, 0)));
        Assert.Equal(4, map.Session.Selection.Picked.Count());
        map.Press(Key.G);
        map.Input.MouseLocation += new Vector2(0, -80); // One metre up.
        map.Frame();
        map.Press(Key.Enter);
        Assert.Equal(3, map.Bounds("a").Size.Y, 3);
        Assert.Equal(LevelView.Back, view.Direction);
    }

    [Fact]
    public void TheBrushPaintsInTheSecond3DView()
    {
        using var map = BrushTests.Painting();
        map.Box("floor", V(-5, -1, -5), V(5, 0, 5));
        var id = map.Open(LevelView.Perspective, new LevelCamera(V(0, 8, 8), Vector3.Zero, 60));
        var before = map.Document.Objects().Count;
        map.Drag(map.On(id, V(-2, 0, 0)), map.On(id, V(2, 0, 0)));
        Assert.True(map.Document.Objects().Count >= before + 4, $"{map.Document.Objects().Count - before}");
    }

    [Fact]
    public void LinesGoOnInAnotherViewWhenTheirsIsClosed()
    {
        using var map = new MapDriver();
        map.Session.Grid = new LevelGrid(0.5f, true);
        var id = map.Open(LevelView.Top, Near(Vector3.Zero));
        map.Press(Key.B);
        Click(id, V(0, 0, 0));
        Click(id, V(1, 0, 0));
        map.More.Remove(id);
        map.Map.State.Views.Remove(id);
        map.Frame();
        Click("1", V(1, 0, 1));
        Click("1", V(0, 0, 0));
        var box = Assert.Single(map.Document.Objects());
        MapDriver.Near(V(1, map.Map.State.LastBlock.Size.Y, 1), map.Document.BoundsOf(box)!.Value.Size);
        return;

        void Click(string view, Vector3 at)
        {
            map.Input.MouseLocation = map.On(view, at);
            map.Frame();
            map.Input.Press(MouseButton.Left);
            map.Frame();
            map.Input.Release(MouseButton.Left);
            map.Frame(30);
        }
    }

    [Fact]
    public void ANameMeansTheViewThatWasUsedLast()
    {
        using var map = new MapDriver();
        var second = map.Open(LevelView.Top);
        var state = map.Map.State;
        Assert.Equal("3", state.FindView("front"));
        Assert.Equal("4", state.FindView("side"));
        Assert.Equal("2", state.FindView("3d"));
        Assert.Equal(second, state.FindView(second));
        Assert.Null(state.FindView("back"));
        Assert.Null(state.FindView("9"));
        map.Input.MouseLocation = map.On(second, V(1, 0, 1));
        map.Frame();
        map.MoveTo(LevelView.Front, V(1, 1, 1));
        Assert.Equal(second, state.FindView("top"));
        map.MoveTo(LevelView.Top, V(1, 0, 1));
        map.MoveTo(LevelView.Front, V(1, 1, 1));
        Assert.Equal("1", state.FindView("top"));
    }
}
