//
// OutlineToolTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text.Json;
using Fluint.Editor.Map.Tools;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Xunit;
using static Fluint.Editor.Map.Tests.MapDriver;

namespace Fluint.Editor.Map.Tests;

/// <summary>The tools that move an outline: around an axis, and along a line.</summary>
public class OutlineToolTests
{
    private const LevelView Space = LevelView.Perspective, Top = LevelView.Top;

    // What a slice of a round thing with 24 steps has instead of π.
    private static readonly double Pi24 = 12 * Math.Sin(Math.PI / 12);

    private static Vector3 V(float x, float y, float z)
    {
        return new Vector3(x, y, z);
    }

    private static MapDriver With(Key tool)
    {
        var map = new MapDriver(tools: [new SelectTool(), new BlockTool(), new SpinTool(), new FollowTool(), new ElementTool(), new SpinFaceTool(), new FollowFaceTool()]);
        map.Session.Grid = new LevelGrid(0.5f, true);
        map.Press(tool);
        return map;
    }

    private static void Clicks(MapDriver map, LevelView view, params Vector3[] points)
    {
        foreach (var point in points)
        {
            map.Click(view, point);
            map.Frame(30); // So that two clicks near each other are no double click.
        }
    }

    private static void DoubleClick(MapDriver map, LevelView view, Vector3 at)
    {
        map.Click(view, at);
        map.Click(view, at);
    }

    private static double Volume(MapDriver map, string name)
    {
        Assert.True(map.Document.TryGetSolid(Assert.Single(map.Document.FindByName(name)), out var solid));
        Assert.True(solid.SignedVolume() > 0, "It is inside out.");
        return solid.SignedVolume();
    }

    private static void IsWell(MapDriver map)
    {
        // Where things stand is the choice of the test.
        Assert.DoesNotContain(map.Host.Packet.GetSingleton<ILevelChecker>().Check(map.Document).Findings, finding => finding.Rule is not ("floating" or "overlap"));
        Assert.Null(map.Session.History.Transaction);
    }

    /// <summary>A square of one metre, whose west side becomes the axis. It is there and can be adjusted.</summary>
    private static MapDriver Turned()
    {
        var map = With(Key.K);
        Clicks(map, Top, V(1, 0, 0), V(2, 0, 0), V(2, 0, 1), V(1, 0, 1), V(1, 0, 0));
        Assert.Empty(map.Document.Objects());
        Clicks(map, Top, V(1, 0, 0.5f));
        return map;
    }

    private static MapDriver Piped(params Vector3[] line)
    {
        var map = With(Key.U);
        Clicks(map, Top, line);
        map.Press(Key.Enter);
        return map;
    }

    [Fact]
    public void AnOutlineTurnsAroundOneOfItsLines_AllTheWayAtFirst()
    {
        using var map = Turned();
        Assert.Equal(Pi24, Volume(map, "spin-1"), 3);
        Assert.Equal(["spin-1"], map.Selected());
        Assert.Single(map.Session.History.Undo);
        IsWell(map);

        map.Wheel(-1);
        Assert.Equal(Pi24 * 345 / 360, Volume(map, "spin-1"), 3);
        map.Press(Key.D9);
        map.Press(Key.D0);
        Assert.Equal(Pi24 / 4, Volume(map, "spin-1"), 3);
        var isUp = map.Bounds("spin-1").Max.Y > 0.5f;
        map.Wheel(-7); // From 90 past nothing to the other side.
        Assert.Equal(Pi24 / 24, Volume(map, "spin-1"), 3);
        Assert.Equal(!isUp, map.Bounds("spin-1").Max.Y > 0.1f);

        map.Press(Key.Enter);
        Assert.Single(map.Session.History.Undo);
        map.Press(Key.LeftSuper, Key.Z);
        Assert.Empty(map.Document.Objects());
    }

    [Fact]
    public void N_SetsTheSteps_AndTheNextOneBeginsAnew()
    {
        using var map = Turned();
        map.Press(Key.N);
        Assert.Contains("steps", map.Map.Hint);
        map.Press(Key.D6);
        Assert.Equal(3 * Math.Sin(Math.PI / 3), Volume(map, "spin-1"), 3);
        map.Wheel(-5); // Three is the least for the whole way around.
        Assert.Equal(1.5 * Math.Sin(2 * Math.PI / 3), Volume(map, "spin-1"), 3);
        map.Press(Key.N);
        map.Wheel(-1);
        Assert.Equal(1.5 * Math.Sin(345 / 3.0 * Math.PI / 180), Volume(map, "spin-1"), 3);
        map.Click(Top, V(4, 0, 4));
        Assert.Single(map.Session.History.Undo);

        Clicks(map, Top, V(-1, 0, 0), V(-2, 0, 0), V(-2, 0, 1), V(-1, 0, 1), V(-1, 0, 0), V(-1, 0, 0.5f));
        Assert.Equal(Pi24, Volume(map, "spin-2"), 3);
        IsWell(map);
    }

    [Fact]
    public void TheAxisCanBeDrawnBesideTheOutline()
    {
        using var map = With(Key.K);
        Clicks(map, Top, V(1, 0, 0), V(2, 0, 0), V(2, 0, 1), V(1, 0, 1), V(1, 0, 0), V(0, 0, -1), V(0, 0, 2));
        Assert.Equal(Pi24 * 3, Volume(map, "spin-1"), 3); // A ring.
        map.Press(Key.Escape);
        Assert.Empty(map.Document.Objects());
        Assert.Empty(map.Session.History.Undo);
        Assert.Equal(SpinTool.ToolId, map.Map.State.Tool);
    }

    [Fact]
    public void AnAxisThroughTheOutlineIsRefused_AndAnotherOneCanBeChosen()
    {
        using var map = With(Key.K);
        Clicks(map, Top, V(1, 0, 0), V(2, 0, 0), V(2, 0, 1), V(1, 0, 1), V(1, 0, 0), V(1.5f, 0, -1), V(1.5f, 0, 2));
        Assert.Empty(map.Document.Objects());
        Assert.True(map.Map.Message.IsProblem);
        map.Press(Key.Escape);
        Assert.Empty(map.Session.History.Undo);
    }

    [Fact]
    public void ADoubleClickTurnsAFace_AndTheBlockStays()
    {
        using var map = With(Key.K);
        map.Box("a", V(-1, 0, -1), V(1, 1, 1));
        DoubleClick(map, Space, V(0.3f, 1, 0.3f));
        map.Click(Space, V(1, 1, 0.2f));
        Assert.Equal(2, map.Document.Objects().Count());
        Assert.Equal(Pi24 * 4 * 2, Volume(map, "spin-1"), 2);
        map.Press(Key.Enter);
        Assert.Equal(4, Volume(map, "a"), 3);
    }

    [Fact]
    public void APipeNeedsOnlyItsLine_AndScrollingChangesItsRadius()
    {
        using var map = Piped(V(0, 0, 0), V(3, 0, 0), V(3, 0, 3));
        double Area(double radius, int sides = 16) => sides / 2.0 * Math.Sin(2 * Math.PI / sides) * radius * radius;
        Assert.Equal(Area(0.1) * 6, Volume(map, "pipe-1"), 3);
        map.Wheel(2);
        Assert.Equal(Area(0.2) * 6, Volume(map, "pipe-1"), 3);
        map.Press(Key.Period);
        map.Press(Key.D5);
        Assert.Equal(Area(0.5) * 6, Volume(map, "pipe-1"), 3);
        map.Press(Key.N);
        map.Press(Key.D4);
        Assert.Equal(Area(0.5, 4) * 6, Volume(map, "pipe-1"), 3);
        map.Press(Key.Enter);
        Assert.Single(map.Session.History.Undo);
        IsWell(map);

        // The next one is like it.
        Clicks(map, Top, V(-1, 0, 0), V(-3, 0, 0));
        map.Press(Key.Enter);
        Assert.Equal(Area(0.5, 4) * 2, Volume(map, "pipe-2"), 3);
    }

    [Fact]
    public void ADoubleClickEndsTheLine_AndTheFirstPointClosesIt()
    {
        using var map = With(Key.U);
        Clicks(map, Top, V(0, 0, 0));
        DoubleClick(map, Top, V(3, 0, 0));
        Assert.Equal(3.2, map.Bounds("pipe-1").Size.X + map.Bounds("pipe-1").Size.Y, 1);
        map.Press(Key.Enter);
        Clicks(map, Top, V(0, 0, 1), V(3, 0, 1), V(3, 0, 3), V(0, 0, 3), V(0, 0, 1));
        Assert.True(map.Document.TryGetSolid(Assert.Single(map.Document.FindByName("pipe-2")), out var ring));
        Assert.Equal(4 * 16, ring.Faces.Length); // No ends.
        IsWell(map);
    }

    [Fact]
    public void WhatIsTooThickForABendIsSaid_AndAThinnerOneIsBuilt()
    {
        using var map = Piped(V(0, 0, 0), V(2, 0, 0), V(2, 0, 0.5f), V(0, 0, 0.5f));
        Assert.Single(map.Document.Objects());
        map.Press(Key.D1);
        Assert.Contains("tight", map.Map.Hint);
        var before = Volume(map, "pipe-1");
        map.Press(Key.Enter); // Not something else than what is shown.
        Assert.Contains("tight", map.Map.Hint);
        Assert.Equal(before, Volume(map, "pipe-1"));
        map.Press(Key.Backspace);
        map.Press(Key.Period);
        map.Press(Key.D2);
        Assert.DoesNotContain("tight", map.Map.Hint);
        Assert.False(map.Map.Message.IsProblem); // What the click said is gone too.
        map.Press(Key.Enter);
        Assert.Single(map.Session.History.Undo);
        IsWell(map);
    }

    [Fact]
    public void InSpaceALineGoesUp_AndOnAtThatHeight()
    {
        using var map = With(Key.U);
        Clicks(map, Space, V(-1, 0, 0), V(1, 0, 0));
        map.Press(Key.Y);
        map.MoveTo(Space, V(1, 1.4f, 0));
        map.Press(Key.D2);
        map.Press(Key.Enter);
        Clicks(map, Space, V(1, 2, 1));
        map.Press(Key.Enter);
        var box = map.Bounds("pipe-1");
        Assert.InRange(box.Max.Y, 2.05f, 2.11f);
        Assert.InRange(box.Max.Z, 0.99f, 1.01f);
        Assert.InRange(box.Min.X, -1.01f, -0.99f);
        IsWell(map);
    }

    [Fact]
    public void BackspaceGoesBackOverACornerInAnotherPlane()
    {
        using var map = With(Key.U);
        Clicks(map, Space, V(-1, 0, 0), V(1, 0, 0));
        map.Press(Key.Y);
        map.MoveTo(Space, V(1, 1.4f, 0));
        map.Press(Key.D2);
        map.Press(Key.Enter);
        map.Press(Key.Backspace);
        map.Press(Key.Enter);
        Assert.True(map.Bounds("pipe-1").Max.Y < 0.2f);
        Assert.Equal(1, map.Bounds("pipe-1").Max.X, 2);
    }

    [Fact]
    public void AnOutlineIsPutOnTheLine_AndScrollingChangesItsSize()
    {
        using var map = With(Key.U);
        var tool = Assert.IsAssignableFrom<IToolSettings>(map.Map.ActiveTool);
        Assert.Null(tool.Set(map.Map, "what", "\"outline\""));
        Clicks(map, LevelView.Front, V(0, 0, 0), V(0.5f, 0, 0), V(0.5f, 1, 0), V(0, 1, 0), V(0, 0, 0));
        Assert.Empty(map.Document.Objects());
        Clicks(map, Top, V(0, 0, 0), V(3, 0, 0));
        map.Press(Key.Enter);
        Assert.Equal(1.5, Volume(map, "follow-1"), 3);
        Assert.Equal(1, map.Bounds("follow-1").Size.Y, 3); // Up is still up.
        map.Press(Key.D2);
        Assert.Equal(6, Volume(map, "follow-1"), 3);
        map.Press(Key.Escape);
        Assert.Empty(map.Document.Objects());
    }

    [Theory]
    [InlineData(Key.U, "follow-1")]
    [InlineData(Key.K, "spin-1")]
    public void InEditModeTheChosenFaceIsTaken(Key key, string name)
    {
        using var map = With(Key.V);
        map.Box("a", V(-1, 0, -1), V(1, 1, 1));
        map.Click(Space, V(0.2f, 1, 0.2f));
        map.Press(Key.Tab);
        map.Press(Key.D3);
        map.Click(Space, V(0.2f, 1, 0.2f));
        Assert.Single(map.Session.Selection.Faces);
        map.Press(key);
        map.Frame(2);
        Assert.Empty(map.Session.Selection.Faces);
        if (key == Key.U)
        {
            map.MoveTo(Space, V(0, 2, 0));
            map.Press(Key.D2);
            map.Press(Key.Enter);
            map.Press(Key.Enter);
            Near(new LevelBounds(V(-1, 1, -1), V(1, 3, 1)), map.Bounds(name));
        }
        else
        {
            map.Click(Space, V(1, 1, 0.2f));
            Assert.Equal(Pi24 * 8, Volume(map, name), 2);
        }

        Assert.Equal(4, Volume(map, "a"), 3);
        IsWell(map);
    }

    [Fact]
    public void TheDetailsChangeWhatWasJustBuilt()
    {
        using var map = Turned();
        var tool = Assert.IsAssignableFrom<IToolSettings>(map.Map.ActiveTool);
        Assert.Null(tool.Set(map.Map, "angle", "180"));
        Assert.Equal(Pi24 / 2, Volume(map, "spin-1"), 3);
        Assert.NotNull(tool.Set(map.Map, "angle", "1000"));
        Assert.Equal(180, JsonSerializer.Deserialize<double>(tool.SettingsOf(map.Map)[0].Value!));
        Assert.Single(map.Session.History.Undo);
    }

    [Fact]
    public void SomethingElseEndsTheAdjusting()
    {
        using var map = Turned();
        map.Box("other", V(-3, 0, -3), V(-2, 1, -2));
        map.Wheel(-1);
        Assert.Equal(Pi24, Volume(map, "spin-1"), 3);
        Assert.Equal(2, map.Document.Objects().Count());
    }
}
