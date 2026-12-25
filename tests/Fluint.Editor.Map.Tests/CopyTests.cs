//
// CopyTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Xunit;
using Xunit.Abstractions;

namespace Fluint.Editor.Map.Tests;

/// <summary>Copies of prefabs in the views: seen, clicked and moved as one object.</summary>
public class CopyTests(ITestOutputHelper output)
{
    private static MapDriver WithCopies()
    {
        var map = new MapDriver();
        Do(map, """
                [{"op": "create_box", "name": "post", "min": [-1,0,-0.5], "max": [-0.5,2,0.5], "material": "oak"},
                 {"op": "create_box", "name": "other", "min": [0.5,0,-0.5], "max": [1,2,0.5], "material": "oak"},
                 {"op": "create_entity", "name": "lamp", "class": "light", "position": [0,1,0]},
                 {"op": "make_prefab", "objects": ["post", "other", "lamp"], "prefab": "gate", "name": "gate"},
                 {"op": "place_copy", "prefab": "gate", "name": "second", "position": [0,0,4], "rotation": [0,90,0]}]
                """);
        map.Frame();
        return map;
    }

    private static void Do(MapDriver map, string json)
    {
        var result = map.Host.Editor.ExecuteJson(map.Session, json);
        Assert.True(result.Ok, result.Error?.Message);
    }

    [Fact]
    public void ACopyIsDrawnWithEverythingInItAndSharesWhatIsTheSame()
    {
        using var map = WithCopies();
        var (first, second) = (map.Map.Scene.Objects[0], map.Map.Scene.Objects[1]);
        Assert.Equal((LevelObjectKind.Copy, "gate"), (first.Kind, first.Name));
        Assert.Equal((8 + 8 + 6, 12 + 12 + 12, 6 + 6 + 8), (first.Points.Length, first.Edges.Length, first.Faces.Length));
        Assert.Same(first.Edges, second.Edges);
        Assert.Equal(8, first.Faces.Count(face => face.IsMarker));
        foreach (var item in new[] { first, second })
        {
            Assert.Equal(map.Document.BoundsOf(item.Entity), item.Bounds);
        }
    }

    [Fact]
    public void ACopyIsClickedAndDraggedAsOneObject()
    {
        using var map = WithCopies();
        map.Click(LevelView.Top, new(-0.75f, 0, -0.5f));
        Assert.Equal(["gate"], map.Selected());
        map.Drag(LevelView.Top, new(-0.75f, 0, -0.5f), new(-0.75f, 0, -2.5f));
        Assert.Equal(new Vector3(0, 0, -2), map.Document.PoseOf(map.Document.FindByName("gate")[0]).Position);
        Assert.Equal(new Vector3(0, 0, 4), map.Document.PoseOf(map.Document.FindByName("second")[0]).Position);
    }

    [Fact]
    public void ACopyHasNoEditModeAndItSaysWhatToDoInstead()
    {
        using var map = WithCopies();
        map.Click(LevelView.Top, new(-0.75f, 0, -0.5f));
        map.Press(Key.Tab);
        Assert.False(map.Map.Edit.IsOn);
        Assert.Contains("copy of a prefab", map.Map.Message.Text);
    }

    [Fact]
    public void AChangedPrefabIsDrawnInTheNextFrameAndAMissingOneIsSaid()
    {
        using var map = WithCopies();
        map.Host.Documents.Save(map.Document, "levels/x.level");
        var (version, colours) = (map.Map.Scene.Objects[0].Version, map.Map.Scene.MaterialVersion);
        var prefab = map.Host.Documents.Open("prefabs/gate.prefab");
        var session = prefab.OpenSession("other", LevelUserKind.Agent);
        Assert.True(map.Host.Editor.ExecuteJson(session, """{"op": "delete", "objects": ["lamp"]}""").Ok);
        map.Host.Documents.Save(prefab);
        map.Frame();
        Assert.Equal(16, map.Map.Scene.Objects[0].Points.Length);
        Assert.NotEqual(version, map.Map.Scene.Objects[0].Version);
        Assert.NotEqual(colours, map.Map.Scene.MaterialVersion);
        Assert.False(map.Document.IsModified);

        var trashed = map.Host.Project.Delete("prefabs/gate.prefab");
        map.Frame();
        Assert.Contains("There is no prefab", map.Map.Message.Text);
        Assert.Equal(8, map.Map.Scene.Objects[0].Points.Length);
        map.Click(LevelView.Top, new(-0.5f, 0, 0));
        Assert.Equal(["gate"], map.Selected()); // The placeholder can be selected, so also moved and deleted.

        map.Host.Project.Move(trashed, "prefabs/gate.prefab");
        map.Frame();
        Assert.Equal(16, map.Map.Scene.Objects[0].Points.Length);
        Assert.DoesNotContain("There is no prefab", map.Map.Message.Text);
    }

    private static void Quickly(MapDriver map, LevelView view, Vector3 at, int clicks)
    {
        map.MoveTo(view, at);
        map.Frame(60);
        for (var i = 0; i < clicks; i++)
        {
            map.Input.Press(MouseButton.Left);
            map.Frame(2);
            map.Input.Release(MouseButton.Left);
            map.Frame(2);
        }
    }

    [Fact]
    public void ADoubleClickOpensThePrefabOfACopy_AndStillLooksBelowOtherThings()
    {
        using var map = WithCopies();
        var opened = new List<string>();
        map.Map.OpenFile = opened.Add;
        var on = new Vector3(-0.75f, 0, -0.5f);
        Quickly(map, LevelView.Top, on, 2);
        Assert.Equal(["prefabs/gate.prefab"], opened);
        Assert.Equal(["gate"], map.Selected());

        // Slowly, the second click means what is under it, as before. Quickly it is about the copy that was clicked first.
        map.Box("floor", new(-3, -1, -0.5f), new(3, -0.5f, 0.5f));
        map.Click(LevelView.Top, on);
        map.Frame(60);
        map.Click(LevelView.Top, on);
        Assert.Equal(["floor"], map.Selected());
        map.Frame(60);
        map.Click(LevelView.Top, on);
        Assert.Equal(["gate"], map.Selected());
        Quickly(map, LevelView.Top, on, 2);
        Assert.Equal((2, "gate"), (opened.Count, map.Selected()[0]));

        // In a group it is the group that is clicked, so the first time goes inside of that, and the next opens the prefab.
        Do(map, """{"op": "group", "name": "pair", "objects": ["gate", "second"]}""");
        map.Frame();
        Quickly(map, LevelView.Top, on, 2);
        Assert.Equal((2, "gate"), (opened.Count, map.Selected()[0]));
        Assert.Equal("pair", map.Map.Inside.Current!.Name);
        Quickly(map, LevelView.Top, on, 2);
        Assert.Equal((3, "gate"), (opened.Count, map.Selected()[0]));

        // Two blocks on top of each other take turns, however fast.
        map.Box("low", new(3.5f, 0, -3), new(4.5f, 1, -2));
        map.Box("high", new(3.5f, 1, -3), new(4.5f, 2, -2));
        Quickly(map, LevelView.Top, new(3.5f, 0, -2.5f), 2);
        Assert.Equal(["low"], map.Selected());
    }

    [Fact]
    public void ARightClickSelectsAndOpensTheMenu_AndARightDragMovesTheCamera()
    {
        using var map = WithCopies();
        var on = new Vector3(-0.75f, 0, -0.5f);
        var camera = map.Session.Cameras["1"];
        Assert.Equal(LevelView.Top.Id(), Right(map.On(LevelView.Top, on), new Vector2(2, 1)));
        Assert.Equal(["gate"], map.Selected());
        Assert.Equal(camera, map.Session.Cameras["1"]); // The shaky hand moved nothing.
        map.Frame();
        Assert.Null(map.Map.MenuView);

        // What is selected stays selected with the rest, and nothing is lost beside everything.
        map.Map.Actions.SelectAll();
        Right(map.On(LevelView.Top, on), default);
        Assert.Equal(2, map.Selected().Length);
        Assert.Equal(LevelView.Top.Id(), Right(map.On(LevelView.Top, new(3, 0, -3)), default));
        Assert.Equal(2, map.Selected().Length);

        Assert.Null(Right(map.On(LevelView.Top, on), new Vector2(40, 0)));
        Assert.NotEqual(camera, map.Session.Cameras["1"]);

        // Flying without moving the mouse is no click either.
        var center = map.Map.State.Panes[LevelView.Perspective.Id()].Position + new Vector2(150, 100);
        Assert.Null(Right(center, default, Key.W));
        Assert.Equal(LevelView.Perspective.Id(), Right(center, default));

        // While the selection follows the mouse, the right button puts it back.
        map.MoveTo(LevelView.Top, on);
        map.Press(Key.G);
        Assert.True(map.Map.Transform.IsRunning);
        Assert.Null(Right(map.On(LevelView.Top, on), default));
        Assert.False(map.Map.Transform.IsRunning);
        return;

        string? Right(Vector2 from, Vector2 by, params Key[] held)
        {
            map.Input.MouseLocation = from;
            map.Frame();
            map.Input.Press(MouseButton.Right).Press(held);
            map.Frame(3);
            map.Input.MouseLocation = from + by;
            map.Frame(2);
            map.Input.Release(MouseButton.Right).Release(held);
            map.Frame();
            return map.Map.MenuView;
        }
    }

    [Theory]
    [InlineData("door", "door")]
    [InlineData("crate", "crate-7")]
    [InlineData("table", "table.leg-1", "table.leg-2", "table.top")]
    [InlineData("prefab", "table", "tap")]
    [InlineData("12", "12")]
    [InlineData("a-b", "a/b")]
    [InlineData("prefab", "../")]
    public void TheSuggestedNameIsWhatTheObjectsAreCalled(string expected, params string[] names)
    {
        using var map = new MapDriver();
        for (var i = 0; i < names.Length; i++)
        {
            map.Box("x", new(i, 0, 0), new(i + 1, 1, 1));
            var entity = map.Document.FindByName("x")[0];
            map.Document.Registry.Set(entity, new ObjectName(names[i]));
        }

        map.Frame();
        map.Map.Actions.SelectAll();
        Assert.Equal(expected, map.Map.Actions.PrefabName());
    }

    [Fact]
    public void ADragBetweenHundredsOfCopiesIsFast()
    {
        using var map = WithCopies();
        Do(map, """{"op": "duplicate", "objects": ["second"], "offset": [0,0,3], "count": 1000}""");
        map.Click(LevelView.Top, new(-0.75f, 0, -0.5f));
        map.Hold(map.On(LevelView.Top, new(-0.75f, 0, -0.5f)), map.On(LevelView.Top, new(0, 0, 0)));
        var (frames, work) = (new List<double>(), 0L);
        for (var i = 0; i < 100; i++)
        {
            map.Input.MouseLocation = map.On(LevelView.Top, new(i % 2 * 2, 0, i % 3));
            var start = Stopwatch.GetTimestamp();
            work = Math.Max(work, Measured.Bytes(() => map.Frame()));
            frames.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }

        frames.Sort();
        output.WriteLine($"1002 copies: one step of a drag {frames[50]:0.00} ms (95%: {frames[95]:0.00})");
        Assert.InRange(work, 0, 3_000_000);
        Measured.Under(50, frames[50], "one step of a drag");
    }
}
