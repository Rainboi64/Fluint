//
// EditModeTests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Editor.Map.Tools;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Levels.Tests;
using Xunit;
using static Fluint.Editor.Map.Tests.MapDriver;

namespace Fluint.Editor.Map.Tests;

/// <summary>Tab, and what one then does to the corners, edges and faces of a block.</summary>
public class EditModeTests
{
    private static Vector3 V(float x, float y, float z)
    {
        return new Vector3(x, y, z);
    }

    /// <summary>A box "a" from (0, 0, 0) to (2, 2, 2), open in Edit mode.</summary>
    private static MapDriver Editing(ElementKind kind = ElementKind.Corners, IReadOnlyList<IMapTool>? tools = null, TestHost? host = null)
    {
        var map = new MapDriver(host, tools);
        map.Box("a", V(0, 0, 0), V(2, 2, 2));
        map.Press(Key.LeftSuper, Key.A);
        map.Press(Key.Tab);
        map.Press(Key.D1 + (int)kind);
        Assert.True(map.Map.Edit.IsOn);
        Assert.Equal(kind, map.Map.Edit.Kind);
        return map;
    }

    private static Solid Block(MapDriver map)
    {
        Assert.True(map.Document.TryGetSolid(Assert.Single(map.Document.FindByName("a")), out var solid));
        return solid;
    }

    /// <summary>Where the corners of everything that is picked are, each once.</summary>
    private static Vector3[] Picked(MapDriver map)
    {
        map.Map.Scene.Update(map.Document);
        var block = map.Map.Scene.Objects.Single(item => item.Name == "a");
        var corners = map.Session.Selection.Picked.SelectMany(element => element.CornersIn(block.Solid!)).ToHashSet();
        return [.. block.Points.Where((_, i) => corners.Contains(block.Solid!.Vertices[i].Id)).OrderBy(p => p.X).ThenBy(p => p.Y).ThenBy(p => p.Z)];
    }

    private static void IsPicked(MapDriver map, params Vector3[] corners)
    {
        var picked = Picked(map);
        Assert.True(corners.Length == picked.Length, $"Picked: {string.Join(" ", picked)}");
        foreach (var (expected, actual) in corners.OrderBy(p => p.X).ThenBy(p => p.Y).ThenBy(p => p.Z).Zip(picked))
        {
            Near(expected, actual);
        }
    }

    private static void Says(MapDriver map, string part, bool isProblem = true)
    {
        Assert.Contains(part, map.Map.Message.Text);
        Assert.Equal(isProblem, map.Map.Message.IsProblem);
    }

    // ---- in and out ----

    [Theory]
    [InlineData(Key.Tab)]
    [InlineData(Key.Escape)]
    public void TabGoesIn_AndTabOrEscGoesOut(Key leave)
    {
        using var map = Editing();
        Assert.Equal("pick", map.Map.ActiveTool!.Id);
        Assert.Equal(["pick"], map.Map.Tools.Select(tool => tool.Id));
        map.Press(leave);
        Assert.False(map.Map.Edit.IsOn);
        Assert.Equal(["a"], map.Selected());
        Assert.Equal("select", map.Map.ActiveTool!.Id);
        Assert.Equal(["create_box"], map.Session.History.Undo.Select(step => step.Label));
    }

    [Fact]
    public void ItNeedsExactlyOneBlock()
    {
        using var map = new MapDriver();
        map.Press(Key.Tab);
        Says(map, "Select a block");

        map.Box("a", V(0, 0, 0), V(1, 1, 1));
        map.Box("b", V(2, 0, 0), V(3, 1, 1));
        map.Press(Key.LeftSuper, Key.A);
        var both = map.Session.Selection;
        map.Press(Key.Tab);
        Says(map, "only one");
        Assert.Same(both, map.Session.Selection);

        map.Map.Actions.Group();
        map.Frame();
        map.Press(Key.Tab);
        Says(map, "group");

        map.Host.Editor.ExecuteJson(map.Session, """{"op": "create_entity", "name": "lamp", "class": "light", "position": [0, 3, 0]}""");
        map.Session.Selection = LevelSelection.Of(map.Document.IdOf(map.Document.FindByName("lamp").Single()));
        map.Frame();
        map.Press(Key.Tab);
        Says(map, "not a block");
        Assert.False(map.Map.Edit.IsOn);
    }

    [Fact]
    public void NothingElseCanBeClicked()
    {
        using var map = Editing();
        map.Box("b", V(-3, 0, -3), V(-1, 2, -1));
        map.Click(LevelView.Top, V(-3, 0, -2));
        map.Click(LevelView.Perspective, V(-2, 2, -2));
        Assert.Equal(["a"], map.Selected());
        Assert.True(map.Map.Edit.IsOn);
    }

    [Fact]
    public void WhatIsForWholeObjectsIsRefused()
    {
        using var map = Editing();
        foreach (var keys in (Key[][])[[Key.Delete], [Key.LeftSuper, Key.D], [Key.LeftSuper, Key.G], [Key.H]])
        {
            map.Map.Say("");
            map.Press(keys);
            Says(map, "whole objects");
        }

        Assert.Single(map.Document.Objects());
        Assert.True(map.Map.Edit.IsOn);
        Assert.Equal(["create_box"], map.Session.History.Undo.Select(step => step.Label));
    }

    // ---- picking ----

    [Fact]
    public void In3DOnlyWhatCanBeSeenIsPicked()
    {
        using var map = Editing();
        map.Click(LevelView.Perspective, V(2, 2, 2));
        IsPicked(map, V(2, 2, 2));
        map.Click(LevelView.Perspective, V(0, 2, 2), Key.LeftShift);
        IsPicked(map, V(2, 2, 2), V(0, 2, 2));
        map.Click(LevelView.Perspective, V(2, 2, 2), Key.LeftShift);
        IsPicked(map, V(0, 2, 2));
        map.Click(LevelView.Perspective, V(0, 0, 0)); // Behind the block.
        Assert.DoesNotContain(Picked(map), corner => corner == V(0, 0, 0));

        map.Press(Key.D3);
        map.Click(LevelView.Perspective, V(1, 2, 1));
        IsPicked(map, V(0, 2, 0), V(0, 2, 2), V(2, 2, 0), V(2, 2, 2));
        map.Press(Key.D2);
        map.Click(LevelView.Perspective, V(2, 2, 1));
        IsPicked(map, V(2, 2, 0), V(2, 2, 2));
    }

    [Fact]
    public void ABoxIn3DLeavesOutWhatIsHidden()
    {
        using var map = Editing();
        map.Drag(map.On(LevelView.Perspective, V(0, 0, 0)) + new Vector2(-150, -140), map.On(LevelView.Perspective, V(0, 0, 0)) + new Vector2(150, 140));
        Assert.Equal(7, Picked(map).Length);
        Assert.DoesNotContain(Picked(map), corner => corner == V(0, 0, 0));
    }

    [Fact]
    public void InAFlatViewCornersOnTopOfEachOtherArePickedTogether_AndOneByOneAfterThat()
    {
        using var map = Editing();
        map.Click(LevelView.Top, V(2, 0, 2));
        IsPicked(map, V(2, 0, 2), V(2, 2, 2));
        map.Click(LevelView.Top, V(2, 0, 2));
        IsPicked(map, V(2, 2, 2)); // The closest to the viewer.
        map.Click(LevelView.Top, V(2, 0, 2));
        IsPicked(map, V(2, 0, 2));
        map.Click(LevelView.Top, V(2, 0, 2));
        IsPicked(map, V(2, 0, 2), V(2, 2, 2));
        map.Click(LevelView.Top, V(-3, 0, -3));
        IsPicked(map);
    }

    [Fact]
    public void InAFlatViewEdgesAndFacesArePickedByTheirLines()
    {
        using var map = Editing(ElementKind.Edges);
        map.Click(LevelView.Front, V(1, 2, 0));
        IsPicked(map, V(0, 2, 0), V(2, 2, 0), V(0, 2, 2), V(2, 2, 2));
        map.Click(LevelView.Front, V(2, 2, 0)); // An edge seen along its length.
        IsPicked(map, V(2, 2, 0), V(2, 2, 2));

        map.Press(Key.D3);
        map.Click(LevelView.Front, V(1, 2, 0));
        IsPicked(map, V(0, 2, 0), V(2, 2, 0), V(0, 2, 2), V(2, 2, 2));
        map.Click(LevelView.Front, V(1, 1, 0)); // The area: what looks at the viewer first.
        IsPicked(map, V(0, 0, 2), V(2, 0, 2), V(0, 2, 2), V(2, 2, 2));
        map.Click(LevelView.Front, V(1, 1, 0));
        IsPicked(map, V(0, 0, 0), V(2, 0, 0), V(0, 2, 0), V(2, 2, 0));
    }

    [Fact]
    public void ABoxPicksAtAnyDepth_ToTheRightWhatIsInside_ToTheLeftWhatItTouches()
    {
        using var map = Editing(ElementKind.Edges);
        map.Drag(LevelView.Top, V(1, 0, -1), V(3, 0, 1));
        Assert.Single(map.Session.Selection.Edges); // The upright one at (2, 0).
        map.Drag(LevelView.Top, V(3, 0, 1), V(1, 0, -1));
        Assert.Equal(5, map.Session.Selection.Edges.Length); // With two along each side.
        map.Drag(LevelView.Top, V(-1, 0, 1.5f), V(0.5f, 0, 3), Key.LeftShift);
        Assert.Equal(6, map.Session.Selection.Edges.Length);
    }

    [Fact]
    public void SelectAllPicksAll_AndAnotherKindKeepsThePlace()
    {
        using var map = Editing();
        map.Press(Key.LeftSuper, Key.A);
        Assert.Equal(8, map.Session.Selection.Vertices.Length);
        map.Press(Key.D2);
        Assert.Equal(12, map.Session.Selection.Edges.Length);
        map.Press(Key.D3);
        Assert.Equal(6, map.Session.Selection.Faces.Length);
        map.Click(LevelView.Perspective, V(1, 2, 1));
        map.Press(Key.D2);
        Assert.Equal(4, map.Session.Selection.Edges.Length);
        Assert.Empty(map.Session.Selection.Faces);
        map.Press(Key.D3);
        Assert.Single(map.Session.Selection.Faces);
    }

    [Fact]
    public void WhatAClickWouldPickIsKnownBeforehand()
    {
        using var map = Editing(ElementKind.Faces);
        map.MoveTo(LevelView.Perspective, V(1, 2, 1));
        Assert.Equal(ElementKind.Faces, Assert.Single(map.Map.HoveredElements).Kind);
        Assert.Empty(map.Session.Selection.Faces);
        map.MoveTo(LevelView.Top, V(-3, 0, -3));
        Assert.Empty(map.Map.HoveredElements);
    }

    // ---- moving ----

    [Fact]
    public void GMovesWhatIsPicked_WithAnAxisNumbersAndSnapping_InOneStep()
    {
        using var map = Editing(ElementKind.Faces);
        map.Click(LevelView.Perspective, V(1, 2, 1));
        map.MoveTo(LevelView.Front, V(1, 1, 0));
        map.Press(Key.G);
        map.MoveTo(LevelView.Front, V(1.53f, 2.04f, 0));
        IsPicked(map, V(0.5f, 3, 0), V(2.5f, 3, 0), V(0.5f, 3, 2), V(2.5f, 3, 2));
        map.Press(Key.Y);
        Near(new LevelBounds(V(0, 0, 0), V(2, 3, 2)), map.Bounds("a"));
        map.Press(Key.D1);
        map.Press(Key.Period);
        map.Press(Key.D3);
        Near(new LevelBounds(V(0, 0, 0), V(2, 3.3f, 2)), map.Bounds("a"));
        map.Press(Key.Enter);
        Assert.Equal(["create_box", "move faces"], map.Session.History.Undo.Select(step => step.Label));
        Assert.Single(map.Session.Selection.Faces);

        map.Press(Key.LeftSuper, Key.Z);
        Near(V(2, 2, 2), map.Bounds("a").Max);
        Assert.True(map.Map.Edit.IsOn);
        Assert.Single(map.Session.Selection.Faces);
        map.Press(Key.LeftSuper, Key.LeftShift, Key.Z);
        Near(V(2, 3.3f, 2), map.Bounds("a").Max);
    }

    [Fact]
    public void ABentFaceStaysOneFace()
    {
        using var map = Editing();
        map.Click(LevelView.Perspective, V(2, 2, 2));
        map.MoveTo(LevelView.Front, V(0, 0, 0));
        map.Press(Key.G);
        map.Press(Key.Y);
        map.Press(Key.D1);
        map.Press(Key.Enter);
        Near(V(2, 3, 2), map.Bounds("a").Max);
        Assert.Equal(6, Block(map).Faces.Length);
        Assert.Equal(8, Block(map).Vertices.Length);
    }

    [Fact]
    public void ACornerCanBeDraggedAtOnce_InOneStep_AndEscPutsItBack()
    {
        using var map = Editing();
        map.Drag(LevelView.Top, V(2, 0, 2), V(3.03f, 0, 3.02f));
        IsPicked(map, V(3, 0, 3), V(3, 2, 3)); // Both, because both are there.
        Assert.Equal(["create_box", "move corners"], map.Session.History.Undo.Select(step => step.Label));

        map.Hold(map.On(LevelView.Top, V(3, 0, 3)), map.On(LevelView.Top, V(4, 0, 3)));
        Near(V(4, 2, 3), map.Bounds("a").Max);
        map.Press(Key.Escape);
        Near(V(3, 2, 3), map.Bounds("a").Max);
        map.Input.Release(MouseButton.Left);
        map.Frame(2);
        Assert.True(map.Map.Edit.IsOn);
        Assert.Equal(2, map.Session.History.Undo.Count);
        Assert.Null(map.Session.History.Transaction);
    }

    [Fact]
    public void In3DADragMovesAlongTheGround_AndAnArrowAlongItsAxis()
    {
        using var map = Editing(ElementKind.Faces);
        map.Click(LevelView.Perspective, V(1, 2, 1));
        map.Drag(LevelView.Perspective, V(1.4f, 2, 1.4f), V(2.4f, 2, 1.4f));
        IsPicked(map, V(1, 2, 0), V(3, 2, 0), V(1, 2, 2), V(3, 2, 2));

        var middle = map.Map.SelectionBounds!.Value.Center;
        map.Drag(LevelView.Perspective, middle + V(0, 0.6f, 0), middle + V(0, 1.6f, 0));
        Near(V(3, 3, 2), map.Bounds("a").Max);
        Near(V(0, 0, 0), map.Bounds("a").Min);
    }

    [Fact]
    public void ArrowKeysMoveByOneGridStep()
    {
        using var map = Editing();
        map.Click(LevelView.Top, V(2, 0, 0));
        map.Press(Key.Right);
        Near(V(2 + map.Session.Grid.Size, 2, 2), map.Bounds("a").Max);
        Near(V(0, 0, 0), map.Bounds("a").Min);
    }

    [Fact]
    public void ACollapsedBlockIsRefusedWithAReason_AndTheBlockIsAsItWas()
    {
        using var map = Editing(ElementKind.Faces);
        var before = Level.State(map.Document);
        map.Click(LevelView.Perspective, V(1, 2, 1));
        map.MoveTo(LevelView.Front, V(1, 2, 0));
        map.Press(Key.G);
        map.MoveTo(LevelView.Front, V(1, 0, 0));
        Says(map, "flat");
        Assert.Equal(before, Level.State(map.Document));
        map.MoveTo(LevelView.Front, V(1, 1, 0)); // The next place is fine, so the message goes.
        Assert.False(map.Map.Message.IsProblem);
        Near(V(2, 1, 2), map.Bounds("a").Max);
        map.MoveTo(LevelView.Front, V(1, 0, 0));
        map.Press(Key.Enter);
        Assert.Equal(before, Level.State(map.Document));
        Assert.Equal(["create_box"], map.Session.History.Undo.Select(step => step.Label));
        Assert.True(map.Map.Edit.IsOn);
    }

    [Fact]
    public void WithNothingPicked_GSaysSo()
    {
        using var map = Editing();
        map.Press(Key.G);
        Says(map, "Nothing is picked");
        Assert.False(map.Map.IsDragging);
    }

    // ---- what others do meanwhile ----

    [Fact]
    public void ItEndsWhenTheBlockIsGone()
    {
        using var map = Editing();
        map.Press(Key.LeftSuper, Key.Z); // Takes back that it was made.
        Assert.False(map.Map.Edit.IsOn);
        Says(map, "no longer there");
        map.Press(Key.LeftSuper, Key.LeftShift, Key.Z);
        Assert.NotEmpty(map.Document.FindByName("a"));
        Assert.False(map.Map.Edit.IsOn);
    }

    [Fact]
    public void AnAgentCanDeleteOrChangeTheBlockMeanwhile()
    {
        using var map = Editing();
        map.Press(Key.LeftSuper, Key.A);
        var agent = map.Document.OpenSession("agent", LevelUserKind.Agent);
        var result = map.Host.Editor.ExecuteJson(agent, """{"op": "clip", "objects": ["a"], "point": [1, 0, 0], "normal": [1, 0, 0], "keep": "back"}""");
        Assert.True(result.Ok, result.Error?.Message);
        map.Frame();
        Assert.True(map.Map.Edit.IsOn);
        Assert.NotEmpty(map.Session.Selection.Vertices);
        Assert.All(map.Session.Selection.Vertices, id => Assert.True(Block(map).HasVertex(id)));

        Assert.True(map.Host.Editor.ExecuteJson(agent, """{"op": "delete", "objects": ["a"]}""").Ok);
        map.Frame();
        Assert.False(map.Map.Edit.IsOn);
        Assert.Null(map.Map.SelectionBounds);
        map.Press(Key.G);
        Assert.False(map.Map.IsDragging);
    }

    [Fact]
    public void AnotherLevelIsNotInEditMode_AndTheFirstIsAsItWasLeft()
    {
        using var map = Editing(ElementKind.Faces);
        map.Click(LevelView.Perspective, V(1, 2, 1));
        var first = map.Document;
        var second = map.Host.Documents.Create();
        map.Host.Workspace.Documents.Add(second);
        map.Host.Workspace.Current = second;
        map.Frame();
        Assert.False(map.Map.Edit.IsOn);
        Assert.Equal("select", map.Map.ActiveTool!.Id);
        map.Host.Workspace.Current = first;
        map.Frame();
        Assert.True(map.Map.Edit.IsOn);
        Assert.Single(map.Session.Selection.Faces);
    }

    [Fact]
    public void ARightClickOnSomethingElseStaysInEditMode()
    {
        using var map = Editing();
        map.Map.Edit.Leave();
        map.Box("b", V(-3, 0, 0), V(-1, 2, 2));
        var (a, b) = (map.Document.IdOf(map.Document.FindByName("a")[0]), map.Document.IdOf(map.Document.FindByName("b")[0]));
        map.Session.Selection = LevelSelection.Of(a);
        map.Press(Key.Tab);
        map.Map.Actions.SelectForMenu(b);
        Assert.True(map.Map.Edit.IsOn);
        Assert.Equal(a, Assert.Single(map.Session.Selection.Objects));
        map.Press(Key.Tab);
        map.Map.Actions.SelectForMenu(b);
        Assert.Equal(b, Assert.Single(map.Session.Selection.Objects));
    }

    [Fact]
    public void AReplacedEditorGoesOnWhereTheOldOneWas()
    {
        using var map = Editing(ElementKind.Faces);
        map.Click(LevelView.Perspective, V(1, 2, 1));
        var next = new MapController(map.Host.Workspace, map.Host.Editor, map.Host.Documents, map.Host.Packet.GetSingleton<ISolidTriangulator>(),
            () => [new SelectTool(), new ElementTool()]);
        next.Update(map.Input, 0.01, map.Over, true);
        Assert.True(next.Edit.IsOn);
        Assert.Equal("pick", next.ActiveTool!.Id);
        Assert.Single(next.Session.Selection.Faces);
    }

    // ---- tools of other modules ----

    [Fact]
    public void AnotherModuleCanBringATool_AndAFailureGoesBackToPicking()
    {
        var guest = new GuestTool();
        using var map = Editing(ElementKind.Corners, [new SelectTool(), new BlockTool(), new ElementTool(), guest]);
        Assert.Equal(["pick", "guest"], map.Map.Tools.Select(tool => tool.Id));
        map.Press(Key.K);
        map.Frame();
        Assert.Same(guest, map.Map.ActiveTool);
        Assert.Equal("select", map.Map.State.Tool); // For later, outside.
        guest.Fails = true;
        map.Frame(2);
        Assert.Equal("pick", map.Map.ActiveTool!.Id);
        Assert.True(map.Map.Edit.IsOn);
    }

    // ---- turning and scaling ----

    [Theory]
    [InlineData(ElementKind.Corners)]
    [InlineData(ElementKind.Edges)]
    [InlineData(ElementKind.Faces)]
    public void SScalesWhatIsPicked(ElementKind kind)
    {
        using var map = Editing(kind);
        map.Click(LevelView.Front, V(1, 2, 0)); // Nothing for corners, the lines or the area of the top for the others.
        if (kind == ElementKind.Corners)
        {
            map.Drag(LevelView.Front, V(-1, 1, 0), V(3, 3, 0));
        }

        map.Press(Key.S);
        Assert.True(map.Map.Transform.IsRunning);
        map.Press(Key.X);
        map.Press(Key.D2);
        IsPicked(map, V(-1, 2, 0), V(3, 2, 0), V(-1, 2, 2), V(3, 2, 2));
        map.Press(Key.Enter);
        Assert.Equal(["create_box", $"scale {kind.ToString().ToLowerInvariant()}"], map.Session.History.Undo.Select(step => step.Label));
        Assert.Equal(8, Block(map).Vertices.Length);
    }

    [Fact]
    public void SFollowsTheMouse_AndMakesATaperedTower()
    {
        using var map = Editing(ElementKind.Faces);
        map.Click(LevelView.Perspective, V(1, 2, 1));
        map.MoveTo(LevelView.Top, V(3, 0, 1));
        map.Press(Key.S);
        map.MoveTo(LevelView.Top, V(2, 0, 1)); // Half as far from the middle.
        IsPicked(map, V(0.5f, 2, 0.5f), V(1.5f, 2, 0.5f), V(0.5f, 2, 1.5f), V(1.5f, 2, 1.5f));
        Near(new LevelBounds(V(0, 0, 0), V(2, 2, 2)), map.Bounds("a"));
        map.Press(Key.Escape);
        Assert.Equal(["create_box"], map.Session.History.Undo.Select(step => step.Label));
        IsPicked(map, V(0, 2, 0), V(2, 2, 0), V(0, 2, 2), V(2, 2, 2));
    }

    [Fact]
    public void RTurnsWhatIsPicked_WithAnAxisNumbersAndSnapping()
    {
        using var map = Editing(ElementKind.Faces);
        map.Click(LevelView.Perspective, V(1, 2, 1));
        map.MoveTo(LevelView.Top, V(3, 0, 1));
        map.Press(Key.R);
        map.MoveTo(LevelView.Top, V(2.45f, 0, -0.4f)); // About 44 degrees, which snaps to 45.
        var far = MathF.Sqrt(2);
        IsPicked(map, V(1 - far, 2, 1), V(1 + far, 2, 1), V(1, 2, 1 - far), V(1, 2, 1 + far));
        map.Press(Key.X);
        foreach (var key in (Key[])[Key.D3, Key.D0])
        {
            map.Press(key);
        }

        map.Press(Key.Enter);
        Assert.Equal(["create_box", "rotate faces"], map.Session.History.Undo.Select(step => step.Label));
        var (sin, cos) = MathF.SinCos(MathF.PI / 6);
        IsPicked(map, V(0, 2 + sin, 1 - cos), V(2, 2 + sin, 1 - cos), V(0, 2 - sin, 1 + cos), V(2, 2 - sin, 1 + cos));
        map.Press(Key.LeftSuper, Key.Z);
        Near(new LevelBounds(V(0, 0, 0), V(2, 2, 2)), map.Bounds("a"));
    }

    [Theory]
    [InlineData(Key.R)]
    [InlineData(Key.S)]
    public void OneCornerCannotBeTurnedOrScaled(Key key)
    {
        using var map = Editing();
        map.Click(LevelView.Perspective, V(2, 2, 2));
        map.Press(key);
        Says(map, "only a point", false);
        Assert.False(map.Map.IsDragging);
    }

    // ---- extruding and insetting ----

    [Fact]
    public void EPullsAFaceOut_InOneStep_AndTheNewFaceIsPicked()
    {
        using var map = Editing(ElementKind.Faces);
        map.Click(LevelView.Perspective, V(1, 2, 1));
        map.MoveTo(LevelView.Front, V(1, 1, 0));
        map.Press(Key.E);
        Near(V(2, 2, 2), map.Bounds("a").Max);
        map.MoveTo(LevelView.Front, V(2.2f, 2.04f, 0)); // Sideways does not count, and it snaps.
        IsPicked(map, V(0, 3, 0), V(2, 3, 0), V(0, 3, 2), V(2, 3, 2));
        Assert.Equal(10, Block(map).Faces.Length);
        map.MoveTo(LevelView.Front, V(1, 1.5f, 0));
        Near(V(2, 2.5f, 2), map.Bounds("a").Max);
        Assert.Equal(10, Block(map).Faces.Length); // From the beginning each time, not one on top of the other.
        map.Press(Key.D1);
        map.Press(Key.Period);
        map.Press(Key.D3);
        map.Press(Key.Enter);
        Near(V(2, 3.3f, 2), map.Bounds("a").Max);
        Assert.Equal(["create_box", "extrude faces"], map.Session.History.Undo.Select(step => step.Label));
        Assert.Single(map.Session.Selection.Faces);
        Assert.Empty(map.Host.Queries.Validate(Block(map)).Problems);

        map.Press(Key.LeftSuper, Key.Z);
        Near(V(2, 2, 2), map.Bounds("a").Max);
        Assert.Equal(6, Block(map).Faces.Length);
        Assert.Single(map.Session.Selection.Faces);
        map.Press(Key.LeftSuper, Key.LeftShift, Key.Z);
        Near(V(2, 3.3f, 2), map.Bounds("a").Max);
    }

    [Theory]
    [InlineData(Key.E)]
    [InlineData(Key.I)]
    public void EscOrARightClickLeavesNothingBehind_AndNeitherDoesAClickAtTheBeginning(Key key)
    {
        using var map = Editing(ElementKind.Faces);
        map.Click(LevelView.Perspective, V(1, 2, 1));
        var before = Level.State(map.Document);
        for (var i = 0; i < 3; i++)
        {
            map.MoveTo(LevelView.Front, V(1, 1, 0));
            map.Press(key);
            Assert.True(map.Map.Transform.IsRunning);
            if (i < 2)
            {
                map.MoveTo(LevelView.Front, V(1, 1.5f, 0));
                Assert.NotEqual(before, Level.State(map.Document));
            }

            if (i == 0)
            {
                map.Press(Key.Escape);
            }
            else
            {
                map.Input.Press(i == 1 ? MouseButton.Right : MouseButton.Left);
                map.Frame();
                map.Input.Release(i == 1 ? MouseButton.Right : MouseButton.Left);
                map.Frame();
            }

            Assert.False(map.Map.IsDragging);
            Assert.Equal(before, Level.State(map.Document));
            Assert.Equal(["create_box"], map.Session.History.Undo.Select(step => step.Label));
            Assert.True(map.Map.Edit.IsOn);
        }
    }

    [Fact]
    public void WhereTheViewLooksAlongTheDirection_UpIsOut()
    {
        using var map = Editing(ElementKind.Faces);
        map.Click(LevelView.Perspective, V(1, 2, 1));
        map.MoveTo(LevelView.Top, V(1, 0, 1));
        map.Press(Key.E);
        map.MoveTo(LevelView.Top, V(1, 0, 0));
        Near(V(2, 3, 2), map.Bounds("a").Max);
    }

    [Fact]
    public void NeighboursAreExtrudedAsOne_AndOppositeFacesEachTheirOwnWay()
    {
        using var map = Editing(ElementKind.Faces);
        map.Click(LevelView.Perspective, V(1, 2, 1));
        map.Click(LevelView.Perspective, V(2, 1, 1), Key.LeftShift);
        map.Press(Key.E);
        map.Press(Key.D1);
        map.Press(Key.Enter);
        Assert.Equal(12, Block(map).Faces.Length); // Six new sides, and none between the two.
        var way = MathF.Sqrt(0.5f);
        Near(V(2 + way, 2 + way, 2), map.Bounds("a").Max);

        map.Press(Key.LeftSuper, Key.Z);
        map.Click(LevelView.Front, V(1, 2, 0));
        map.Click(LevelView.Front, V(1, 0, 0), Key.LeftShift);
        map.MoveTo(LevelView.Front, V(1, 1.75f, 0));
        map.Press(Key.E);
        map.MoveTo(LevelView.Front, V(1, 2.75f, 0));
        Near(new LevelBounds(V(0, -1, 0), V(2, 3, 2)), map.Bounds("a"));
    }

    [Fact]
    public void IPutsASmallerFaceInside_WhichCanBePushedInUntilItComesOutBelow()
    {
        using var map = Editing(ElementKind.Faces);
        map.Click(LevelView.Perspective, V(1, 2, 1));
        map.MoveTo(LevelView.Front, V(1, 1, 0));
        map.Press(Key.I);
        map.MoveTo(LevelView.Front, V(1.52f, 1, 0));
        IsPicked(map, V(0.5f, 2, 0.5f), V(1.5f, 2, 0.5f), V(0.5f, 2, 1.5f), V(1.5f, 2, 1.5f));
        map.MoveTo(LevelView.Front, V(3, 1, 0));
        Says(map, "too wide");
        foreach (var key in (Key[])[Key.Period, Key.D2, Key.Enter])
        {
            map.Press(key);
        }

        IsPicked(map, V(0.2f, 2, 0.2f), V(1.8f, 2, 0.2f), V(0.2f, 2, 1.8f), V(1.8f, 2, 1.8f));
        Assert.Equal(["create_box", "inset faces"], map.Session.History.Undo.Select(step => step.Label));

        map.MoveTo(LevelView.Front, V(1, 2, 0));
        map.Press(Key.E);
        map.MoveTo(LevelView.Front, V(1, 1, 0));
        Assert.Equal(1, Picked(map)[0].Y, 3);
        Assert.False(map.Map.Message.IsProblem);
        var pit = Level.State(map.Document);
        map.MoveTo(LevelView.Front, V(1, 0, 0)); // On the bottom, and then through it.
        Says(map, "go through itself");
        map.MoveTo(LevelView.Front, V(1, -1, 0));
        Says(map, "go through itself");
        Assert.NotEqual(pit, Level.State(map.Document));
        map.MoveTo(LevelView.Front, V(1, 1, 0));
        Assert.False(map.Map.Message.IsProblem);
        Assert.Equal(pit, Level.State(map.Document));
        map.Press(Key.Enter);
        Assert.Equal(3, map.Session.History.Undo.Count);
    }

    [Fact]
    public void WhatCannotBeExtrudedIsRefusedWithAReason()
    {
        using var map = Editing();
        map.Press(Key.E);
        Says(map, "Nothing is picked");
        map.Press(Key.LeftSuper, Key.A);
        map.Press(Key.E);
        Says(map, "Only faces can be extruded");
        map.Press(Key.D2);
        map.Press(Key.I);
        Says(map, "Only faces can be inset");
        map.Press(Key.D3);
        map.Press(Key.E); // All six.
        map.Press(Key.D1);
        Says(map, "opposite sides");
        map.Press(Key.Escape);

        map.Click(LevelView.Perspective, V(1, 2, 1));
        map.Press(Key.E);
        map.Press(Key.Minus);
        map.Press(Key.D1);
        Says(map, "For a pit, press I first");
        map.Press(Key.Enter);
        Assert.Equal(["create_box"], map.Session.History.Undo.Select(step => step.Label));
    }

    [Fact]
    public void EAndIAreOnlyForEditMode()
    {
        using var map = Editing(ElementKind.Faces);
        Assert.DoesNotContain("extrude", map.Map.Hint);
        map.Click(LevelView.Perspective, V(1, 2, 1));
        Assert.Contains("E: pull out   I: inset", map.Map.Hint);
        map.Press(Key.E);
        Assert.Contains("exact amount", map.Map.Hint);
        map.Press(Key.Escape);
        map.Press(Key.Tab);
        map.Press(Key.E);
        map.Press(Key.I);
        Assert.False(map.Map.IsDragging);
        Assert.False(map.Map.Message.IsProblem);
    }

    [Fact]
    public void AnAgentWhoChangesTheBlockMeanwhile_EndsTheExtrusion()
    {
        using var map = Editing(ElementKind.Faces);
        map.Click(LevelView.Perspective, V(1, 2, 1));
        map.MoveTo(LevelView.Front, V(1, 1, 0));
        map.Press(Key.E);
        map.MoveTo(LevelView.Front, V(1, 2, 0));
        var agent = map.Document.OpenSession("agent", LevelUserKind.Agent);
        Assert.True(map.Host.Editor.ExecuteJson(agent, """{"op": "move_elements", "object": "a", "faces": "east", "by": [1, 0, 0]}""").Ok);
        map.Frame();
        Assert.False(map.Map.IsDragging);
        Says(map, "Stopped");
        Assert.Equal(3, map.Bounds("a").Max.X);
    }

    [Fact]
    public void ATurnedBlockIsExtrudedWhereItLooks()
    {
        using var map = Editing(ElementKind.Faces);
        Assert.True(map.Host.Editor.ExecuteJson(map.Session, """{"op": "rotate", "objects": ["a"], "axis": "y", "degrees": 30}""").Ok);
        map.Frame();
        var solid = Block(map);
        var pose = map.Document.PoseOf(map.Document.FindByName("a").Single());
        var east = solid.Faces.MaxBy(face => solid.Normal(face).X)!;
        var way = pose.DirectionToWorld(solid.Normal(east)).ToVector3();
        map.Session.Selection = map.Session.Selection.Picking([SolidElement.Face(east.Id)]);
        var before = map.Map.SelectionBounds!.Value.Center;
        map.MoveTo(LevelView.Top, V(0, 0, 0));
        map.Press(Key.E);
        map.MoveTo(LevelView.Top, way * 1.05f);
        Near(before + way, map.Map.SelectionBounds!.Value.Center); // The distance is on the grid.
    }

    [Fact]
    public void AToolOfAnotherModuleCanLetANumberOfItsOperationFollowTheMouse()
    {
        using var map = Editing(ElementKind.Faces);
        map.MoveTo(LevelView.Front, V(0, 0, 0));
        ((IMapContext)map.Map).BeginAmount(new MapAmount
        {
            Label = "stretch", Along = Vector3.UnitX, Origin = V(2, 1, 1),
            Request = by => LevelJson.Serialize(new { op = "move_elements", @object = "a", faces = "east", by = V(by, 0, 0) })
        }, map.Map.Pointer);
        map.MoveTo(LevelView.Front, V(0.49f, 1, 0));
        Near(V(2.5f, 2, 2), map.Bounds("a").Max);
        map.Press(Key.Enter);
        Assert.Equal("stretch", map.Session.History.Undo[^1].Label);
    }

    private sealed class GuestTool : IMapTool
    {
        public bool Fails { get; set; }

        public string Id => "guest";

        public string Title => "Guest";

        public Key Shortcut => Key.K;

        public int Order => 5;

        public bool IsForElements => true;

        public string Hint(IMapContext context)
        {
            return "";
        }

        public void Update(IMapContext context, InputFrame input)
        {
            if (Fails)
            {
                throw new InvalidOperationException("broken");
            }
        }

        public void Draw(IMapContext context, IMapPainter painter)
        {
        }

        public void Cancel(IMapContext context)
        {
        }
    }
}
