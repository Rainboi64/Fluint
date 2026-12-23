using System;
using Fluint.Editor.Base.Viewport;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Editor;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Editor.Viewport;
using Fluint.Layer.Graphics.Geometry;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;
using Fluint.Layer.StateManagement;

namespace Fluint.Editor.Base.Tools;

/// <summary>
///     Click to select (Shift adds), A toggles select-all, B then a left drag box-selects. In Object mode it
///     selects meshes; in Edit mode it selects vertices, edges or faces of the active mesh.
/// </summary>
[Tool("Select Tool", "./assets/tools/select_tool_48px.png")]
public class SelectTool : ITool
{
    // What this tool remembers between frames belongs to the viewport it is working in, not to the tool:
    // there is one SelectTool for the whole editor, but each viewport can be halfway through its own box.
    private sealed class SelectToolState : IState
    {
        public bool    BoxSelectArmed;     // B was pressed; waiting for the drag
        public bool    BoxSelectDragging;  // the left button went down; BoxSelectStart is valid
        public Vector2 BoxSelectStart;     // viewport-local pixels
    }

    private readonly IGeometrySystem    _system;
    private readonly IEditorModeManager _modeManager;
    private readonly ILogger            _logger;

    public SelectTool(ModulePacket packet)
    {
        _system      = packet.GetSingleton<IGeometrySystem>();
        _modeManager = packet.GetSingleton<IEditorModeManager>();
        _logger      = packet.GetSingleton<ILogger>();
    }

    public void Activate(IViewportContext context)
    {
        context.AddState(new SelectToolState());
    }

    public void Deactivate(IViewportContext context)
    {
        // Dropping the state abandons a box-select that was in progress.
        context.RemoveState<SelectToolState>();
    }

    public void Tick(IViewportContext ctx, InputFrame input)
    {
        var state = ctx.GetState<SelectToolState>();

        if (state.BoxSelectArmed)
        {
            TickBoxSelect(ctx, input, state);
            return;
        }

        if (input.IsShortcutJustPressed(Key.A))
        {
            ToggleSelectAll();
            input.ConsumeKeyboard();
            _logger.Debug("[SelectTool] Toggle-select-all in mode={0}", _modeManager.Mode);
            return;
        }

        if (input.IsShortcutJustPressed(Key.B))
        {
            state.BoxSelectArmed = true;
            input.ConsumeKeyboard();
            _logger.Debug("[SelectTool] Box-select armed");
            return;
        }

        // A click selects on the press. A press that something higher in the chain consumed (a gizmo handle,
        // the click that confirms a move) never reaches this line, so it can never also change the selection.
        if (!input.IsMouseButtonJustPressed(MouseButton.Left)) return;

        // Shift is the modifier of a mouse action, so it is read raw: it must work on the click that gives
        // the viewport focus, before the keyboard is "available".
        var additive = input.Raw.IsKeyHeld(Key.LeftShift);
        var ray      = ViewportPicking.RayThrough(ctx, input.Pointer);

        if (_modeManager.Mode == EditorMode.Object)
            HandleObjectPick(ray, additive);
        else
            HandleEditPick(ray, additive);

        input.ConsumeMouse();
    }

    private void TickBoxSelect(IViewportContext ctx, InputFrame input, SelectToolState state)
    {
        if (input.IsShortcutJustPressed(Key.Escape) || input.IsMouseButtonJustPressed(MouseButton.Right))
        {
            state.BoxSelectArmed = state.BoxSelectDragging = false;
            input.ConsumeAll();
            _logger.Debug("[SelectTool] Box-select cancelled");
        }
        else if (input.IsMouseButtonJustPressed(MouseButton.Left))
        {
            state.BoxSelectDragging = true;
            state.BoxSelectStart    = input.Pointer;
            input.ConsumeMouse();
        }
        else if (state.BoxSelectDragging && input.IsMouseButtonJustReleased(MouseButton.Left))
        {
            ExecuteBoxSelect(ctx, state.BoxSelectStart, input.Pointer);
            _logger.Debug("[SelectTool] Box-select confirmed: {0} → {1}", state.BoxSelectStart, input.Pointer);
            state.BoxSelectArmed = state.BoxSelectDragging = false;
            input.ConsumeMouse();
        }
        else if (state.BoxSelectDragging && !input.Raw.IsMouseButtonHeld(MouseButton.Left))
        {
            // The release never reached this tool (something else took the mouse); do not stay stuck.
            state.BoxSelectArmed = state.BoxSelectDragging = false;
        }
    }

    private void HandleObjectPick(Ray ray, bool additive)
    {
        if (_system.PickMesh(ray, out var mesh))
        {
            _system.SelectMesh(mesh, additive);
            _logger.Information("[SelectTool] Mesh selected (additive={0})", additive);
        }
        else if (!additive)
        {
            _system.DeselectAllMeshes();
            _logger.Debug("[SelectTool] Deselected all meshes");
        }
    }

    private void HandleEditPick(Ray ray, bool additive)
    {
        var mode = _system.SelectionMode;
        var mesh = _system.ActiveMesh;

        if (mode == SelectionMode.Vertex && _system.Pick(ray, mesh, out IVertex v))
        {
            _system.Select(mesh, v, additive);
            _logger.Debug("[SelectTool] Vertex selected (additive={0})", additive);
        }
        else if (mode == SelectionMode.Edge && _system.Pick(ray, mesh, out IEdge edge))
        {
            _system.Select(mesh, edge, additive);
            _logger.Debug("[SelectTool] Edge selected (additive={0})", additive);
        }
        else if (mode == SelectionMode.Face && _system.Pick(ray, mesh, out IFace face))
        {
            _system.Select(mesh, face, additive);
            _logger.Debug("[SelectTool] Face selected (additive={0})", additive);
        }
        else if (!additive)
        {
            _system.DeselectAll();
            _logger.Debug("[SelectTool] Deselected all sub-elements");
        }
    }

    private void ToggleSelectAll()
    {
        if (_modeManager.Mode == EditorMode.Object)
        {
            bool any = false;
            foreach (var m in _system.Meshes) if (m.Selected) { any = true; break; }
            if (any) _system.DeselectAllMeshes();
            else     foreach (var m in _system.Meshes) _system.SelectMesh(m, additive: true);
        }
        else
        {
            bool any = false;
            foreach (var m in _system.Meshes)
            {
                foreach (var vx in m.Vertices) if (vx.Selected) { any = true; break; }
                foreach (var e  in m.Edges)    if (e.Selected)  { any = true; break; }
                foreach (var f  in m.Faces)    if (f.Selected)  { any = true; break; }
                if (any) break;
            }
            if (any) _system.DeselectAll();
            else     _system.SelectAll();
        }
    }

    // Both corners and every projected point are in viewport-local pixels (see ViewportPicking).
    private void ExecuteBoxSelect(IViewportContext ctx, Vector2 start, Vector2 end)
    {
        var rMin = new Vector2(MathF.Min(start.X, end.X), MathF.Min(start.Y, end.Y));
        var rMax = new Vector2(MathF.Max(start.X, end.X), MathF.Max(start.Y, end.Y));

        bool Inside(Vector3 world)
        {
            var s = ViewportPicking.WorldToPointer(ctx, world);
            return s.X >= rMin.X && s.X <= rMax.X && s.Y >= rMin.Y && s.Y <= rMax.Y;
        }

        if (_modeManager.Mode == EditorMode.Object)
        {
            foreach (var mesh in _system.Meshes)
            {
                if (mesh.Vertices.Count > 0 && Inside(Centroid(mesh.Vertices)))
                    _system.SelectMesh(mesh, additive: true);
            }
            return;
        }

        var active = _system.ActiveMesh;
        if (active is null) return;

        switch (_system.SelectionMode)
        {
            case SelectionMode.Vertex:
                foreach (var v in active.Vertices)
                    if (Inside(v.Position)) _system.Select(active, v, additive: true);
                break;

            case SelectionMode.Edge:
                foreach (var edge in active.Edges)
                {
                    // The far end of an edge is the next half-edge's origin. The twin is null on the border of
                    // a mesh, so it cannot be used to find it.
                    if (edge.HalfEdge?.Next is null) continue;
                    var mid = (edge.HalfEdge.Origin.Position + edge.HalfEdge.Next.Origin.Position) * 0.5f;
                    if (Inside(mid)) _system.Select(active, edge, additive: true);
                }
                break;

            default:
                foreach (var face in active.Faces)
                    if (Inside(Centroid(active.GetFaceVertices(face)))) _system.Select(active, face, additive: true);
                break;
        }
    }

    private static Vector3 Centroid(System.Collections.Generic.IEnumerable<IVertex> vertices)
    {
        var sum = Vector3.Zero;
        int n   = 0;
        foreach (var v in vertices) { sum += v.Position; n++; }
        return n > 0 ? sum / n : Vector3.Zero;
    }
}
