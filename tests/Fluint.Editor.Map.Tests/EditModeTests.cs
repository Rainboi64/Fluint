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

    [Theory]
    [InlineData(Key.R)]
    [InlineData(Key.S)]
    public void TurningAndScalingSaySoUntilThereIsAnOperation(Key key)
    {
        using var map = Editing();
        map.Press(Key.LeftSuper, Key.A);
        map.Press(key);
        Says(map, "only be moved");
        Assert.False(map.Map.IsDragging);
    }

    [Theory]
    [InlineData(ElementKind.Corners)]
    [InlineData(ElementKind.Edges)]
    [InlineData(ElementKind.Faces)]
    public void AsSoonAsAModuleBringsTheOperation_ItsKeyWorks(ElementKind kind)
    {
        using var map = Editing(kind, host: new TestHost("base-extended", new LevelWorkspace(Path.GetTempPath())));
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
