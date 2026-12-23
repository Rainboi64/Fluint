//
// ViewTests.cs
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

public class ViewTests
{
    private static readonly Vector2 Size = new(400, 300);

    private static MapView View(LevelView kind)
    {
        return new MapView(kind, new LevelCamera(new Vector3(5, 4, 6), new Vector3(1, 1, 1), kind == LevelView.Perspective ? 60 : 0.02f), Size);
    }

    [Theory]
    [InlineData(LevelView.Top, 1, 0, 0, 0, 0, 1)]
    [InlineData(LevelView.Front, 1, 0, 0, 0, -1, 0)]
    [InlineData(LevelView.Side, 0, 0, 1, 0, -1, 0)]
    public void FlatViewsAreLaidOutAsDescribed(LevelView kind, float rightX, float rightY, float rightZ, float downX, float downY, float downZ)
    {
        var view = View(kind);
        var center = view.ToWorld(Size * 0.5f);
        Near(new Vector3(1, 1, 1), center);
        Near(center + new Vector3(rightX, rightY, rightZ), view.ToWorld(Size * 0.5f + new Vector2(50, 0)));
        Near(center + new Vector3(downX, downY, downZ), view.ToWorld(Size * 0.5f + new Vector2(0, 50)));
    }

    [Theory]
    [InlineData(LevelView.Top)]
    [InlineData(LevelView.Front)]
    [InlineData(LevelView.Side)]
    [InlineData(LevelView.Perspective)]
    public void TheScreenAndTheMatricesAgree(LevelView kind)
    {
        var view = View(kind);
        var matrix = view.ViewMatrix() * view.ProjectionMatrix();
        foreach (var world in new[] { new Vector3(0, 0, 0), new Vector3(2, 1, 0.5f), new Vector3(-1, 2, 3) })
        {
            var clip = Vector4.Transform(new Vector4(world.X, world.Y, world.Z, 1), matrix);
            var drawn = new Vector2((clip.X / clip.W + 1) * 0.5f * Size.X, (1 - clip.Y / clip.W) * 0.5f * Size.Y);
            Assert.True(view.TryToScreen(world, out var screen));
            Assert.True(Vector2.Distance(drawn, screen) < 0.05f, $"{kind}: drawn at {drawn}, calculated {screen}");

            // And back: the ray through that point goes through the place in the world.
            var ray = view.RayAt(screen);
            var along = Vector3.Dot(world - ray.Origin, ray.Direction);
            Assert.True(Vector3.Distance(ray.At(along), world) < 0.02f);
        }
    }

    [Theory]
    [InlineData(LevelView.Top)]
    [InlineData(LevelView.Side)]
    public void ZoomingKeepsWhatIsUnderTheMouse(LevelView kind)
    {
        var view = View(kind);
        var mouse = new Vector2(321, 44);
        var zoomed = new MapView(kind, view.ZoomedAt(mouse, 0.5f), Size);
        Near(view.ToWorld(mouse), zoomed.ToWorld(mouse));
        Assert.Equal(view.Camera.Zoom / 2, zoomed.Camera.Zoom, 5);
    }

    [Fact]
    public void PanningAndOrbitingIn3D()
    {
        var view = View(LevelView.Perspective);
        var panned = new MapView(LevelView.Perspective, view.Panned(new Vector2(30, -20)), Size);
        var moved = panned.ToScreen(view.Camera.Target) - view.ToScreen(view.Camera.Target);
        Assert.Equal(30, moved.X, 0.05f);
        Assert.Equal(-20, moved.Y, 0.05f);

        var pivot = new Vector3(2, 0, 0);
        var orbited = new MapView(LevelView.Perspective, view.Orbited(pivot, new Vector2(40, 10)), Size);
        Assert.True(Vector2.Distance(view.ToScreen(pivot), orbited.ToScreen(pivot)) < 0.05f);
        Assert.Equal(Vector3.Distance(view.Camera.Position, pivot), Vector3.Distance(orbited.Camera.Position, pivot), 3);
        var steep = new MapView(LevelView.Perspective, view.Looked(new Vector2(0, -500)), Size);
        Assert.InRange(steep.Forward.Y, -1, -0.999f);
        Near(view.Camera.Position, steep.Camera.Position);
    }

    [Theory]
    [InlineData(LevelView.Top)]
    [InlineData(LevelView.Front)]
    [InlineData(LevelView.Side)]
    [InlineData(LevelView.Perspective)]
    public void FramingShowsAllOfIt(LevelView kind)
    {
        var box = new LevelBounds(new Vector3(-10, 0, 3), new Vector3(20, 6, 9));
        var framed = new MapView(kind, View(kind).Framing(box), Size);
        foreach (var corner in box.Corners())
        {
            Assert.True(framed.TryToScreen(corner, out var screen));
            Assert.InRange(screen.X, 0, Size.X);
            Assert.InRange(screen.Y, 0, Size.Y);
        }
    }

    [Fact]
    public void ALineBehindTheCameraIsCutOff()
    {
        var view = View(LevelView.Perspective);
        var (from, to) = (view.Camera.Position + view.Forward * 3, view.Camera.Position - view.Forward * 3);
        Assert.True(view.ClipToFront(ref from, ref to));
        Assert.True(view.TryToScreen(to + view.Forward * 1e-3f, out _));
        Assert.False(view.TryToScreen(view.Camera.Position - view.Forward, out _));
        (from, to) = (view.Camera.Position - view.Forward, view.Camera.Position - view.Forward * 3);
        Assert.False(view.ClipToFront(ref from, ref to));
    }

    // ---- with the mouse ----

    [Fact]
    public void TheMouseMovesTheCameras()
    {
        using var map = new MapDriver();
        map.MoveTo(LevelView.Top, new Vector3(1, 0, 1));
        map.Input.MouseScrollDelta = new Vector2(0, 2);
        map.Frame();
        Assert.True(map.Session.Cameras["top"].Zoom < 1 / 40f);
        Near(new Vector3(1, 0, 1), map.Map.Cursor!.Value);

        map.Input.Press(MouseButton.Right);
        map.Frame();
        map.Input.MouseLocation += new Vector2(40, 25);
        map.Frame();
        map.Input.Release(MouseButton.Right);
        map.Frame();
        Near(new Vector3(1, 0, 1), map.Map.Cursor!.Value); // What was grabbed is still under the mouse.

        // Flying: forwards is where the camera looks, and W does not choose the gizmo meanwhile.
        map.Map.State.Gizmo = MapGizmo.Rotate;
        var before = map.Map.ViewOf(LevelView.Perspective)!;
        map.MoveTo(LevelView.Perspective, Vector3.Zero);
        map.Input.Press(MouseButton.Right).Press(Key.W);
        map.Frame(30);
        map.Input.Release(MouseButton.Right).Release(Key.W);
        map.Frame();
        var flown = map.Map.ViewOf(LevelView.Perspective)!.Camera.Position - before.Camera.Position;
        Near(before.Forward * flown.Length(), flown);
        Assert.InRange(flown.Length(), 3.5f, 4.5f); // Half a second at 8 metres per second.
        Assert.Equal(MapGizmo.Rotate, map.Map.State.Gizmo);
    }

    [Fact]
    public void TheBordersBetweenTheViewsCanBeDragged()
    {
        using var map = new MapDriver();
        map.Drag(new Vector2(400, 100), new Vector2(200, 100));
        Assert.Equal(0.25f, map.Map.State.SplitX, 2);
        Assert.Equal(0.5f, map.Map.State.SplitY, 2);
        Assert.InRange(map.Map.State.Panes[LevelView.Top].Size.X, 190, 210);
        Assert.Empty(map.Selected());
        map.Drag(new Vector2(map.Map.State.Panes[LevelView.Top].Size.X + 2, 300), new Vector2(400, 150)); // The crossing.
        Assert.Equal(0.5f, map.Map.State.SplitX, 2);
        Assert.Equal(0.25f, map.Map.State.SplitY, 2);
    }

    [Fact]
    public void FShowsTheSelectionInEveryView()
    {
        using var map = new MapDriver();
        map.Box("a", new Vector3(50, 0, 50), new Vector3(51, 1, 51));
        map.Press(Key.LeftSuper, Key.A);
        map.Press(Key.F);
        foreach (var kind in Enum.GetValues<LevelView>())
        {
            var view = map.Map.ViewOf(kind)!;
            Assert.True(Vector2.Distance(view.ToScreen(new Vector3(50.5f, 0.5f, 50.5f)), view.Size * 0.5f) < 0.1f);
        }
    }

    [Fact]
    public void InputThatBelongsToAPanelIsLeftAlone()
    {
        using var map = new MapDriver();
        map.Box("a", Vector3.Zero, Vector3.One);
        map.Input.MouseLocation = map.On(LevelView.Top, new Vector3(0.5f, 0, 0.5f));
        map.Input.Press(MouseButton.Left).Press(Key.B);
        map.Map.Update(map.Input, 0.01, false, false);
        map.Input.NextFrame();
        map.Frame(); // The button is still down when the mouse gets into the view.
        map.Input.Release(MouseButton.Left);
        map.Frame();
        Assert.Empty(map.Selected());
        Assert.Equal("select", map.Map.State.Tool);
    }
}
