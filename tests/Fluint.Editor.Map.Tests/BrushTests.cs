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
using Fluint.Layer.Flows;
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
    private const string Post = """
        {"fluint_flow":1,"settings":{"height":1}}
        {"name":"seed","box":"grown-from","to":{"out":["size.in"]}}
        {"name":"size","box":"size","set":{"width":0.2,"height":"$height","depth":0.2},"to":{"out":["piece.in"]}}
        {"name":"piece","box":"piece"}
        """;

    private static byte[] Flow(string? takes = null)
    {
        return System.Text.Encoding.UTF8.GetBytes(takes == null ? Post : Post.Replace("\"settings\"", $"\"takes\":[{takes}],\"settings\""));
    }

    private static MapDriver Painting(StrokeKind kind = StrokeKind.Point, float spacing = 1)
    {
        var host = new TestHost(workspace: new LevelWorkspace(Directory.CreateTempSubdirectory("fluint-map-").FullName));
        host.Project.Write("flows/post.flow", Flow());
        host.Project.Write("flows/row.flow", Flow("\"line\""));
        host.Project.Write("flows/field.flow", Flow("\"area\",\"volume\""));
        var brush = new BrushTool(host.Packet.GetSingleton<IStrokes>(), host.Packet.GetSingleton<IFlowCalculator>(), host.Project);
        var map = new MapDriver(host, [new SelectTool(), new BlockTool(), brush, new ElementTool()]);
        map.Map.State.Brush = new Brush(kind switch { StrokeKind.Point => "flows/post.flow", StrokeKind.Line => "flows/row.flow", _ => "flows/field.flow" }, kind, spacing);
        map.Press(Key.P);
        Assert.Equal(BrushTool.ToolId, map.Map.State.Tool);
        return map;
    }

    private static List<(Pose Pose, GrownFrom From, string[] On)> Painted(MapDriver map)
    {
        return [.. map.Document.Objects().Where(map.Document.Registry.Has<Grown>).Select(entity =>
        {
            map.Document.Registry.TryGet<GrownFrom>(entity, out var from);
            map.Document.Registry.TryGet<GrownOn>(entity, out var on);
            return (map.Document.PoseOf(entity), from, on.Things.Select(id => map.Document.Registry.TryGetEntity(id, out var below) ? map.Document.NameOf(below) : "gone").ToArray());
        })];
    }

    [Fact]
    public void AClickPlantsOneThingOnWhatIsSeenAndItIsSelected()
    {
        using var map = Painting();
        map.Box("table", new Vector3(-2, 0, -2), new Vector3(2, 1, 2));
        map.Click(LevelView.Top, new Vector3(1.1f, 0, 0.4f));
        var (pose, _, on) = Assert.Single(Painted(map));
        MapDriver.Near(new Vector3(1, 1, 0.5f), pose.Position); // On the grid, and as high as the table.
        Assert.Equal(["table"], on);
        Assert.Equal(["post-1"], map.Selected());

        // The wall that the front view looks at, and next to it nothing.
        map.Click(LevelView.Front, new Vector3(1, 0.5f, 0));
        Assert.Equal(["table"], Painted(map)[^1].On);
        MapDriver.Near(new Vector3(1, 0.5f, 2), Painted(map)[^1].Pose.Position);
        map.Click(LevelView.Top, new Vector3(4, 0, 0));
        Assert.Empty(Painted(map)[^1].On);
        MapDriver.Near(new Vector3(4, 0, 0), Painted(map)[^1].Pose.Position);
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
        var camera = map.Session.Cameras["top"];
        map.Hold(map.On(LevelView.Top, new Vector3(-3, 0, 0)), map.On(LevelView.Top, new Vector3(3, 0, 0)));
        map.Wheel(4);
        Assert.Equal(3, map.Map.State.Brush.Spacing);
        Assert.Contains("3 × post", map.Map.Hint);
        map.Wheel(-20);
        Assert.Equal(0.5f, map.Map.State.Brush.Spacing);
        map.Map.State.Brush = map.Map.State.Brush with { Width = 1, Spacing = 1 };
        map.Wheel(1);
        Assert.Equal((1.5f, 1f), (map.Map.State.Brush.Width, map.Map.State.Brush.Spacing));
        Assert.Equal(camera, map.Session.Cameras["top"]);
        map.Input.Release(MouseButton.Left);
        map.Frame();
        map.Wheel(1);
        Assert.NotEqual(camera, map.Session.Cameras["top"]);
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
    public void ALineBecomesOneThingAndACurveKeepsItsForm()
    {
        using var map = Painting(StrokeKind.Line);
        map.Click(LevelView.Top, Vector3.Zero);
        Assert.Empty(Painted(map));
        Assert.Contains("drag", map.Map.Message.Text);

        map.Drag(LevelView.Top, new Vector3(-3, 0, 1), new Vector3(3, 0, 2.1f), Key.LeftShift);
        var line = Assert.Single(Painted(map));
        Assert.Equal(StrokeKind.Line, line.From.Kind);
        MapDriver.Near(new Vector3(-3, 0, 1), line.Pose.Position);
        MapDriver.Near(new Vector3(6, 0, 1), line.From.Points[^1]);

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
        var corner = Painted(map)[^1];
        Assert.Equal(3, corner.From.Points.Length);
        MapDriver.Near(new Vector3(3, 0, 0), corner.From.Points[1]);
    }

    [Fact]
    public void AnAreaIsPulledUpInTheSameStep()
    {
        using var map = Painting(StrokeKind.Volume);
        map.Box("floor", new Vector3(-4, -1, -3), new Vector3(4, 0, 3));
        var steps = map.Session.History.Undo.Count;
        map.Drag(LevelView.Top, new Vector3(-2, 0, -1), new Vector3(1, 0, 2), Key.LeftShift);
        Assert.True(map.Map.Transform.IsRunning);
        map.Press(Key.D3);
        var pulled = Assert.Single(Painted(map));
        Assert.Equal((StrokeKind.Volume, 3f), (pulled.From.Kind, pulled.From.Height));
        Assert.Equal(["floor"], pulled.On);
        map.Press(Key.Enter);
        map.Frame();
        Assert.Equal(steps + 1, map.Session.History.Undo.Count);
        Assert.Single(map.Selected());
        MapDriver.Near(new Vector3(-2, 0, -1), pulled.Pose.ToWorld(pulled.From.Points[0]).ToVector3());

        // Escape while it is pulled takes all of it back.
        map.Drag(LevelView.Top, new Vector3(-2, 0, -1), new Vector3(1, 0, 2), Key.LeftShift);
        map.Press(Key.D2);
        Assert.Equal(2, Painted(map).Count);
        map.Press(Key.Escape);
        map.Frame();
        Assert.Single(Painted(map));
        Assert.Equal(steps + 1, map.Session.History.Undo.Count);
        Assert.Equal(BrushTool.ToolId, map.Map.State.Tool);
    }

    [Fact]
    public void In3DItPaintsOnTheWallThatIsSeenAndLooksThroughItsOwnThings()
    {
        using var map = Painting();
        map.Box("wall", new Vector3(-3, 0, -1), new Vector3(3, 3, 0));
        map.Click(LevelView.Perspective, new Vector3(1, 1.5f, 0));
        map.Host.Packet.GetSingleton<IPrefabs>().Update(map.Document, TimeSpan.MaxValue);
        var one = Assert.Single(Painted(map));
        Assert.Equal(["wall"], one.On);
        Assert.Equal(1, one.Pose.DirectionToWorld(new Layer.Levels.Geometry.Double3(0, 1, 0)).Z, 5);
        map.Click(LevelView.Perspective, new Vector3(1, 1.5f, 0));
        Assert.Equal(["wall"], Painted(map)[1].On);
    }

    [Fact]
    public void SomebodyElseCanWorkWhileAStrokeIsDrawnAndWhileAnAreaIsPulled()
    {
        using var map = Painting();
        var agent = map.Document.OpenSession("claude", LevelUserKind.Agent);
        map.Hold(map.On(LevelView.Top, new Vector3(-3, 0, 0)), map.On(LevelView.Top, new Vector3(3, 0, 0)));
        Paint("""{"op":"paint","flow":"post","points":[[-3,0,2],[3,0,2]],"spacing":1}""");
        map.Input.Release(MouseButton.Left);
        map.Frame();
        Assert.Equal(14, Painted(map).Count);
        Assert.Equal(14, map.Document.Objects().Select(entity => map.Document.Registry.TryGet<Grown>(entity, out var grown) ? grown.Seed : 0).Distinct().Count());
        map.Host.Editor.Undo(map.Session); // Only what the person did.
        Assert.All(Painted(map), one => Assert.Equal(2, one.Pose.Position.Z));

        map.Map.State.Brush = new Brush("flows/field.flow", StrokeKind.Volume);
        map.Drag(LevelView.Top, new Vector3(-2, 0, -2), new Vector3(1, 0, 1), Key.LeftShift);
        map.Press(Key.D2);
        Paint("""{"op":"paint","flow":"post","points":[[9,0,9]]}""");
        map.Frame();
        map.Press(Key.Enter);
        Assert.Equal(7 + 1 + 1, Painted(map).Count);

        void Paint(string json)
        {
            Assert.True(map.Host.Editor.ExecuteJson(agent, json).Ok);
        }
    }

    [Fact]
    public void DetailsOffersWhatFitsTheFlowAndSaysWhatAThingGrowsOn()
    {
        using var lab = new WindowLab();
        lab.Project.Write("flows/post.flow", Flow());
        lab.Project.Write("flows/more/field.flow", Flow("\"area\",\"volume\""));
        lab.Map.State.Tool = BrushTool.ToolId;
        lab.Frame(4);
        Assert.Contains("flows/more/field.flow", Read());
        Assert.DoesNotContain("tool.brush.spacing", Read());
        Set("tool.brush.flow", "post");
        Assert.Contains("tool.brush.spacing", Read());
        Assert.DoesNotContain("tool.brush.kind", Read()); // It takes only one.
        Set("tool.brush.spacing", "0.5");
        Set("tool.brush.flow", "flows/more/field.flow");
        Assert.Equal(new Brush("flows/more/field.flow", StrokeKind.Area, 0.5f), lab.Map.State.Brush);
        Assert.DoesNotContain("tool.brush.spacing", Read());
        Assert.DoesNotContain("point", Read());
        Set("tool.brush.kind", "volume");
        Assert.Equal(StrokeKind.Volume, lab.Map.State.Brush.Kind);

        lab.Map.State.Tool = SelectTool.ToolId;
        Do("""{"op":"create_box","name":"rock","min":[0,-1,0],"max":[5,0,5]}""");
        Do("""{"op":"paint","flow":"post","points":[[1,0,1]]}""");
        lab.Map.Session.Selection = LevelSelection.Of(lab.Map.Document.IdOf(lab.Map.Document.FindByName("post-1")[0]));
        lab.Frame(4);
        Assert.Contains("Grows on rock", Read());
        Do("""{"op":"delete","objects":["rock"]}""");
        lab.Frame(4);
        Assert.Contains("grew on rock, which was deleted", Read());
        Assert.Contains("grew on rock, which was deleted", lab.Map.Message.Text);

        void Do(string json)
        {
            Assert.True(lab.Map.Editor.ExecuteJson(lab.Map.Session, json).Ok);
        }

        string Read()
        {
            return JsonSerializer.Serialize(lab.Ask("panel-read", new { panel = "map.details" }).Data).Replace("\\u0022", "'");
        }

        void Set(string control, string value)
        {
            var answer = lab.Ask("panel-set", new { panel = "map.details", control, value });
            Assert.True(answer.Status == CommandStatus.Success, answer.Message + Read());
            lab.Frame(2);
        }
    }
}
