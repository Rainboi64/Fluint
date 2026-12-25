//
// CombineToolTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Editor.Map.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Levels.Tests;
using Fluint.Machines.Editor;
using Xunit;

namespace Fluint.Editor.Map.Tests;

/// <summary>Join, overlap and subtract by hand: the result is there before it is taken, and giving up leaves nothing.</summary>
public class CombineToolTests
{
    private const double Joined = 12, Shared = 4, Rest = 4;

    private static Vector3 V(float x, float y, float z)
    {
        return new Vector3(x, y, z);
    }

    /// <summary>Two boxes of 8 m³ that share 4 m³, and a third one far away. "a" and "b" are selected.</summary>
    private static MapDriver Two(bool isSelected = true)
    {
        var map = new MapDriver(tools: [new SelectTool(), new BlockTool(), new ElementTool(), new CombineTool()]);
        map.Box("a", V(0, 0, 0), V(2, 2, 2));
        map.Box("b", V(1, 0, 0), V(3, 2, 2));
        map.Box("far", V(-4, 0, -3), V(-3, 1, -2));
        if (isSelected)
        {
            Select(map, "a", "b");
        }

        return map;
    }

    private static void Select(MapDriver map, params string[] names)
    {
        map.Session.Selection = LevelSelection.Of(names.Select(name => map.Document.IdOf(Assert.Single(map.Document.FindByName(name)))));
        map.Frame();
    }

    private static double Volume(MapDriver map, string name)
    {
        var entity = Assert.Single(map.Document.FindByName(name));
        Assert.True(map.Document.TryGetSolid(entity, out var solid));
        Assert.True(solid.Topology.IsClosed);
        return solid.SignedVolume();
    }

    private static string[] Names(MapDriver map)
    {
        return [.. map.Document.Objects().Select(map.Document.NameOf).Order()];
    }

    private static void AsBefore(MapDriver map, int steps)
    {
        Assert.Null(map.Session.History.Transaction);
        Assert.Equal(steps, map.Session.History.Undo.Count);
        Assert.Equal(["a", "b", "far"], Names(map));
        Assert.Equal(["a", "b"], map.Selected());
        Assert.Equal(8, Volume(map, "a"), 1e-4);
        Assert.Equal("select", map.Map.State.Tool);
    }

    [Fact]
    public void TheResultIsThereBeforeItIsTaken()
    {
        using var map = Two();
        var steps = map.Session.History.Undo.Count;
        map.MoveTo(LevelView.Top, V(0, 0, 3));
        map.Press(Key.LeftSuper, Key.J);
        Assert.Equal(["a", "far"], Names(map));
        Assert.Equal(Joined, Volume(map, "a"), 1e-4);
        Assert.NotNull(map.Session.History.Transaction);

        map.Click(LevelView.Top, V(0, 0, 3));
        Assert.Null(map.Session.History.Transaction);
        Assert.Equal(steps + 1, map.Session.History.Undo.Count);
        Assert.Equal(Joined, Volume(map, "a"), 1e-4);
        Assert.Equal(["a"], map.Selected());
        Assert.Equal("select", map.Map.State.Tool);

        map.Press(Key.LeftSuper, Key.Z);
        Assert.Equal(["a", "b", "far"], Names(map));
    }

    /// <summary>J alone is the tool Joint.</summary>
    [Fact]
    public void CommandAndJIsNotTheKeyOfJoints()
    {
        using var map = new MapDriver(tools: [new SelectTool(), new JointTool(), new CombineTool()]);
        map.Press(Key.LeftSuper, Key.J);
        Assert.Equal("combine", map.Map.State.Tool);
        map.Press(Key.Escape);
        map.Press(Key.LeftControl, Key.J);
        Assert.Equal("combine", map.Map.State.Tool);
        map.Press(Key.Escape);
        map.Press(Key.U);
        Assert.Equal("select", map.Map.State.Tool);
        map.Press(Key.J);
        Assert.Equal("joint", map.Map.State.Tool);
        Assert.EndsWith("+J", map.Map.Keys.NameOf(MapKeys.Combine));
    }

    [Fact]
    public void ScrollingGoesThroughAllThatCanBeMade()
    {
        using var map = Two();
        map.MoveTo(LevelView.Top, V(0, 0, 3));
        map.Press(Key.LeftSuper, Key.J);
        map.Wheel(1);
        Assert.Equal(Shared, Volume(map, "a"), 1e-4);
        map.Wheel(1);
        Assert.Equal((Rest, 0f), (Math.Round(Volume(map, "a"), 4), map.Bounds("a").Min.X));
        map.Wheel(1);
        Assert.Equal((Rest, 3f), (Math.Round(Volume(map, "b"), 4), map.Bounds("b").Max.X));
        Assert.Equal(["b"], map.Selected());
        map.Wheel(1);
        Assert.Equal(Joined, Volume(map, "a"), 1e-4);
        map.Wheel(-1);
        map.Press(Key.Enter);
        Assert.Equal(["b", "far"], Names(map));
        Assert.Equal(Rest, Volume(map, "b"), 1e-4);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivingUpLeavesNothing(bool withMouse)
    {
        using var map = Two();
        var steps = map.Session.History.Undo.Count;
        map.MoveTo(LevelView.Top, V(0, 0, 3));
        map.Press(Key.LeftSuper, Key.J);
        map.Wheel(1);
        if (withMouse)
        {
            map.Input.Press(MouseButton.Right);
            map.Frame();
            map.Input.Release(MouseButton.Right);
            map.Frame(2);
        }
        else
        {
            map.Press(Key.Escape);
        }

        AsBefore(map, steps);
    }

    [Fact]
    public void AnotherToolTakesItBack()
    {
        using var map = Two();
        var steps = map.Session.History.Undo.Count;
        map.Press(Key.LeftSuper, Key.J);
        map.Map.State.Tool = "block";
        map.Frame();
        map.Map.State.Tool = "select";
        map.Frame();
        AsBefore(map, steps);
    }

    [Fact]
    public void ClicksChooseTheBlocks()
    {
        using var map = Two(false);
        map.Session.Selection = LevelSelection.Empty;
        map.Press(Key.LeftSuper, Key.J);
        map.Click(LevelView.Top, V(0.5f, 2, 1));
        Assert.Null(map.Session.History.Transaction);
        Assert.Equal(["a"], map.Selected());
        map.Click(LevelView.Top, V(2.5f, 2, 1));
        Assert.Equal(["a", "far"], Names(map));
        map.Press(Key.Enter);
        Assert.Equal(Joined, Volume(map, "a"), 1e-4);
    }

    [Fact]
    public void ShiftAndClickAddsOneAndTakesOneAway()
    {
        using var map = Two();
        map.Box("c", V(2, 0, 1), V(4, 2, 3));
        Select(map, "a", "b");
        map.Press(Key.LeftSuper, Key.J);
        map.Click(LevelView.Top, V(3.5f, 2, 2.5f), Key.LeftShift);
        Assert.Equal(["a", "far"], Names(map));
        Assert.Equal(18, Volume(map, "a"), 1e-4);

        // "b" is no longer there in what is shown, but it can still be meant.
        map.Click(LevelView.Top, V(3.5f, 2, 2.5f), Key.LeftShift);
        Assert.Equal(["a", "c", "far"], Names(map));
        Assert.Equal(Joined, Volume(map, "a"), 1e-4);
    }

    [Fact]
    public void WhatCannotBeJoinedStaysAndIsSaid()
    {
        using var map = Two();
        Select(map, "a", "far");
        var steps = map.Session.History.Undo.Count;
        map.MoveTo(LevelView.Top, V(0, 0, 3));
        map.Press(Key.LeftSuper, Key.J);
        Assert.Contains("far does not touch a", map.Map.Message.Text);
        map.Press(Key.Enter);
        map.Frame();
        Assert.Contains("far does not touch a", map.Map.Message.Text);
        Assert.Equal(steps, map.Session.History.Undo.Count);
        Assert.Equal(["a", "b", "far"], Names(map));
        map.Press(Key.Escape);
        Assert.Null(map.Session.History.Transaction);
        Assert.Equal(["a", "far"], map.Selected());
    }

    [Fact]
    public void TheViewCanBeMovedMeanwhile()
    {
        using var map = Two();
        map.MoveTo(LevelView.Perspective, V(0, 0, 3));
        map.Press(Key.LeftSuper, Key.J);
        var before = map.Session.Cameras["2"];
        map.Input.Press(MouseButton.Right);
        map.Frame();
        for (var i = 0; i < 4; i++)
        {
            map.Input.MouseLocation += new Vector2(20, 0);
            map.Frame();
        }

        map.Input.Release(MouseButton.Right);
        map.Frame();
        Assert.NotEqual(before, map.Session.Cameras["2"]);
        Assert.Equal(Joined, Volume(map, "a"), 1e-4);
        Assert.NotNull(map.Session.History.Transaction);
    }

    [Fact]
    public void AGroupIsCombinedToo()
    {
        using var map = Two();
        Assert.NotNull(map.Map.ExecuteJson("""{"op": "group", "objects": ["a", "b"], "name": "both"}"""));
        Select(map, "both");
        map.Map.Actions.Combine(SolidCombining.Subtract);
        map.Frame();
        map.Press(Key.Enter);
        Assert.Equal(Rest, Volume(map, "a"), 1e-4);
        Assert.Empty(map.Document.FindByName("b"));
    }

    [Fact]
    public void KeepLeavesTheOthers()
    {
        using var map = Two();
        map.Map.Actions.Combine(SolidCombining.Overlap);
        map.Frame();
        var tool = (IToolSettings)map.Map.ActiveTool!;
        Assert.Equal(["how", "keep"], tool.SettingsOf(map.Map).Select(setting => setting.Info.Name));
        Assert.Null(tool.Set(map.Map, "keep", "true"));
        map.Frame();
        map.Press(Key.Enter);
        Assert.Equal(["a", "a.overlap", "b", "far"], Names(map));
        Assert.Equal(["a.overlap"], map.Selected());
        Assert.Equal(Shared, Volume(map, "a.overlap"), 1e-4);
    }

    [Fact]
    public void SeveralBlocksHaveItOnTheWheel()
    {
        using var map = Two();
        map.Map.Slices = () => [new EditSlices()];
        Assert.Contains(map.Map.WheelOf(map.Map.State.ActiveView), slice => slice.Id == "combine");
        Select(map, "a");
        Assert.Contains(map.Map.WheelOf(map.Map.State.ActiveView), slice => slice.Id == "cut");
    }

    /// <summary>In a level that several people work on, an edit of somebody else is no reason to lose the preview.</summary>
    [Fact]
    public void SomebodyElseMayGoOnMeanwhile()
    {
        using var map = Two();
        map.Press(Key.LeftSuper, Key.J);
        var other = map.Document.OpenSession("somebody", LevelUserKind.Agent);
        map.Box("new", V(-4, 0, 2), V(-3, 1, 3), other);
        map.Frame(2);
        Assert.Equal(["a", "far", "new"], Names(map));
        map.Press(Key.Enter);
        Assert.Equal(["a", "far", "new"], Names(map));
        Assert.Equal(Joined, Volume(map, "a"), 1e-4);
    }
}
