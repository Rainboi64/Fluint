using System.Linq;
using Fluint.Editor.Base.Gizmos;
using Fluint.Editor.Base.Tools;
using Fluint.Graphics.Base.Geometry;
using Fluint.Implementation.Geometry.Tests.Support;
using Fluint.Layer.Editor;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;
using Xunit;

namespace Fluint.Implementation.Geometry.Tests;

/// <summary>
///     The real tools, wired together the way a viewport wires them, driven by scripted input. Each test is one
///     of the bugs from the audit, replayed frame by frame.
/// </summary>
public class ToolIntegrationTests
{
    private sealed class Editor
    {
        public readonly TestModules Modules = new();
        public readonly FakeViewport Viewport;
        public readonly SelectTool Select;
        public readonly EditTool Edit;
        public readonly PointerTool Pointer = new();
        public readonly ToolManager Manager;
        public readonly HalfEdgeMesh Near = Shapes.Quad(z: 0f);
        public readonly HalfEdgeMesh Far = Shapes.Quad(z: -5f);

        public Editor()
        {
            Viewport = new FakeViewport(Modules.CreateBindings())
            {
                // The panel is not in the corner of the window, as in the real editor.
                Location = new Vector2i(300, 200)
            };

            // Registered far first: "first in the list" and "nearest" are different meshes.
            Modules.Geometry.Register(Far);
            Modules.Geometry.Register(Near);

            Select = new SelectTool(Modules.Packet);
            Edit = new EditTool(Modules.Packet);

            ITool[] tools =
            [
                Select, Edit, Pointer,
                new ShortcutTool(Modules.Packet), new TransformTool(Modules.Packet), new CameraTool(Modules.Packet)
            ];

            Manager = Viewport.StartTools(tools, Select);
        }

        public ScriptedInput Input => Viewport.Input;
        public IGeometrySystem Geometry => Modules.Geometry;

        public void Tap(params Key[] keys)
        {
            Input.Press(keys);
            Viewport.Step();
            Input.Release(keys);
            Viewport.Step();
        }

        public void Click(MouseButton button = MouseButton.Left)
        {
            Input.Press(button);
            Viewport.Step();
            Input.Release(button);
            Viewport.Step();
        }

        public void ClickAt(Vector3 world)
        {
            Viewport.PointAt(world);
            Click();
        }
    }

    private static readonly Vector3 NearCenter = new(0.2f, 0.1f, 0f);
    private static readonly Vector3 EmptySpace = new(30f, 0f, 0f);

    // ── Level versus edge ────────────────────────────────────────────────

    [Fact]
    public void HoldingA_TogglesSelectAllOnce_NotEveryFrame()
    {
        var editor = new Editor();

        editor.Input.Press(Key.A);
        editor.Viewport.Step(7); // an odd number of frames: per-frame toggling would end deselected...
        Assert.All(editor.Geometry.Meshes, mesh => Assert.True(mesh.Selected));

        editor.Viewport.Step(); // ...and an even number would end selected by luck, so check both
        Assert.All(editor.Geometry.Meshes, mesh => Assert.True(mesh.Selected));
    }

    [Fact]
    public void HoldingADigit_DuringATransform_TypesItOnce()
    {
        var editor = new Editor();
        editor.ClickAt(NearCenter);
        editor.Tap(Key.G);

        editor.Input.Press(Key.D2);
        editor.Viewport.Step(10);

        Assert.Equal("2", TransformTool.CurrentSession(editor.Viewport).NumericInput);
    }

    [Fact]
    public void HoldingK_WhileFlying_FlipsTheProjectionOnce()
    {
        var editor = new Editor();
        var before = editor.Viewport.Camera.ProjectionMode;

        editor.Input.Press(Key.Space);
        editor.Viewport.Step(2);
        editor.Input.Press(Key.K);
        editor.Viewport.Step(6);

        Assert.NotEqual(before, editor.Viewport.Camera.ProjectionMode);
    }

    // ── Undo: Ctrl held + Z pressed ──────────────────────────────────────

    [Fact]
    public void ControlThenZ_UndoesOnce()
    {
        var editor = new Editor();

        editor.Input.Press(Key.LeftControl);
        editor.Viewport.Step(3);
        editor.Input.Press(Key.Z);
        editor.Viewport.Step(5);

        Assert.Equal(1, editor.Modules.Undo.Undos);
        Assert.Equal(0, editor.Modules.Undo.Redos);
    }

    [Fact]
    public void ReleasingControlWhileZIsHeld_DoesNotUndo()
    {
        var editor = new Editor();

        editor.Input.Press(Key.Z);
        editor.Viewport.Step();
        editor.Input.Press(Key.LeftControl);
        editor.Viewport.Step();
        editor.Input.Release(Key.LeftControl); // the old trigger
        editor.Viewport.Step(2);

        Assert.Equal(0, editor.Modules.Undo.Undos);
    }

    [Fact]
    public void ControlShiftZ_RedoesAndDoesNotUndo()
    {
        var editor = new Editor();

        editor.Input.Press(Key.LeftControl, Key.LeftShift);
        editor.Viewport.Step();
        editor.Input.Press(Key.Z);
        editor.Viewport.Step(3);

        Assert.Equal(1, editor.Modules.Undo.Redos);
        Assert.Equal(0, editor.Modules.Undo.Undos);
    }

    // ── One click, one meaning ───────────────────────────────────────────

    [Fact]
    public void Click_SelectsTheNearestMesh_UnderACursorInAnOffsetPanel()
    {
        var editor = new Editor();

        editor.ClickAt(NearCenter);

        Assert.True(editor.Near.Selected);
        Assert.False(editor.Far.Selected);
        Assert.Same(editor.Near, editor.Geometry.ActiveMesh);
    }

    [Fact]
    public void ClickOnEmptySpace_Deselects_AndDoesNotThrow()
    {
        var editor = new Editor();
        editor.ClickAt(NearCenter);

        editor.ClickAt(EmptySpace);

        Assert.False(editor.Near.Selected);
    }

    [Fact]
    public void ClickInEditMode_WithNothingUnderIt_DoesNotThrow()
    {
        // The null-reference from the audit: a plain click in Edit mode.
        var editor = new Editor();
        editor.Tap(Key.Tab);
        Assert.Equal(EditorMode.Edit, editor.Modules.Modes.Mode);

        var mesh = editor.Geometry.ActiveMesh;

        editor.ClickAt(EmptySpace);
        Assert.DoesNotContain(mesh.Vertices, v => v.Selected);

        editor.ClickAt(mesh.Vertices[2].Position);
        Assert.True(mesh.Vertices[2].Selected);
    }

    [Fact]
    public void TheClickThatConfirmsAMove_DoesNotAlsoChangeTheSelection()
    {
        var editor = new Editor();
        editor.ClickAt(NearCenter);
        editor.Tap(Key.G);
        Assert.NotNull(TransformTool.CurrentSession(editor.Viewport));

        // Confirm with the cursor over empty space. If the select tool also saw this click (on the press or
        // on the release), it would deselect the mesh.
        editor.ClickAt(EmptySpace);
        editor.Viewport.Step(2);

        Assert.Null(editor.Manager.Modal);
        Assert.True(editor.Near.Selected);
        Assert.Equal(1, editor.Modules.Undo.Pushes);
    }

    [Fact]
    public void RightClick_CancelsAMove_AndPutsTheVerticesBack()
    {
        var editor = new Editor();
        editor.ClickAt(NearCenter);
        var before = editor.Near.Vertices.Select(v => v.Position).ToArray();

        editor.Tap(Key.G);
        editor.Input.MouseLocation += new Vector2(120, 40);
        editor.Viewport.Step(2);
        Assert.NotEqual(before, editor.Near.Vertices.Select(v => v.Position).ToArray());

        editor.Click(MouseButton.Right);

        Assert.Null(editor.Manager.Modal);
        Assert.Equal(before, editor.Near.Vertices.Select(v => v.Position).ToArray());
        Assert.Equal(0, editor.Modules.Undo.Pushes);
    }

    [Fact]
    public void PressOnAGizmoHandle_DragsTheGizmo_AndDoesNotReachTheSelectTool()
    {
        var editor = new Editor();
        var gizmo = new TransformGizmo(editor.Geometry, editor.Modules.Undo);
        editor.Manager.AddGizmo(gizmo);

        // Both meshes are selected, so the handles sit between them: on screen that is the middle of Near.
        // If the press leaked through to the select tool, it would be a plain click on Near and deselect Far.
        editor.Geometry.SelectMesh(editor.Near);
        editor.Geometry.SelectMesh(editor.Far, additive: true);
        var before = editor.Near.Vertices[0].Position;

        editor.Viewport.PointAt(new Vector3(0f, 0f, -2.5f));
        editor.Input.Press(MouseButton.Left);
        editor.Viewport.Step();
        editor.Input.MouseLocation += new Vector2(60, 0);
        editor.Viewport.Step(2);
        editor.Input.Release(MouseButton.Left);
        editor.Viewport.Step(2);

        Assert.NotEqual(before, editor.Near.Vertices[0].Position); // the gizmo moved the selection
        Assert.Equal(1, editor.Modules.Undo.Pushes);              // and recorded one undo step
        Assert.True(editor.Near.Selected);                         // the selection is untouched
        Assert.True(editor.Far.Selected);
    }

    [Fact]
    public void EditTool_DoesNothing_WhileAnotherToolIsActive()
    {
        var editor = new Editor();
        editor.Tap(Key.Tab);
        var mesh = editor.Geometry.ActiveMesh;
        var before = mesh.Vertices.Select(v => v.Position).ToArray();

        // Press on a vertex and drag: with the select tool active this selects, and nothing moves.
        editor.Viewport.PointAt(mesh.Vertices[2].Position);
        editor.Input.Press(MouseButton.Left);
        editor.Viewport.Step();
        editor.Input.MouseLocation += new Vector2(80, 60);
        editor.Viewport.Step(3);
        editor.Input.Release(MouseButton.Left);
        editor.Viewport.Step();

        Assert.Equal(before, mesh.Vertices.Select(v => v.Position).ToArray());
        Assert.True(mesh.Vertices[2].Selected);
        Assert.Empty(editor.Modules.Gizmos.Gizmos);
    }

    // ── Camera navigation beneath the tools ──────────────────────────────

    [Fact]
    public void SpaceThenS_FliesBackward_AndDoesNotStartAScale()
    {
        var editor = new Editor();
        editor.ClickAt(NearCenter); // something is selected, so a Scale could start
        var camera = editor.Viewport.Camera;
        var before = camera.Position;

        editor.Input.Press(Key.Space);
        editor.Viewport.Step(2);
        editor.Input.Press(Key.S);
        editor.Viewport.Step(10);

        Assert.Null(TransformTool.CurrentSession(editor.Viewport));
        Assert.True(Vector3.Dot(camera.Position - before, camera.Front) < -0.5f); // moved backward

        editor.Input.Release(Key.Space); // S is still down, but it has no new edge
        editor.Viewport.Step(3);

        Assert.Null(editor.Manager.Modal);
        var afterRelease = camera.Position;
        editor.Viewport.Step(3);
        Assert.Equal(afterRelease, camera.Position); // and the camera has stopped
    }

    [Fact]
    public void SAlone_StartsAScale_WhenSomethingIsSelected()
    {
        var editor = new Editor();
        editor.ClickAt(NearCenter);

        editor.Tap(Key.S);

        Assert.NotNull(TransformTool.CurrentSession(editor.Viewport));
    }

    [Fact]
    public void SAlone_StartsNothing_WhenNothingIsSelected()
    {
        var editor = new Editor();

        editor.Tap(Key.S);

        Assert.Null(editor.Manager.Modal);
    }

    [Fact]
    public void ControlS_IsNotAScale()
    {
        var editor = new Editor();
        editor.ClickAt(NearCenter);

        editor.Input.Press(Key.LeftControl);
        editor.Viewport.Step();
        editor.Input.Press(Key.S);
        editor.Viewport.Step(3);

        Assert.Null(editor.Manager.Modal);
    }

    [Fact]
    public void WhileFlying_ClicksSteerTheCamera_AndDoNotSelect()
    {
        var editor = new Editor();

        editor.Input.Press(Key.Space);
        editor.Viewport.Step(2);
        editor.ClickAt(NearCenter);

        Assert.False(editor.Near.Selected);
    }

    // ── Tool lifecycle ───────────────────────────────────────────────────

    [Fact]
    public void ActivatingTheEditTool_EntersEditMode_AndLeavingItCleansUp()
    {
        var editor = new Editor();
        editor.ClickAt(NearCenter);

        editor.Manager.Activate(editor.Edit);

        Assert.Equal(EditorMode.Edit, editor.Modules.Modes.Mode);
        Assert.Same(editor.Near, editor.Geometry.ActiveMesh);

        // Click a vertex: it is selected and gets a marker gizmo.
        editor.ClickAt(editor.Near.Vertices[2].Position);
        Assert.True(editor.Near.Vertices[2].Selected);
        Assert.Single(editor.Modules.Gizmos.Gizmos);

        editor.Manager.Activate(editor.Select);

        Assert.Empty(editor.Modules.Gizmos.Gizmos); // Deactivate removed what the tool had added
    }

    [Fact]
    public void EditTool_DragsTheSelectedVertex_AcrossTheGroundPlane()
    {
        var editor = new Editor();

        // Look down at the ground so the cursor's ray meets it.
        editor.Viewport.Camera.Position = new Vector3(0f, 10f, 0.01f);
        editor.Viewport.Camera.Pitch = -89f;

        var ground = new HalfEdgeMesh();
        var a = ground.AddVertex(new Vector3(-1f, 0f, -1f));
        var b = ground.AddVertex(new Vector3(1f, 0f, -1f));
        var c = ground.AddVertex(new Vector3(1f, 0f, 1f));
        ground.AddFace(a, b, c);
        editor.Geometry.Register(ground);
        editor.Geometry.SelectMesh(ground);
        editor.Manager.Activate(editor.Edit);

        editor.Viewport.PointAt(c.Position);
        editor.Input.Press(MouseButton.Left);
        editor.Viewport.Step();
        editor.Viewport.PointAt(new Vector3(3f, 0f, 2f));
        editor.Viewport.Step(2);
        editor.Input.Release(MouseButton.Left);
        editor.Viewport.Step();

        Assert.Equal(3f, c.Position.X, 2);
        Assert.Equal(2f, c.Position.Z, 2);
        Assert.Equal(new Vector3(-1f, 0f, -1f), a.Position); // unselected vertices stay put
    }

    [Fact]
    public void EachViewport_HasItsOwnActiveTool_AndItsOwnToolState()
    {
        var editor = new Editor();
        var second = new FakeViewport(editor.Modules.CreateBindings());
        var secondManager = second.StartTools(editor.Manager.Tools.Concat<ITool>([new CameraTool(editor.Modules.Packet)]),
            editor.Pointer);

        editor.Tap(Key.B); // arm a box-select in the first viewport only

        Assert.Same(editor.Select, editor.Manager.ActiveTool);
        Assert.Same(editor.Pointer, secondManager.ActiveTool);

        // The same SelectTool instance, activated in the second viewport, starts clean there.
        secondManager.Activate(editor.Select);
        second.PointAt(NearCenter);
        second.Input.Press(MouseButton.Left);
        second.Step();

        Assert.True(editor.Near.Selected); // a plain click selected; it was not swallowed by the other viewport's box
    }

    [Fact]
    public void BoxSelect_UsesTheDraggedRectangle_InViewportPixels()
    {
        var editor = new Editor();
        editor.Tap(Key.Tab);
        var mesh = editor.Geometry.ActiveMesh;
        editor.Tap(Key.B);

        // Drag a box around the two right-hand corners (x = +1) only.
        var top = mesh.Vertices.Single(v => v.Position.X > 0 && v.Position.Y > 0);
        var bottom = mesh.Vertices.Single(v => v.Position.X > 0 && v.Position.Y < 0);
        editor.Viewport.PointAt(top.Position + new Vector3(-0.5f, 0.5f, 0f));
        editor.Input.Press(MouseButton.Left);
        editor.Viewport.Step();
        editor.Viewport.PointAt(bottom.Position + new Vector3(0.5f, -0.5f, 0f));
        editor.Viewport.Step();
        editor.Input.Release(MouseButton.Left);
        editor.Viewport.Step();

        Assert.Equal([top, bottom], mesh.Vertices.Where(v => v.Selected).OrderByDescending(v => v.Position.Y));
    }

    [Fact]
    public void BoxSelect_InEdgeMode_HandlesBorderEdges()
    {
        // Every edge of a lone quad is a border edge with no twin; the old code dereferenced the twin.
        var editor = new Editor();
        editor.Tap(Key.Tab);
        editor.Geometry.SelectionMode = SelectionMode.Edge;
        var mesh = editor.Geometry.ActiveMesh;
        editor.Tap(Key.B);

        editor.Viewport.PointAt(new Vector3(-3f, 3f, mesh.Vertices[0].Position.Z));
        editor.Input.Press(MouseButton.Left);
        editor.Viewport.Step();
        editor.Viewport.PointAt(new Vector3(3f, -3f, mesh.Vertices[0].Position.Z));
        editor.Viewport.Step();
        editor.Input.Release(MouseButton.Left);
        editor.Viewport.Step();

        Assert.All(mesh.Edges, edge => Assert.True(edge.Selected));
    }
}
