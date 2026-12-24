//
// MapDriver.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Editor.Map;
using Fluint.Editor.Map.Tools;
using Fluint.Implementation.Geometry.Tests.Support;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Mathematics;
using Fluint.Levels.Tests;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>
///     A map editor with real modules and a real level, operated by a made-up mouse and keyboard, frame by frame. World
///     positions are used to say where to click, so that a test reads like what a person does.
/// </summary>
internal sealed class MapDriver : IDisposable
{
    public MapDriver(TestHost? host = null, IReadOnlyList<IMapTool>? tools = null)
    {
        Host = host ?? new TestHost(workspace: new LevelWorkspace(Directory.CreateTempSubdirectory("fluint-map-").FullName));
        tools ??= [new SelectTool(), new BlockTool(), new ElementTool()];
        Map = new MapController(Host.Workspace, Host.Editor, Host.Documents, Host.Packet.GetSingleton<ISolidTriangulator>(), () => tools, prefabs: Host.Packet.GetSingleton<IPrefabs>(),
            materials: Host.Packet.GetSingleton<IMaterials>(), images: Host.Packet.GetSingleton<IMaterialImages>());

        // Four views of 398 x 298 points. The flat ones show 1 metre as 40 points, with the origin in the middle.
        foreach (var view in new[] { LevelView.Top, LevelView.Front, LevelView.Side })
        {
            Map.Session.Cameras[MapView.NameOf(view)] = new LevelCamera(Vector3.Zero, Vector3.Zero, 1 / 40f);
        }

        Map.Session.Cameras["perspective"] = new LevelCamera(new Vector3(6, 6, 8), Vector3.Zero, 60);
        Frame();
    }

    public TestHost Host { get; }

    public MapController Map { get; }

    public ScriptedInput Input { get; } = new();

    /// <summary>For the next frame.</summary>
    public GestureSnapshot Fingers { get; set; }

    public LevelDocument Document => Map.Document;

    public LevelSession Session => Map.Session;

    public void Dispose()
    {
        Host.Dispose();
    }

    /// <summary>The view under the mouse, as the panels would report it.</summary>
    public LevelView? Over => Map.State.Panes.Where(pane => pane.Value.Contains(Input.MouseLocation)).Select(pane => (LevelView?)pane.Key).FirstOrDefault();

    // Where the workspace "Map" has the views, in a space of 800 x 600 points.
    private void Arrange()
    {
        Map.State.Panes.Clear();
        foreach (var (view, at) in ((LevelView, Vector2)[])
                 [
                     (LevelView.Top, Vector2.Zero), (LevelView.Perspective, new Vector2(402, 0)), (LevelView.Front, new Vector2(0, 302)),
                     (LevelView.Side, new Vector2(402, 302))
                 ])
        {
            if (Map.State.Maximised is null || Map.State.Maximised == view)
            {
                Map.State.Panes[view] = Map.State.Maximised == null ? new MapPane(at, new Vector2(398, 298)) : new MapPane(Vector2.Zero, new Vector2(800, 600));
            }
        }
    }

    public void Frame(int count = 1)
    {
        for (var i = 0; i < count; i++)
        {
            Arrange();
            Map.Update(Input, 1 / 60.0, Over, true, Fingers);
            Fingers = default;
            Input.NextFrame();
            Input.MouseScrollDelta = Vector2.Zero;
        }
    }

    public Vector2 On(LevelView view, Vector3 world)
    {
        return Map.State.Panes[view].Position + Map.ViewOf(view)!.ToScreen(world);
    }

    public void MoveTo(LevelView view, Vector3 world)
    {
        Input.MouseLocation = On(view, world);
        Frame();
    }

    public void Click(LevelView view, Vector3 world, params Key[] held)
    {
        MoveTo(view, world);
        Input.Press(held).Press(MouseButton.Left);
        Frame();
        Input.Release(MouseButton.Left);
        Frame();
        Input.Release(held);
        Frame();
    }

    /// <summary>Drags in several steps, like a hand does.</summary>
    public void Drag(LevelView view, Vector3 from, Vector3 to, params Key[] held)
    {
        Drag(On(view, from), On(view, to), held);
    }

    public void Drag(Vector2 from, Vector2 to, params Key[] held)
    {
        Hold(from, to, held);
        Input.Release(MouseButton.Left);
        Frame();
        Input.Release(held);
        Frame();
    }

    /// <summary>Like <see cref="Drag(Vector2,Vector2,Key[])" />, but the button stays down.</summary>
    public void Hold(Vector2 from, Vector2 to, params Key[] held)
    {
        Input.MouseLocation = from;
        Frame();
        Input.Press(held).Press(MouseButton.Left);
        Frame();
        for (var i = 1; i <= 5; i++)
        {
            Input.MouseLocation = from + (to - from) * (i / 5f);
            Frame();
        }
    }

    /// <summary>Turns the wheel, positive away from the hand.</summary>
    public void Wheel(float notches)
    {
        Input.MouseScrollDelta = new Vector2(0, notches);
        Frame();
    }

    /// <summary>Two fingers on the touchpad go up by some points in one frame.</summary>
    public void Swipe(float away, bool begins = false, bool glides = false, bool isInverted = false)
    {
        var by = new Vector2(0, isInverted ? -away : away);
        Fingers = new GestureSnapshot
            { PanDelta = by, GlideDelta = glides ? by : Vector2.Zero, IsTouchpadScroll = true, HasBegun = begins, IsScrollInverted = isInverted };
        Input.MouseScrollDelta = by / 10; // It is reported as a wheel too.
        Frame();
    }

    public void Press(params Key[] keys)
    {
        Input.Press(keys);
        Frame();
        Input.Release(keys);
        Frame();
    }

    public void Box(string name, Vector3 min, Vector3 max, LevelSession? session = null)
    {
        var result = Host.Editor.ExecuteJson(session ?? Session, LevelJson.Serialize(new { op = "create_box", name, min, max }));
        Assert.True(result.Ok, result.Error?.Message);
        Frame();
    }

    public LevelBounds Bounds(string name)
    {
        return Document.BoundsOf(Assert.Single(Document.FindByName(name)))!.Value;
    }

    public string[] Selected()
    {
        return [.. Session.SelectedObjects().Select(Document.NameOf)];
    }

    public static void Near(Vector3 expected, Vector3 actual)
    {
        Assert.True(Vector3.Distance(expected, actual) < 1e-3f, $"Expected {expected}, found {actual}.");
    }

    public static void Near(LevelBounds expected, LevelBounds actual)
    {
        Near(expected.Min, actual.Min);
        Near(expected.Max, actual.Max);
    }
}
