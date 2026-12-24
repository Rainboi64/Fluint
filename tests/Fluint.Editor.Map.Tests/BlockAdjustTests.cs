//
// BlockAdjustTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Editor.Map.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Levels.Tests;
using Xunit;
using static Fluint.Editor.Map.Tests.MapDriver;

namespace Fluint.Editor.Map.Tests;

/// <summary>A block that was just built can still be adjusted, while others work in the same level.</summary>
public class BlockAdjustTests
{
    private static Vector3 V(float x, float y, float z)
    {
        return new Vector3(x, y, z);
    }

    /// <summary>An editor in which a box from (0, 0, 0) to (2, 1, 2) was just drawn.</summary>
    private static MapDriver Drawn(out BlockTool tool)
    {
        tool = new BlockTool();
        var map = new MapDriver(tools: [new SelectTool(), tool]);
        map.Press(Key.B);
        map.Drag(LevelView.Top, V(0, 0, 0), V(2, 0, 2));
        Assert.Equal("box-1", tool.Adjusted(map.Map));
        return map;
    }

    private static LevelSession Agent(MapDriver map)
    {
        return map.Document.OpenSession("my-agent", LevelUserKind.Agent);
    }

    private static void By(MapDriver map, LevelSession session, string request)
    {
        var result = map.Host.Editor.ExecuteJson(session, request);
        Assert.True(result.Ok, result.Error?.Message);
    }

    [Fact]
    public void HandlesInEveryViewAreOneUndoStepWithNothingOpenInBetween()
    {
        using var map = Drawn(out _);
        var id = map.Document.IdOf(Assert.Single(map.Document.Objects()));
        Assert.Null(map.Session.History.Transaction);
        map.Drag(LevelView.Front, V(1, 1, 0), V(1, 2, 0));
        Assert.Null(map.Session.History.Transaction);
        map.Drag(LevelView.Left, V(0, 1, 2), V(0, 1, 3));
        Assert.Null(map.Session.History.Transaction);
        map.Hold(map.On(LevelView.Top, V(2, 0, 1.5f)), map.On(LevelView.Top, V(3, 0, 1.5f)));
        Assert.Null(map.Session.History.Transaction); // Not even while the button is down.
        map.Input.Release(MouseButton.Left);
        map.Frame();

        Near(new LevelBounds(V(0, 0, 0), V(3, 2, 3)), map.Bounds("box-1"));
        Assert.Equal(id, map.Document.IdOf(Assert.Single(map.Document.Objects())));
        Assert.Single(map.Session.History.Undo);
        map.Press(Key.LeftSuper, Key.Z);
        Assert.Empty(map.Document.Objects());
        map.Press(Key.LeftSuper, Key.LeftShift, Key.Z);
        Near(new LevelBounds(V(0, 0, 0), V(3, 2, 3)), map.Bounds("box-1"));
    }

    [Fact]
    public void TheGizmoIn3DAdjustsItToo()
    {
        using var map = Drawn(out _);
        var outside = map.Map.ViewOf(LevelView.Perspective.Id())!.MetresPerPoint(V(1, 1, 1)) * 14;
        map.Drag(LevelView.Perspective, V(1, 1 + outside, 1), V(1, 2 + outside, 1));
        Near(new LevelBounds(V(0, 0, 0), V(2, 2, 2)), map.Bounds("box-1"));
        Assert.Single(map.Session.History.Undo);
    }

    [Fact]
    public void ThePanelChangesOptionsAndShape()
    {
        using var map = Drawn(out var tool);
        var state = map.Map.State;
        var id = map.Document.IdOf(Assert.Single(map.Document.Objects()));

        state.Shape = "create_stairs";
        state.ShapeOptions["create_stairs"] = PropertyMap.Empty.WithNumber("steps", 4);
        tool.Change(map.Map, tool.BoxOf(map.Map)!.Value);
        map.Frame();
        var four = Level.State(map.Document);
        state.ShapeOptions["create_stairs"] = PropertyMap.Empty.WithNumber("steps", 8);
        tool.Change(map.Map, tool.BoxOf(map.Map)!.Value);
        map.Frame();

        Assert.False(map.Map.Message.IsProblem, map.Map.Message.Text);
        Assert.NotEqual(four, Level.State(map.Document));
        Assert.NotNull(tool.Adjusted(map.Map));
        var stairs = Assert.Single(map.Session.SelectedObjects());
        Assert.Equal(id, map.Document.IdOf(stairs));
        Near(new LevelBounds(V(0, 0, 0), V(2, 1, 2)), map.Document.BoundsOf(stairs)!.Value);
        Assert.Single(map.Session.History.Undo);
        map.Press(Key.LeftSuper, Key.Z);
        Assert.Empty(map.Document.Objects());
    }

    [Theory]
    [InlineData("next block")]
    [InlineData("tool")]
    [InlineData("enter")]
    [InlineData("escape")]
    [InlineData("undo")]
    [InlineData("agent changes")]
    [InlineData("agent deletes")]
    public void AdjustingEnds(string how)
    {
        using var map = Drawn(out var tool);
        switch (how)
        {
            case "next block":
                map.Drag(LevelView.Top, V(-3, 0, -3), V(-2, 0, -2));
                break;
            case "tool":
                map.Press(Key.V);
                break;
            case "enter":
                map.Press(Key.Enter);
                break;
            case "escape":
                map.Press(Key.Escape);
                break;
            case "undo":
                map.Press(Key.LeftSuper, Key.Z);
                break;
            case "agent changes":
                By(map, Agent(map), """{"op": "translate", "objects": ["box-1"], "by": [0, 3, 0]}""");
                map.Frame();
                Assert.Contains("Somebody else changed box-1", map.Map.Message.Text);
                break;
            default:
                By(map, Agent(map), """{"op": "delete", "objects": ["box-1"]}""");
                map.Frame();
                Assert.Contains("Somebody else deleted box-1", map.Map.Message.Text);
                break;
        }

        Assert.NotEqual("box-1", tool.Adjusted(map.Map));
        Assert.Equal(how == "next block" ? 2 : how == "undo" ? 0 : 1, map.Session.History.Undo.Count);
        Assert.Equal(how == "next block" ? 2 : how is "undo" or "agent deletes" ? 0 : 1, map.Document.Objects().Count);
        Assert.Equal(how == "tool" ? "select" : "block", map.Map.State.Tool);
        Assert.Null(map.Session.History.Transaction);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnAgentInterferesInTheMiddleOfAStretch(bool deletes)
    {
        using var map = Drawn(out var tool);
        map.Hold(map.On(LevelView.Top, V(2, 0, 1)), map.On(LevelView.Top, V(3, 0, 1)));
        By(map, Agent(map), deletes ? """{"op": "delete", "objects": ["box-1"]}""" : """{"op": "translate", "objects": ["box-1"], "by": [0, 3, 0]}""");
        for (var i = 0; i < 3; i++)
        {
            map.Input.MouseLocation += new Vector2(20, 0);
            map.Frame();
        }

        map.Input.Release(MouseButton.Left);
        map.Frame();
        Assert.Null(tool.Adjusted(map.Map));
        Assert.True(map.Map.Message.IsProblem || map.Map.Message.Text.StartsWith("Somebody else"), map.Map.Message.Text);
        if (deletes)
        {
            Assert.Empty(map.Document.Objects());
        }
        else
        {
            Near(new LevelBounds(V(0, 3, 0), V(3, 4, 2)), map.Bounds("box-1")); // Their version.

            // And undo says why it stays.
            map.Press(Key.LeftSuper, Key.Z);
            Assert.Single(map.Document.Objects());
            Assert.Contains("my-agent changed it after you", map.Map.Message.Text);
            Assert.True(map.Map.Message.IsProblem);
        }
    }

    [Fact]
    public void AnAgentWorkingOnSomethingElseDoesNotEndIt()
    {
        using var map = Drawn(out var tool);
        map.Box("theirs", V(-3, 0, -3), V(-2, 1, -2), Agent(map));
        map.Drag(LevelView.Front, V(1, 1, 0), V(1, 2, 0));
        Assert.Equal("box-1", tool.Adjusted(map.Map));
        Near(new LevelBounds(V(0, 0, 0), V(2, 2, 2)), map.Bounds("box-1"));
        map.Press(Key.LeftSuper, Key.Z);
        Assert.Equal(["theirs"], map.Document.Objects().Select(map.Document.NameOf));
    }

    [Fact]
    public void AdjustedUntilItIsTooSmall_TheBlockStaysAndTheReasonIsShown()
    {
        using var map = Drawn(out var tool);
        map.Map.State.Shape = "create_room";
        map.Map.State.ShapeOptions["create_room"] = PropertyMap.Empty.WithNumber("wall_thickness", 3);
        tool.Change(map.Map, tool.BoxOf(map.Map)!.Value);
        map.Frame();
        Assert.NotNull(map.Map.State.PendingBlock);
        Assert.NotNull(tool.Preview(map.Map, map.Map.State.PendingBlock!.Value).Problem);
        Near(new LevelBounds(V(0, 0, 0), V(2, 1, 2)), map.Bounds("box-1"));

        map.Map.State.ShapeOptions["create_room"] = PropertyMap.Empty.WithNumber("wall_thickness", 0.25);
        tool.Change(map.Map, tool.BoxOf(map.Map)!.Value);
        map.Frame();
        Assert.Null(map.Map.State.PendingBlock);
        Assert.Single(map.Selected());
        Assert.Single(map.Session.History.Undo);
    }

    [Fact]
    public void UndoOfAMoveThatAnAgentChangedSaysSoInTheStatusBar()
    {
        using var map = new MapDriver();
        map.Box("wall", V(0, 0, 0), V(1, 1, 1));
        map.Press(Key.LeftSuper, Key.A);
        map.Press(Key.Right);
        By(map, Agent(map), """{"op": "translate", "objects": ["wall"], "by": [0, 1, 0]}""");
        map.Press(Key.LeftSuper, Key.Z);
        Assert.Equal("Did not undo the move of wall: my-agent changed it after you.", map.Map.Message.Text);
        Assert.True(map.Map.Message.IsProblem);
    }
}
