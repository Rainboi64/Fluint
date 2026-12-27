//
// BrushTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text.Json;
using Fluint.Editor.Map.Tools;
using Fluint.Implementation.Geometry.Tests.Support;
using Fluint.Layer.Commands;
using Fluint.Layer.Ecs;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Levels.Tests;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>Painting, as a person does it.</summary>
[Collection("ImGui")] // ImGui has one current context for the whole process, so these take turns.
public class BrushTests
{
    private const string Post = "prefabs/post.prefab";

    internal static MapDriver Painting()
    {
        var host = new TestHost(workspace: new LevelWorkspace(Directory.CreateTempSubdirectory("fluint-map-").FullName));
        var map = new MapDriver(host, [new SelectTool(), new BlockTool(), new BrushTool(host.Packet.GetSingleton<IStrokes>(), host.Project), new ElementTool()]);
        MakePost(host.Editor, map.Session);
        map.Map.State.Brush = new Brush(Post, 1);
        map.Press(Key.P);
        Assert.Equal(BrushTool.ToolId, map.Map.State.Tool);
        return map;
    }

    // One metre high, and with nothing of it left in the level.
    private static void MakePost(ILevelEditor editor, LevelSession session)
    {
        var result = editor.ExecuteJson(session, """
            [{"op":"create_box","name":"x","min":[-0.5,0,-0.5],"max":[0.5,1,0.5]},{"op":"make_prefab","objects":["x"],"prefab":"post","name":"first"},{"op":"delete","objects":["first"]}]
            """);
        Assert.True(result.Ok, result.Error?.Message);
    }

    private static List<Pose> Painted(MapDriver map)
    {
        return [.. map.Document.Objects().Where(map.Document.Registry.Has<PrefabLink>).Select(map.Document.PoseOf)];
    }

    [Fact]
    public void AClickPlantsOneThingOnWhatIsSeenAndItIsSelected()
    {
        using var map = Painting();
        map.Box("table", new Vector3(-2, 0, -2), new Vector3(2, 1, 2));
        map.Click(LevelView.Top, new Vector3(1.1f, 0, 0.4f));
        MapDriver.Near(new Vector3(1, 1, 0.5f), Assert.Single(Painted(map)).Position); // On the grid, and as high as the table.
        Assert.Equal(["post-1"], map.Selected());

        // The wall that the front view looks at, and next to it nothing.
        map.Click(LevelView.Front, new Vector3(1, 0.5f, 0));
        MapDriver.Near(new Vector3(1, 0.5f, 2), Painted(map)[^1].Position);
        map.Click(LevelView.Top, new Vector3(4, 0, 0));
        MapDriver.Near(new Vector3(4, 0, 0), Painted(map)[^1].Position);
    }

    [Fact]
    public void ADragIsOneUndoStepAndShowsBeforeWhatWillCome()
    {
        using var map = Painting();
        map.Box("floor", new Vector3(-4, -1, -3), new Vector3(4, 0, 3));
        var steps = map.Session.History.Undo.Count;
        map.Hold(map.On(LevelView.Top, new Vector3(-3, 0, 0)), map.On(LevelView.Top, new Vector3(3, 0, 0)));
        Assert.Contains("7 × post", map.Map.Hint);
        Assert.Empty(Painted(map)); // Nothing is in the level yet.
        Assert.False(map.Map.IsDragging);
        map.Input.Release(MouseButton.Left);
        map.Frame();
        Assert.Equal(7, Painted(map).Count);
        Assert.Equal(steps + 1, map.Session.History.Undo.Count);
        Assert.Equal(7, map.Selected().Length);
        map.Host.Editor.Undo(map.Session);
        Assert.Empty(Painted(map));
    }

    [Fact]
    public void ScrollingInAStrokeChangesTheDistance_OrTheWidthWhenItHasOne()
    {
        using var map = Painting();
        map.Session.Grid = new LevelGrid(0.5f, true);
        var camera = map.Session.Cameras["1"];
        map.Hold(map.On(LevelView.Top, new Vector3(-3, 0, 0)), map.On(LevelView.Top, new Vector3(3, 0, 0)));
        map.Wheel(4);
        Assert.Equal(3, map.Map.State.Brush.Spacing);
        Assert.Contains("3 × post", map.Map.Hint);
        map.Wheel(-20);
        Assert.Equal(0.5f, map.Map.State.Brush.Spacing);
        map.Map.State.Brush = map.Map.State.Brush with { Width = 1, Spacing = 1 };
        map.Wheel(1);
        Assert.Equal((1.5f, 1f), (map.Map.State.Brush.Width, map.Map.State.Brush.Spacing));
        Assert.Equal(camera, map.Session.Cameras["1"]);
        map.Input.Release(MouseButton.Left);
        map.Frame();
        map.Wheel(1);
        Assert.NotEqual(camera, map.Session.Cameras["1"]);
    }

    [Fact]
    public void EscapeGivesUpTheStrokeAndTheSecondLeavesTheTool()
    {
        using var map = Painting();
        map.Hold(map.On(LevelView.Top, new Vector3(-3, 0, 0)), map.On(LevelView.Top, new Vector3(3, 0, 0)));
        map.Press(Key.Escape);
        map.Input.Release(MouseButton.Left);
        map.Frame();
        Assert.Empty(Painted(map));
        Assert.Equal(BrushTool.ToolId, map.Map.State.Tool);
        map.Press(Key.Escape);
        Assert.Equal(SelectTool.ToolId, map.Map.State.Tool);
    }

    [Fact]
    public void ShiftDrawsAStraightLine_AndByHandACornerStays()
    {
        using var map = Painting();
        map.Drag(LevelView.Top, new Vector3(-3, 0, 1), new Vector3(3, 0, 1), Key.LeftShift);
        Assert.Equal(7, Painted(map).Count);
        Assert.All(Painted(map), pose => Assert.Equal(1, pose.Position.Z, 3));
        map.Host.Editor.Undo(map.Session);

        // By hand: a corner that is not on the way from the first to the last point.
        map.Input.MouseLocation = map.On(LevelView.Top, new Vector3(-3, 0, -3));
        map.Frame();
        map.Input.Press(MouseButton.Left);
        map.Frame();
        foreach (var x in Enumerable.Range(-5, 6))
        {
            map.MoveTo(LevelView.Top, new Vector3(x / 2f, 0, -3));
        }

        foreach (var z in Enumerable.Range(-5, 6))
        {
            map.MoveTo(LevelView.Top, new Vector3(0, 0, z / 2f));
        }

        map.Input.Release(MouseButton.Left);
        map.Frame();
        Assert.Equal(7, Painted(map).Count);
        Assert.Contains(Painted(map), pose => Vector3.Distance(pose.Position, new Vector3(0, 0, -3)) < 0.05f);
    }

    [Fact]
    public void In3DItPaintsOnTheWallThatIsSeenAndLooksThroughItsOwnThings()
    {
        using var map = Painting();
        map.Box("wall", new Vector3(-3, 0, -1), new Vector3(3, 3, 0));
        map.Click(LevelView.Perspective, new Vector3(1, 1.5f, 0));
        var one = Assert.Single(Painted(map));
        Assert.Equal(0, one.Position.Z, 4);
        Assert.Equal(1, one.DirectionToWorld(new Layer.Levels.Geometry.Double3(0, 1, 0)).Z, 5);
        map.Click(LevelView.Perspective, new Vector3(1, 1.5f, 0));
        Assert.Equal(0, Painted(map)[1].Position.Z, 4);
    }

    [Fact]
    public void SomebodyElseCanWorkWhileAStrokeIsDrawn()
    {
        using var map = Painting();
        var agent = map.Document.OpenSession("claude", LevelUserKind.Agent);
        map.Hold(map.On(LevelView.Top, new Vector3(-3, 0, 0)), map.On(LevelView.Top, new Vector3(3, 0, 0)));
        Assert.True(map.Host.Editor.ExecuteJson(agent, """{"op":"paint","prefab":"post","points":[[-3,0,2],[3,0,2]],"spacing":1}""").Ok);
        map.Input.Release(MouseButton.Left);
        map.Frame();
        Assert.Equal(14, Painted(map).Count);
        map.Host.Editor.Undo(map.Session); // Only what the person did.
        Assert.Equal(7, Painted(map).Count);
        Assert.All(Painted(map), pose => Assert.Equal(2, pose.Position.Z));
    }

    [Fact]
    public void DetailsOffersThePrefabsOfTheProject_AndHowTheyAreSpread()
    {
        using var lab = new WindowLab();
        MakePost(lab.Map.Editor, lab.Map.Session);
        lab.Map.State.Tool = BrushTool.ToolId;
        lab.Frame(4);
        Assert.Contains("\"post\"", Read().Replace("\\u0022", "\""));
        Set("tool.brush.prefab", "post");
        Set("tool.brush.spacing", "0.5");
        Set("tool.brush.upright", "true");
        Assert.Equal(new Brush(Post, 0.5f, Upright: true), lab.Map.State.Brush);

        string Read()
        {
            return JsonSerializer.Serialize(lab.Ask("panel-read", new { panel = "map.details" }).Data);
        }

        void Set(string control, string value)
        {
            var answer = lab.Ask("panel-set", new { panel = "map.details", control, value });
            Assert.True(answer.Status == CommandStatus.Success, answer.Message + Read());
            lab.Frame(2);
        }
    }
}
