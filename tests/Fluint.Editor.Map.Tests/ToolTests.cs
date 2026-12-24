//
// ToolTests.cs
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

public class ToolTests
{
    private static Vector3 V(float x, float y, float z)
    {
        return new Vector3(x, y, z);
    }

    // ---- drawing blocks ----

    [Fact]
    public void ABlockIsDrawnInOneViewAndGivenItsHeightInAnother()
    {
        using var map = new MapDriver();
        map.Press(Key.B);
        Assert.Equal("block", map.Map.State.Tool);

        map.Drag(LevelView.Top, V(-1.03f, 0, -1.02f), V(2.05f, 0, 0.98f));
        Assert.Null(map.Map.State.PendingBlock); // Built when the mouse is released.
        Assert.Equal(["box-1"], map.Selected());
        Near(new LevelBounds(V(-1, 0, -1), V(2, 1, 1)), map.Bounds("box-1"));
        Assert.Equal("block", map.Map.State.Tool);

        // The handle in the middle of the top edge, in the view from the south.
        map.Drag(LevelView.Front, V(0.5f, 1, 0), V(0.5f, 2.52f, 0));
        map.Press(Key.Enter);
        Assert.Equal(["box-1"], map.Selected());
        Near(new LevelBounds(V(-1, 0, -1), V(2, 2.5f, 1)), map.Bounds("box-1"));
        Assert.Equal("create_box", Assert.Single(map.Session.History.Undo).Label);

        map.Press(Key.LeftControl, Key.Z);
        Assert.Empty(map.Document.Objects());
        map.Press(Key.LeftControl, Key.LeftShift, Key.Z);
        Assert.Single(map.Document.Objects());

        // The next one starts with the height of the last one.
        map.Drag(LevelView.Left, V(0, 0, 2), V(0, 1, 3));
        Near(new LevelBounds(V(-1, 0, 2), V(2, 1, 3)), map.Bounds(Assert.Single(map.Selected())));
        map.Press(Key.Escape);
        Assert.Equal("block", map.Map.State.Tool);
        Assert.Equal(2, map.Document.Objects().Count); // Esc keeps the block.
        map.Press(Key.Escape);
        Assert.Equal("select", map.Map.State.Tool);
    }

    [Fact]
    public void EscapeInTheMiddleOfAStretchPutsTheBlockBack()
    {
        using var map = new MapDriver();
        map.Press(Key.B);
        map.Drag(LevelView.Top, V(0, 0, 0), V(2, 0, 2));
        var before = map.Bounds("box-1");
        map.Hold(map.On(LevelView.Top, V(2, 0, 1)), map.On(LevelView.Top, V(4, 0, 1)));
        Near(new LevelBounds(V(0, 0, 0), V(4, 1, 2)), map.Bounds("box-1")); // Built again while the mouse moves.
        map.Press(Key.Escape);
        Near(before, map.Bounds("box-1"));
        map.Input.Release(MouseButton.Left);
        map.Frame();

        // G moves it. Dragging inside draws on it.
        Assert.Single(map.Session.History.Undo);
        map.MoveTo(LevelView.Top, V(1, 0, 1));
        map.Press(Key.G);
        map.MoveTo(LevelView.Top, V(2, 0, 1));
        map.Press(Key.Enter);
        Near(new LevelBounds(V(1, 0, 0), V(3, 1, 2)), map.Bounds("box-1"));
    }

    [Theory]
    [InlineData("create_box")]
    [InlineData("create_wedge")]
    [InlineData("create_cylinder")]
    [InlineData("create_stairs")]
    [InlineData("create_arch")]
    [InlineData("create_room")]
    [InlineData("create_pyramid")] // From a module this one knows nothing about.
    public void EveryShapeCanBeBuiltWithoutTypingAnything(string shape)
    {
        using var map = new MapDriver(new TestHost("base-extended", new LevelWorkspace(Path.GetTempPath())));
        Assert.Contains(shape, Shapes.Of(map.Map.Operations).Select(operation => operation.Name));
        map.Map.State.Shape = shape;
        map.Press(Key.B);
        map.Drag(LevelView.Top, V(-2, 0, -2), V(2, 0, 2));
        Assert.False(map.Map.Message.IsProblem, map.Map.Message.Text);
        var id = map.Document.IdOf(Assert.Single(map.Session.SelectedObjects()));
        map.Drag(LevelView.Front, V(0, 1, 0), V(0, 3, 0));

        Assert.False(map.Map.Message.IsProblem, map.Map.Message.Text);
        var made = Assert.Single(map.Session.SelectedObjects());
        Assert.Equal(id, map.Document.IdOf(made)); // Still the same object to everybody else.
        Near(new LevelBounds(V(-2, 0, -2), V(2, 3, 2)), map.Document.BoundsOf(made)!.Value);
        Assert.Single(map.Session.History.Undo);
    }

    [Fact]
    public void ABoxThatIsTooSmallForItsShapeStaysAndSaysWhy()
    {
        using var map = new MapDriver();
        map.Map.State.Shape = "create_room";
        map.Map.State.ShapeOptions["create_room"] = PropertyMap.Empty.WithNumber("wall_thickness", 3);
        map.Press(Key.B);
        map.Drag(LevelView.Top, V(0, 0, 0), V(1, 0, 1));
        Assert.True(map.Map.Message.IsProblem);
        Assert.NotNull(map.Map.State.PendingBlock);
        Assert.Empty(map.Document.Objects());
        Assert.Empty(map.Session.History.Undo);

        // Its handles make it large enough, and then it is built.
        map.Drag(LevelView.Top, V(1, 0, 1), V(8, 0, 7));
        map.Drag(LevelView.Front, V(4, 1, 0), V(4, 7, 0));
        Assert.Null(map.Map.State.PendingBlock);
        Assert.Single(map.Selected());
        Assert.Single(map.Session.History.Undo);
    }

    // ---- selecting ----

    [Fact]
    public void ClickingSelectsAndClickingAgainTakesWhatIsUnderneath()
    {
        using var map = new MapDriver();
        map.Box("floor", V(-3, -0.25f, -3), V(3, 0, 3));
        map.Box("low", V(0, 0, 0), V(1, 1, 1));
        map.Box("high", V(0, 2, 0), V(1, 3, 1));

        map.Click(LevelView.Top, V(0, 0, 0.5f)); // On the shared line: the upper one is nearer.
        Assert.Equal(["high"], map.Selected());
        map.Click(LevelView.Top, V(0, 0, 0.5f));
        Assert.Equal(["low"], map.Selected());
        map.Click(LevelView.Top, V(0, 0, 0.5f));
        Assert.Equal(["floor"], map.Selected());
        map.Click(LevelView.Top, V(0, 0, 0.5f));
        Assert.Equal(["high"], map.Selected());

        map.Click(LevelView.Top, V(-2, 0, -2)); // Inside the floor only.
        Assert.Equal(["floor"], map.Selected());
        map.Click(LevelView.Top, V(0.4f, 0, 0.6f), Key.LeftShift);
        Assert.Equal(2, map.Selected().Length);
        map.Click(LevelView.Top, V(-2, 0, -2), Key.LeftShift);
        Assert.Single(map.Selected());
        map.Click(LevelView.Top, V(-3.5f, 0, 0));
        Assert.Empty(map.Selected());
        Assert.Equal(3, map.Session.History.Undo.Count); // Selecting is no edit.
    }

    [Fact]
    public void InThe3DViewTheNearestIsHit()
    {
        using var map = new MapDriver();
        map.Box("near", V(1, 0, 1), V(2, 1, 2));
        map.Box("far", V(-2, 0, -3), V(-1, 1, -2));
        map.Click(LevelView.Perspective, V(1.5f, 1, 1.5f));
        Assert.Equal(["near"], map.Selected());
        map.Click(LevelView.Perspective, V(-1.5f, 1, -2.2f));
        Assert.Equal(["far"], map.Selected());
    }

    [Fact]
    public void DraggingABoxToTheRightNeedsAllOfIt_ToTheLeftOnlyAPart()
    {
        using var map = new MapDriver();
        map.Box("a", V(0, 0, 0), V(1, 1, 1));
        map.Box("b", V(2, 0, 0), V(4, 1, 1));
        map.Drag(LevelView.Top, V(-0.5f, 0, -0.5f), V(3, 0, 1.5f));
        Assert.Equal(["a"], map.Selected());
        map.Drag(LevelView.Top, V(3, 0, 1.5f), V(-0.5f, 0, -0.5f));
        Assert.Equal(["a", "b"], map.Selected());
        map.Click(LevelView.Top, V(-2, 0, 0));
        map.Drag(LevelView.Top, V(1.5f, 0, -0.5f), V(4.5f, 0, 1.5f));
        map.Drag(LevelView.Top, V(-0.5f, 0, -0.5f), V(1.5f, 0, 1.5f), Key.LeftShift);
        Assert.Equal(["a", "b"], map.Selected().Order());
    }

    [Fact]
    public void AGroupIsSelectedAsAWhole_AndOnePartOfItWithAlt()
    {
        using var map = new MapDriver();
        map.Box("a", V(0, 0, 0), V(1, 1, 1));
        map.Box("b", V(2, 0, 0), V(3, 1, 1));
        map.Press(Key.LeftSuper, Key.A);
        map.Press(Key.LeftSuper, Key.G);
        var group = Assert.Single(map.Selected());
        map.Press(Key.Escape);
        map.Click(LevelView.Top, V(0, 0, 0.5f));
        Assert.Equal([group], map.Selected());
        map.Click(LevelView.Top, V(0, 0, 0.5f), Key.LeftAlt);
        Assert.Equal(["a"], map.Selected());

        map.Click(LevelView.Top, V(2, 0, 0.5f));
        map.Press(Key.LeftSuper, Key.LeftShift, Key.G);
        Assert.Equal(["a", "b"], map.Selected());
    }

    // ---- moving, copying, stretching, turning ----

    [Fact]
    public void ADragIsOneUndoStepAndSnapsToTheGrid()
    {
        using var map = new MapDriver();
        map.Box("a", V(0, 0, 0), V(1, 1, 1));
        var before = Level.State(map.Document);
        var undo = map.Session.History.Undo.Count;

        map.Drag(LevelView.Top, V(0, 0, 0.5f), V(2.1f, 0, 1.55f)); // By its line, without selecting it first.
        Near(V(2, 0, 1), map.Bounds("a").Min);
        Assert.Equal(undo + 1, map.Session.History.Undo.Count);
        Assert.Equal("move", map.Session.History.Undo[^1].Label);

        map.Press(Key.LeftSuper, Key.Z);
        Assert.Equal(before, Level.State(map.Document));

        map.Drag(LevelView.Top, V(0.5f, 0, 0.5f), V(1.53f, 0, 0.5f), Key.LeftControl); // Not snapped.
        Near(V(1.03f, 0, 0), map.Bounds("a").Min);
        map.Drag(LevelView.Top, V(1.5f, 0, 0.5f), V(2.55f, 0, 0.5f)); // Back onto the grid, and the other axis stays.
        Near(V(2, 0, 0), map.Bounds("a").Min);
    }

    [Fact]
    public void EscapeDuringADragPutsEverythingBack()
    {
        using var map = new MapDriver();
        map.Box("a", V(0, 0, 0), V(1, 1, 1));
        map.Press(Key.LeftSuper, Key.A);
        var before = Level.State(map.Document);
        map.Hold(map.On(LevelView.Top, V(0.5f, 0, 0.5f)), map.On(LevelView.Top, V(3, 0, 0.5f)));
        Assert.NotEqual(before, Level.State(map.Document));
        map.Press(Key.LeftSuper, Key.Z); // Has to wait for the end of the drag.
        map.Press(Key.Escape);
        Assert.Equal(before, Level.State(map.Document));
        Assert.Null(map.Session.History.Transaction);
        Assert.Single(map.Session.History.Undo);
        Assert.Equal(["a"], map.Selected());
        map.Input.Release(MouseButton.Left);
        map.Frame();
        Assert.Equal(before, Level.State(map.Document));
    }

    [Fact]
    public void ShiftMovesAlongOneAxisOnly()
    {
        using var map = new MapDriver();
        map.Box("a", V(0, 0, 0), V(1, 1, 1));
        map.Press(Key.LeftSuper, Key.A);
        map.Drag(LevelView.Top, V(0.5f, 0, 0.5f), V(2.5f, 0, 1.5f), Key.LeftShift);
        Near(V(2, 0, 0), map.Bounds("a").Min);
    }

    [Fact]
    public void AltDragLeavesACopy()
    {
        using var map = new MapDriver();
        map.Box("a", V(0, 0, 0), V(1, 1, 1));
        map.Press(Key.LeftSuper, Key.A);
        map.Drag(LevelView.Top, V(0.5f, 0, 0.5f), V(2.5f, 0, 0.5f), Key.LeftAlt);
        Assert.Equal(2, map.Document.Objects().Count);
        Near(V(0, 0, 0), map.Bounds("a").Min);
        var copy = Assert.Single(map.Selected());
        Assert.NotEqual("a", copy);
        Near(V(2, 0, 0), map.Bounds(copy).Min);
        map.Press(Key.LeftSuper, Key.Z);
        Assert.Single(map.Document.Objects());
    }

    [Fact]
    public void HandlesStretchInEveryFlatView()
    {
        using var map = new MapDriver();
        map.Box("a", V(0, 0, 0), V(2, 2, 2));
        map.Press(Key.LeftSuper, Key.A);
        map.Drag(LevelView.Top, V(2, 0, 2), V(3, 0, 2.5f)); // The lower right corner is east and south.
        Near(new LevelBounds(V(0, 0, 0), V(3, 2, 2.5f)), map.Bounds("a"));
        map.Drag(LevelView.Front, V(1.5f, 2, 0), V(1.5f, 2.75f, 0));
        Near(new LevelBounds(V(0, 0, 0), V(3, 2.75f, 2.5f)), map.Bounds("a"));
        map.Drag(LevelView.Left, V(0, 0, 0), V(0, 0.5f, 0.5f)); // Bottom left there is low and north.
        Near(new LevelBounds(V(0, 0.5f, 0.5f), V(3, 2.75f, 2.5f)), map.Bounds("a"));

        map.Drag(LevelView.Top, V(3, 0, 1.5f), V(-3, 0, 1.5f)); // Never through the other side.
        Near(new LevelBounds(V(0, 0.5f, 0.5f), V(0.25f, 2.75f, 2.5f)), map.Bounds("a"));
        Assert.Equal(5, map.Session.History.Undo.Count);
    }

    [Theory]
    [InlineData(LevelView.Top)]
    [InlineData(LevelView.Front)]
    [InlineData(LevelView.Left)]
    public void TheRoundHandleTurnsTheWayTheMouseGoes(LevelView view)
    {
        using var map = new MapDriver();
        map.Box("a", V(-1, -1, -1), V(1, 1, 1));
        map.Press(Key.LeftSuper, Key.A);
        var pane = map.Map.State.Panes[view.Id()].Position;
        var flat = map.Map.ViewOf(view.Id())!;
        var knob = pane + flat.Size * 0.5f - new Vector2(0, 40 + 24);
        var center = pane + flat.Size * 0.5f;

        // Clockwise on the screen, from the top almost to the right: 60 degrees after rounding to 15.
        var angle = 62 * MathF.PI / 180;
        map.Drag(knob, center + new Vector2(MathF.Sin(angle), -MathF.Cos(angle)) * 64);
        var corner = map.Document.Registry.TryGet<Pose>(Assert.Single(map.Document.FindByName("a")), out var pose)
            ? pose.DirectionToWorld(flat.Up).ToVector3()
            : default;
        var turned = new Vector2(Vector3.Dot(corner, flat.Right), Vector3.Dot(corner, flat.Up));
        Assert.Equal(60, MathF.Atan2(turned.X, turned.Y) * 180 / MathF.PI, 2);
        Assert.Equal("rotate", map.Session.History.Undo[^1].Label);
    }

    [Fact]
    public void TheGizmoMovesTurnsAndStretchesIn3D()
    {
        using var map = new MapDriver();
        map.Box("a", V(-1, 0, -1), V(1, 2, 1));
        map.Press(Key.LeftSuper, Key.A);
        var view = map.Map.ViewOf(LevelView.Perspective.Id())!;
        var length = view.MetresPerPoint(V(0, 1, 0)) * 84;

        map.MoveTo(LevelView.Perspective, V(0, 0, 0));
        map.Drag(LevelView.Perspective, V(0, 1 + length * 0.8f, 0), V(0, 1 + length * 0.8f + 1.1f, 0));
        Near(new LevelBounds(V(-1, 1, -1), V(1, 3, 1)), map.Bounds("a"));

        map.Map.State.Gizmo = MapGizmo.Resize; // The button in the menu Tools.
        map.Frame();
        var outside = map.Map.ViewOf(LevelView.Perspective.Id())!.MetresPerPoint(V(0, 2, 0)) * 14;
        map.Drag(LevelView.Perspective, V(1 + outside, 2, 0), V(2 + outside, 2, 0));
        Near(new LevelBounds(V(-1, 1, -1), V(2, 3, 1)), map.Bounds("a"));

        map.Map.State.Gizmo = MapGizmo.Rotate;
        map.Frame();
        var ring = map.Map.ViewOf(LevelView.Perspective.Id())!.MetresPerPoint(V(0.5f, 2, 0)) * 84;
        map.Drag(LevelView.Perspective, V(0.5f, 2, ring), V(0.5f + ring, 2, 0)); // A quarter turn around the upright axis.
        Near(new LevelBounds(V(-0.5f, 1, -1.5f), V(1.5f, 3, 1.5f)), map.Bounds("a"));
        Assert.Equal(["create_box", "move", "resize", "rotate"], map.Session.History.Undo.Select(step => step.Label));
    }

    [Fact]
    public void TheSelectionCanBeDraggedAlongTheGroundIn3D()
    {
        using var map = new MapDriver();
        map.Box("a", V(-3, 0, -3), V(0, 0.5f, 0));
        map.Press(Key.LeftSuper, Key.A);
        map.Drag(LevelView.Perspective, V(-0.2f, 0.5f, -0.2f), V(1.8f, 0.5f, 0.8f)); // Clear of the gizmo's arrows.
        Near(V(-1, 0, -2), map.Bounds("a").Min);
    }

    // ---- keyboard ----

    [Fact]
    public void ArrowKeysMoveOneGridStepTheWayTheyPoint()
    {
        using var map = new MapDriver();
        map.Box("a", V(0, 0, 0), V(1, 1, 1));
        map.Press(Key.LeftSuper, Key.A);
        map.MoveTo(LevelView.Top, V(-3, 0, -3));
        map.Press(Key.Right);
        map.Press(Key.Down);
        Near(V(0.25f, 0, 0.25f), map.Bounds("a").Min);
        map.Press(Key.RightBracket);
        Assert.Equal(0.5f, map.Session.Grid.Size);
        map.MoveTo(LevelView.Left, V(0, 3, 3));
        map.Press(Key.Up);
        map.Press(Key.Left);
        Near(V(0.25f, 0.5f, -0.25f), map.Bounds("a").Min);
        map.Press(Key.LeftBracket);
        map.Press(Key.LeftBracket);
        Assert.Equal(0.125f, map.Session.Grid.Size);
        Assert.Equal(5, map.Session.History.Undo.Count);
    }

    [Fact]
    public void KeysDoTheRest()
    {
        using var map = new MapDriver();
        map.Box("a", V(0, 0, 0), V(1, 1, 1));
        map.Press(Key.LeftSuper, Key.A);
        map.Press(Key.LeftSuper, Key.D);
        Assert.Equal(2, map.Document.Objects().Count);
        map.Press(Key.H);
        Assert.True(map.Document.IsHidden(map.Document.Objects()[1]));
        map.Press(Key.LeftSuper, Key.A);
        Assert.Equal(["a"], map.Selected()); // What is hidden is left alone.
        map.Press(Key.LeftAlt, Key.H);
        Assert.False(map.Document.IsHidden(map.Document.Objects()[1]));
        map.Press(Key.Backspace);
        Assert.Single(map.Document.Objects());
        map.Press(Key.Space);
        Assert.NotNull(map.Alone);
        Assert.Single(map.Map.State.Panes);
        map.Press(Key.Space);
        Assert.Equal(4, map.Map.State.Panes.Count);
        map.Press(Key.LeftShift, Key.Tab);
        Assert.False(map.Session.Grid.Snap);
        map.Press(Key.LeftSuper, Key.A);
        map.Press(Key.LeftShift, Key.D);
        Assert.Equal(2, map.Document.Objects().Count);
        map.Press(Key.X);
        Assert.Single(map.Document.Objects());
    }

    // ---- others ----

    [Fact]
    public void AnAgentWorksInTheSameLevelAtTheSameTime()
    {
        using var map = new MapDriver();
        var agent = map.Document.OpenSession("agent", LevelUserKind.Agent);
        map.Box("mine", V(0, 0, 0), V(1, 1, 1));
        map.Press(Key.LeftSuper, Key.A);
        map.Hold(map.On(LevelView.Top, V(0.5f, 0, 0.5f)), map.On(LevelView.Top, V(2.5f, 0, 0.5f)));
        map.Box("theirs", V(-3, 0, 0), V(-2, 1, 1), agent); // While the button is down.
        map.Input.Release(MouseButton.Left);
        map.Frame();
        Near(V(2, 0, 0), map.Bounds("mine").Min);
        map.Click(LevelView.Top, V(-3, 0, 0.5f));
        Assert.Equal(["theirs"], map.Selected());
        map.Press(Key.LeftSuper, Key.Z);
        Near(V(0, 0, 0), map.Bounds("mine").Min);
        Assert.Equal(2, map.Document.Objects().Count);

        // They delete it in the middle of my drag: the drag ends and says why.
        map.Click(LevelView.Top, V(0, 0, 0.5f));
        map.Hold(map.On(LevelView.Top, V(0.5f, 0, 0.5f)), map.On(LevelView.Top, V(1.5f, 0, 0.5f)));
        map.Host.Editor.ExecuteJson(agent, """{"op": "delete", "objects": ["mine"]}""");
        map.Input.MouseLocation += new Vector2(40, 0);
        map.Frame(2);
        Assert.Null(map.Session.History.Transaction);
        Assert.Equal(["theirs"], map.Document.Objects().Select(map.Document.NameOf));
        map.Input.Release(MouseButton.Left);
        map.Frame();
    }

    [Fact]
    public void ACommandThatOpensAnotherLevelIsFollowed()
    {
        using var map = new MapDriver();
        map.Box("a", V(0, 0, 0), V(1, 1, 1));
        map.Press(Key.LeftSuper, Key.A);
        var first = map.Document;
        map.Hold(map.On(LevelView.Top, V(0.5f, 0, 0.5f)), map.On(LevelView.Top, V(2.5f, 0, 0.5f)));
        var second = map.Host.Documents.Create();
        map.Host.Workspace.Documents.Add(second);
        map.Host.Workspace.Current = second;
        map.Frame();
        Assert.Same(second, map.Document);
        Assert.Empty(map.Map.Scene.Objects);
        Assert.Null(map.Map.State.SessionIn(first).History.Transaction);
        map.Input.Release(MouseButton.Left);
        map.Host.Workspace.Documents.Clear();
        map.Host.Workspace.Current = null;
        map.Frame();
        Assert.Single(map.Host.Workspace.Documents); // There is always a level to work on.
    }

    [Fact]
    public void AnEditorThatIsReplacedInTheMiddleOfADragLeavesNothingBehind()
    {
        using var map = new MapDriver();
        map.Box("a", V(0, 0, 0), V(1, 1, 1));
        map.Press(Key.LeftSuper, Key.A);
        map.Map.State.Shape = "create_room";
        map.Map.State.ShapeOptions["create_room"] = PropertyMap.Empty.WithNumber("wall_thickness", 3);
        map.Map.State.Tool = "block";
        map.Frame();
        map.Drag(LevelView.Top, V(-3, 0, -3), V(-2, 0, -2));
        var pending = map.Map.State.PendingBlock; // Too small, so it is not built.
        Assert.NotNull(pending);
        map.Host.Editor.Begin(map.Session, "move"); // As if a drag had been under way.

        var next = new MapController(map.Host.Workspace, map.Host.Editor, map.Host.Documents,
            map.Host.Packet.GetSingleton<Layer.Levels.Geometry.ISolidTriangulator>(), () => [new SelectTool(), new BlockTool()]);
        next.Update(map.Input, 0.01, map.Over, true);
        Assert.Equal("block", next.ActiveTool!.Id);
        Assert.Equal(pending, next.State.PendingBlock);
        Assert.Null(next.Session.History.Transaction);
        Assert.Equal(["a"], map.Selected());
    }

    // ---- tools of other modules ----

    [Fact]
    public void AToolThatIsAddedAndTakenAwayAgainLeavesTheSelectToolAndNoHalfDoneWork()
    {
        var tools = new List<IMapTool> { new SelectTool(), new BlockTool() };
        using var map = new MapDriver(tools: tools);
        map.Box("a", V(0, 0, 0), V(1, 1, 1));

        // It wants to be the first in the menu Tools and breaks when it has to stop.
        var guest = new GuestTool();
        tools.Add(guest);
        map.Map.State.Tool = "guest";
        map.Frame();
        Assert.Same(guest, map.Map.ActiveTool);
        Assert.Equal("guest", map.Map.Tools[0].Id);
        map.Host.Editor.Begin(map.Session, "half done");
        Assert.True(map.Map.IsDragging);

        tools.Remove(guest);
        tools.Add(new GuestTool("another"));
        map.Frame();
        Assert.Equal("select", map.Map.ActiveTool!.Id);
        Assert.Equal("select", map.Map.State.Tool);
        Assert.False(map.Map.IsDragging);
        Assert.Equal(("cannot stop", true), (map.Map.Message.Text, map.Map.Message.IsProblem));
        map.Click(LevelView.Top, V(0.5f, 0, 0));
        Assert.Equal(["a"], map.Selected());
    }

    [Theory]
    [InlineData("update")]
    [InlineData("draw")]
    [InlineData("hint")]
    public void AToolThatFailsEndsAndTheSelectToolTakesOver(string where)
    {
        var guest = new GuestTool();
        using var map = new MapDriver(tools: [new SelectTool(), guest]);
        map.Map.State.Tool = "guest";
        map.Frame();
        map.Host.Editor.Begin(map.Session, "half done");

        guest.FailsIn = where;
        map.Frame();
        map.Map.Draw(null!); // This tool draws nothing, so it needs nothing to draw with.
        _ = map.Map.Hint;
        Assert.Equal(("The tool \"guest\" failed: broken", true), (map.Map.Message.Text, map.Map.Message.IsProblem));
        Assert.False(map.Map.IsDragging);

        map.Frame();
        Assert.Equal("select", map.Map.ActiveTool!.Id);
    }

    private sealed class GuestTool(string id = "guest") : IMapTool
    {
        public string? FailsIn { get; set; }

        public string Id => id;

        public string Title => "Guest";

        public Key Shortcut => Key.K;

        public int Order => -1;

        public string Hint(IMapContext context)
        {
            Fail("hint");
            return "";
        }

        public void Update(IMapContext context, Fluint.Layer.Editor.Tools.InputFrame input)
        {
            Fail("update");
        }

        public void Draw(IMapContext context, IMapPainter painter)
        {
            Fail("draw");
        }

        private void Fail(string here)
        {
            if (here == FailsIn)
            {
                throw new InvalidOperationException("broken");
            }
        }

        public void Cancel(IMapContext context)
        {
            throw new InvalidOperationException("cannot stop");
        }
    }
}
