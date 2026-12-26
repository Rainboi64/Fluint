//
// ToolWheelTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Editor.Map.Tools;
using Fluint.Implementation.Geometry.Tests.Support;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI.Panels;
using Fluint.Measuring.Editor;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>What the tools have on the wheel while they are in the hand, and that no letter means two things.</summary>
public class ToolWheelTests
{
    private static MapDriver Open()
    {
        var map = new MapDriver(tools:
        [
            new SelectTool(), new ElementTool(), new BlockTool(), new BrushTool(), new CombineTool(), new RepeatTool(), new RepeatHolesTool(), new SpinTool(), new FollowTool(),
            new MeasureTool(), new GuideTool()
        ]);
        map.Map.Slices = () => [new EditSlices(), new MeasuringSlices()];
        return map;
    }

    private static MapDriver Two()
    {
        var map = Open();
        map.Box("a", new Vector3(0, 0, 0), new Vector3(2, 2, 2));
        map.Box("b", new Vector3(1, 0, 0), new Vector3(3, 2, 2));
        map.Session.Selection = LevelSelection.Of(map.Document.Objects().Select(map.Document.IdOf));
        map.Frame();
        return map;
    }

    private static void Type(MapDriver map, params Key[] letters)
    {
        var slice = map.Map.Typed(letters);
        Assert.Null(slice.Problem);
        slice.Run!();
        map.Frame();
    }

    private static void Take(MapDriver map, string tool)
    {
        map.Map.State.Tool = tool;
        map.Frame();
    }

    [Fact]
    public void TheBlockToolHasItsShapes_ItsCorners_TheGridAndTheMaterial()
    {
        using var map = Open();
        Take(map, BlockTool.ToolId);
        Assert.Equal("Block tool", map.Map.Wheel().Title);
        Assert.Equal(["Box", "Room", "Cylinder", "Stairs", "Material", "Corners", "Grid", "Put away"], map.Map.Wheel().Ring.Select(slice => slice.Title));
        Assert.Contains("Draw a block first", map.Map.Wheel().Ring.Single(slice => slice.Title == "Corners").Problem);

        Type(map, Key.G, Key.D3);
        Assert.Equal(0.5f, map.Session.Grid.Size);
        Assert.True(map.Map.Typed(Key.G, Key.D3).IsSet);

        map.Drag(LevelView.Top, new Vector3(0, 0, 0), new Vector3(2, 0, 2));
        map.Frame();
        Assert.Single(map.Document.Objects());
        Type(map, Key.N, Key.D6);
        Assert.True(map.Document.TryGetSolid(map.Document.Objects().Single(), out var solid));
        Assert.Equal(8, solid.Faces.Count());
        Type(map, Key.C);
        Assert.Single(map.Document.Objects()); // The same block, only round.
        Assert.Equal("Sides", map.Map.Wheel().Ring.Single(slice => slice.Letter == Key.N).Title);
        Type(map, Key.Z);
        Assert.Equal(SelectTool.ToolId, map.Map.State.Tool);
        Assert.Single(map.Document.Objects());
    }

    [Fact]
    public void CombineHasTheThreeWays_AndDone()
    {
        using var map = Two();
        Type(map, Key.C, Key.J);
        Assert.Equal(CombineTool.ToolId, map.Map.State.Tool);
        Type(map, Key.O);
        Assert.True(map.Map.Typed(Key.O).IsSet);
        Type(map, Key.S, Key.B);
        Assert.Equal(["b"], map.Selected());
        Type(map, Key.E);
        Assert.Equal((SelectTool.ToolId, "subtract"), (map.Map.State.Tool, map.Session.History.Undo[^1].Label));
        MapDriver.Near(new Vector3(2, 0, 0), map.Bounds("b").Min);
    }

    [Fact]
    public void RepeatHasItsArrangements_TheNumberAndTheDirection()
    {
        using var map = Two();
        Type(map, Key.D, Key.R);
        map.MoveTo(LevelView.Top, new Vector3(8, 0, 1));
        Assert.Equal(RepeatTool.ToolId, map.Map.State.Tool);
        Type(map, Key.N, Key.D5);
        Assert.True(map.Map.Typed(Key.N, Key.D5).IsSet);
        Type(map, Key.D, Key.Z);
        Type(map, Key.E);
        Assert.Equal(SelectTool.ToolId, map.Map.State.Tool);
        var repeat = map.Document.Objects().Single(map.Document.Registry.Has<Repeat>);
        Assert.Equal((5, RepeatKind.Row), (map.Document.Registry.Get<Repeat>(repeat).Count, map.Document.Registry.Get<Repeat>(repeat).Kind));
    }

    [Fact]
    public void MirrorBeginsWithIt()
    {
        using var map = Two();
        Type(map, Key.D, Key.M);
        map.MoveTo(LevelView.Top, new Vector3(6, 0, 1));
        Assert.True(map.Map.Typed(Key.M).IsSet);
        Assert.DoesNotContain(map.Map.Wheel().Ring, slice => slice.Letter == Key.N); // A mirror has no number.
    }

    [Fact]
    public void WhatFollowsTheMouseStays_WhileTheHandIsOnTheWheel()
    {
        using var map = Open();
        map.Box("a", new Vector3(0, 0, 0), new Vector3(2, 2, 2));
        map.Click(LevelView.Top, new Vector3(1, 2, 1));
        Type(map, Key.G);
        map.MoveTo(LevelView.Top, new Vector3(4, 2, 1));
        map.Frame();
        MapDriver.Near(new Vector3(3, 0, 0), map.Bounds("a").Min);
        map.Map.IsWaiting = true;
        map.MoveTo(LevelView.Top, new Vector3(4, 2, 6));
        map.Map.Typed(Key.D, Key.X).Run!();
        map.Map.IsWaiting = false;
        map.Frame();
        MapDriver.Near(new Vector3(3, 0, 0), map.Bounds("a").Min);
        map.Map.Typed(Key.E).Run!();
        Assert.False(map.Map.Transform.IsRunning);
        MapDriver.Near(new Vector3(3, 0, 0), map.Bounds("a").Min);
    }

    [Fact]
    public void RoundHasItsSteps()
    {
        using var map = Open();
        map.Box("a", new Vector3(0, 0, 0), new Vector3(2, 2, 2));
        map.Click(LevelView.Top, new Vector3(1, 2, 1));
        Type(map, Key.C, Key.O);
        Assert.True(map.Map.Transform.IsRunning);
        Type(map, Key.N, Key.D1);
        Assert.Equal(1, map.Map.Follows.Round.Steps);
        Type(map, Key.Z);
        Assert.False(map.Map.Transform.IsRunning);
    }

    [Fact]
    public void APipeHasItsRadiusAndItsSides()
    {
        using var map = Open();
        Take(map, FollowTool.ToolId);
        Type(map, Key.S, Key.D3);
        Type(map, Key.N, Key.D4);
        Assert.True(map.Map.Typed(Key.S, Key.D3).IsSet);
        Assert.True(map.Map.Typed(Key.N, Key.D4).IsSet);
        Type(map, Key.O);
        Assert.DoesNotContain(map.Map.Wheel().Ring, slice => slice.Title == "Radius");
    }

    [Fact]
    public void AToolWithNothingToOfferLeavesTheWheelToTheSelection()
    {
        using var map = Two();
        Assert.Equal("2 selected", map.Map.Wheel().Title);
    }

    [Fact]
    public void NoLetterMeansTwoThings_AndNothingWantsTheSamePlace()
    {
        using var map = Two();
        Check(map, "objects");
        map.Session.Selection = LevelSelection.Empty;
        Check(map, "nothing");
        foreach (var tool in map.Map.Tools.Where(tool => !tool.IsForElements))
        {
            map.Session.Selection = LevelSelection.Of(map.Document.Objects().Select(map.Document.IdOf).Take(tool.Id == CombineTool.ToolId ? 2 : 1));
            Take(map, tool.Id);
            map.MoveTo(LevelView.Top, new Vector3(5, 0, 5));
            map.Frame();
            Check(map, tool.Id);
            map.Press(Key.Escape);
            map.Press(Key.Escape);
        }

        Take(map, "select");
        map.Click(LevelView.Top, new Vector3(0.5f, 2, 1));
        map.Press(Key.Tab);
        foreach (var kind in Enum.GetValues<ElementKind>())
        {
            map.Press(Key.D1 + (int)kind);
            Check(map, kind.ToString());
        }
    }

    internal static void Check(MapDriver map, string where)
    {
        var slices = map.Map.WheelOf(map.Map.State.ActiveView)!.Slices;
        var content = map.Map.Wheel();
        Assert.True(content.Ring.Count > 0, where);
        Assert.Equal(slices.Where(slice => slice is { Place: not null, IsAside: false }).Select(slice => slice.Id), slices.Where(slice => slice is { Place: not null, IsAside: false }).DistinctBy(slice => slice.Place).Select(slice => slice.Id));
        foreach (var ring in content.First.Select(slice => content.BehindOf(slice.Id)).Prepend(content.First))
        {
            // One that was taken away because another has it is Unknown here.
            Assert.All(ring, slice => Assert.True(slice.Letter != Key.Unknown, $"{where}: {slice.Id} has no letter of its own"));
        }

        Assert.All(slices.Where(slice => slice.Behind != null), slice => Assert.Contains(slices, other => other.Id == slice.Behind && other.Place != null));
        Assert.All(slices.Where(slice => slice.Letter == Key.Q), slice => Assert.Fail($"{where}: {slice.Id} has the key that closes the wheel"));
    }
}
