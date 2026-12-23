//
// CopyTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Diagnostics;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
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

    [Fact]
    public void ADragBetweenHundredsOfCopiesIsFast()
    {
        using var map = WithCopies();
        Do(map, """{"op": "duplicate", "objects": ["second"], "offset": [0,0,3], "count": 1000}""");
        map.Click(LevelView.Top, new(-0.75f, 0, -0.5f));
        map.Hold(map.On(LevelView.Top, new(-0.75f, 0, -0.5f)), map.On(LevelView.Top, new(0, 0, 0)));
        var frames = new List<double>();
        for (var i = 0; i < 100; i++)
        {
            map.Input.MouseLocation = map.On(LevelView.Top, new(i % 2 * 2, 0, i % 3));
            var start = Stopwatch.GetTimestamp();
            map.Frame();
            frames.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }

        frames.Sort();
        output.WriteLine($"1002 copies: one step of a drag {frames[50]:0.00} ms (95%: {frames[95]:0.00})");
        Assert.True(frames[50] < 50, $"{frames[50]} ms");
    }
}
