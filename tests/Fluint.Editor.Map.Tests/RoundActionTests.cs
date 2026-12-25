//
// RoundActionTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Reflection;
using Fluint.Editor.Map;
using Fluint.Editor.Map.Others;
using Fluint.Editor.Map.Scene;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Levels.Tests;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>Round edges with a key, the mouse, scrolling and digits, and how something round is shown.</summary>
public class RoundActionTests
{
    private static MapDriver Editing(ElementKind kind)
    {
        var map = new MapDriver();
        map.Box("a", Vector3.Zero, new Vector3(2, 2, 2));
        map.Press(Key.LeftSuper, Key.A);
        map.Press(Key.Tab);
        map.Press(Key.D1 + (int)kind);
        return map;
    }

    private static Solid Block(MapDriver map)
    {
        Assert.True(map.Document.TryGetSolid(Assert.Single(map.Document.FindByName("a")), out var solid));
        return solid;
    }

    private static void PickEdge(MapDriver map)
    {
        var solid = Block(map);
        var edge = solid.Topology.Edges.First(edge => solid.Position(edge.A).Y > 0 && solid.Position(edge.B).Y > 0);
        map.Session.Selection = map.Session.Selection.Picking([SolidElement.Of(edge)]);
        map.Frame();
    }

    private static void Type(MapDriver map, params Key[] keys)
    {
        foreach (var key in keys)
        {
            map.Press(key);
        }
    }

    [Fact]
    public void AnEdgeFollowsTheMouse_AndDigitsSayItExactly_InOneStep()
    {
        using var map = Editing(ElementKind.Edges);
        PickEdge(map);
        map.MoveTo(LevelView.Front, new Vector3(1, 1, 0));
        map.Press(Key.O);
        Assert.True(map.Map.Transform.IsRunning);
        Assert.Contains("how round it is", map.Map.Hint);
        map.MoveTo(LevelView.Front, new Vector3(1.5f, 1, 0));
        Assert.Equal(10, Block(map).Faces.Length);
        Type(map, Key.Period, Key.D2, Key.Enter);
        Assert.False(map.Map.Transform.IsRunning);
        var volume = 8 - 2 * 0.2 * 0.2 * (1 - 2 * Math.Sin(Math.PI / 8));
        Assert.Equal(volume, Block(map).SignedVolume(), 4);
        Assert.Equal(["create_box", "round edges"], map.Session.History.Undo.Select(step => step.Label));
    }

    [Fact]
    public void EscLeavesNothing_AndTheEdgeIsStillPicked()
    {
        using var map = Editing(ElementKind.Edges);
        PickEdge(map);
        var (before, picked) = (Level.State(map.Document), map.Session.Selection.Edges);
        map.MoveTo(LevelView.Front, new Vector3(1, 1, 0));
        map.Press(Key.O);
        map.Wheel(2);
        map.Frame();
        Assert.NotEqual(before, Level.State(map.Document));
        map.Press(Key.Escape);
        map.Frame();
        Assert.Equal(before, Level.State(map.Document));
        Assert.Equal(picked, map.Session.Selection.Edges);
        Assert.Single(map.Session.History.Undo);
    }

    [Fact]
    public void AWholeBlockStopsWhereItIsABall()
    {
        using var map = new MapDriver();
        map.Box("a", Vector3.Zero, new Vector3(2, 2, 2));
        map.Press(Key.LeftSuper, Key.A);
        map.Map.Follows.Round.Steps = 6;
        map.MoveTo(LevelView.Front, new Vector3(1, 1, 0));
        map.Press(Key.O);
        Type(map, Key.D9, Key.Enter);
        Assert.False(map.Map.Message.IsProblem);
        Assert.All(Block(map).Vertices, vertex => Assert.Equal(1, vertex.Position.Length(), 3));
    }

    [Fact]
    public void NMakesScrollingAndDigitsSetTheSteps_AndTheSizeStays()
    {
        using var map = Editing(ElementKind.Edges);
        PickEdge(map);
        map.MoveTo(LevelView.Front, new Vector3(1, 1, 0));
        map.Press(Key.O);
        Assert.Contains("N: how many steps", map.Map.Hint);
        Type(map, Key.Period, Key.D2);
        Assert.Equal(6 + 4, Block(map).Faces.Length);
        map.Press(Key.N);
        Assert.Contains("1 is a bevel", map.Map.Hint);
        map.Wheel(2);
        Assert.Equal(6 + 6, Block(map).Faces.Length);
        Type(map, Key.D1);
        Assert.Equal(6 + 1, Block(map).Faces.Length);
        Type(map, Key.D2);
        Assert.Equal(6 + 12, Block(map).Faces.Length);
        map.Wheel(-20);
        Assert.Equal(6 + 1, Block(map).Faces.Length);
        Assert.Equal(8 - 2 * 0.2 * 0.2 / 2, Block(map).SignedVolume(), 4); // Still 0.2 m.
        map.Press(Key.N);
        Type(map, Key.Backspace, Key.D4, Key.Enter);
        Assert.False(map.Map.Transform.IsRunning);
        Assert.Equal(8 - 2 * 0.4 * 0.4 / 2, Block(map).SignedVolume(), 4);
        Assert.Equal(["create_box", "round edges"], map.Session.History.Undo.Select(step => step.Label));
        Assert.Equal(1, map.Map.Follows.Round.Steps); // The next ones begin with it.
    }

    [Fact]
    public void EscWhileCountingLeavesNothing()
    {
        using var map = Editing(ElementKind.Edges);
        PickEdge(map);
        var before = Level.State(map.Document);
        map.Press(Key.O);
        Type(map, Key.Period, Key.D2, Key.N, Key.D8, Key.Escape);
        Assert.False(map.Map.Transform.IsRunning);
        Assert.Equal(before, Level.State(map.Document));
    }

    [Fact]
    public void ItSaysWhyNot()
    {
        using var map = Editing(ElementKind.Corners);
        map.Press(Key.O);
        Assert.Contains("Nothing is picked", map.Map.Message.Text);
        map.Map.Edit.PickAll();
        map.Frame();
        map.Press(Key.O);
        Assert.Contains("Edges can be rounded", map.Map.Message.Text);
        Assert.False(map.Map.Transform.IsRunning);
        map.Press(Key.Tab);
        map.Box("b", new Vector3(4, 0, 0), new Vector3(5, 1, 1));
        map.Press(Key.LeftSuper, Key.A);
        map.Press(Key.O);
        Assert.Contains("Select one block", map.Map.Message.Text);
    }

    [Fact]
    public void TheWheelHasItForEdges()
    {
        using var map = Editing(ElementKind.Edges);
        PickEdge(map);
        map.Map.Slices = () => [new EditSlices()];
        var slice = map.Map.WheelOf(map.Map.State.ActiveView).Single(slice => slice.Title == "Round");
        Assert.Null(slice.Problem);
        slice.Run();
        Assert.True(map.Map.Transform.IsRunning);
    }

    [Fact]
    public void WhatIsRoundHasANormalForEachCorner_AndSoftLines()
    {
        using var map = Editing(ElementKind.Faces);
        var item = map.Map.Scene.Objects.Single(item => item.Name == "a");
        Assert.Null(item.SoftEdges);
        Assert.All(item.Faces, face => Assert.Null(face.Normals));
        map.Map.ExecuteJson($$"""{"op": "round_edges", "object": "a", "size": 0.5}""");
        map.Frame();
        item = map.Map.Scene.Objects.Single(item => item.Name == "a");
        Assert.All(item.SoftEdges!, sides => Assert.NotNull(sides));
        Assert.Contains(item.SoftEdges!, sides => sides!.Value.Room > 0);
        Assert.Equal(6, item.Faces.Count(face => face.Normals == null));

        // Turned, everything turns with it.
        map.Map.ExecuteJson("""{"op": "rotate", "objects": ["a"], "axis": "y", "degrees": 90, "pivot": [1, 1, 1]}""");
        map.Frame();
        foreach (var face in item.Faces.Where(face => face.Normals != null))
        {
            Assert.All(face.Normals!, normal => Assert.True(Vector3.Dot(normal, face.Normal) > 0.8f));
        }
    }

    [Theory]
    [InlineData(LevelView.Front)]
    [InlineData(LevelView.Perspective)]
    public void MarksOfOthersGoAroundWhatIsRound_AndNotAlongEveryPartOfIt(LevelView view)
    {
        using var map = new MapDriver();
        map.Box("a", Vector3.Zero, new Vector3(2, 2, 2));
        map.Map.ExecuteJson("""{"op": "round_edges", "object": "a", "size": 1, "steps": 8}""");
        map.Frame();
        var item = map.Map.Scene.Objects.Single(item => item.Name == "a");
        var painter = DispatchProxy.Create<IMapPainter, LineCounter>();
        ((LineCounter)(object)painter).Shown = map.Map.ViewOf(map.Of(view))!;
        Assert.Single(Outline.Of(map.Map.Scene, [item.Id])).Draw(painter, default, 1);
        Assert.InRange(((LineCounter)(object)painter).Lines, 24, item.Edges.Length / 8);
    }

    [Fact]
    public void APackedNormalComesBack()
    {
        var random = new Random(1);
        for (var i = 0; i < 1000; i++)
        {
            var normal = Vector3.Normalize(new Vector3(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f, random.NextSingle() - 0.5f));
            Assert.True(Vector3.Distance(normal, PackedNormal.Read(PackedNormal.Of(normal))) < 1e-3f);
        }

        foreach (var axis in (Vector3[])[Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitX, -Vector3.UnitY, -Vector3.UnitZ])
        {
            Assert.Equal(axis, PackedNormal.Read(PackedNormal.Of(axis)));
            Assert.True(PackedNormal.Of(axis) + SceneEdge.Soft < 1 << 24); // So that a float has it exactly.
        }
    }

    public class LineCounter : DispatchProxy
    {
        public MapView? Shown;

        public int Lines { get; private set; }

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            Lines += method!.Name == nameof(IMapPainter.Line) ? 1 : 0;
            return method.Name == "get_View" ? Shown : null;
        }
    }
}
