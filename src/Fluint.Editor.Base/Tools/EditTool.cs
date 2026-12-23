using System.Collections.Generic;
using System.Linq;
using Fluint.Editor.Base.Viewport;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Editor;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Editor.Gizmos;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Editor.Viewport;
using Fluint.Layer.Graphics;
using Fluint.Layer.Graphics.Geometry;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;
using Fluint.Layer.StateManagement;

namespace Fluint.Editor.Base.Tools;

/// <summary>
///     Click a vertex, edge or face of the active mesh to select it (Shift toggles), then drag to slide the
///     selection across the ground plane. Works in Edit mode only; activating the tool enters Edit mode.
/// </summary>
[Tool("Edit Tool", "./assets/tools/edit_tool_48px.png")]
public class EditTool : ITool
{
    // Per-viewport: a drag is something one viewport is in the middle of.
    private sealed class EditToolState : IState
    {
        public bool    IsDragging;
        public Vector3 DragStart;
    }

    private readonly IGeometrySystem    _system;
    private readonly IEditorModeManager _modeManager;
    private readonly IGizmoProvider     _gizmoProvider;
    private readonly ILogger            _logger;
    private readonly ModulePacket       _packet;

    // These markers show the selection, and the selection and the gizmo provider are shared by every
    // viewport, so the list is shared too. It is not per-viewport state.
    private readonly List<IGizmo> _ownedGizmos = [];

    public EditTool(ModulePacket packet)
    {
        _packet        = packet;
        _system        = packet.GetSingleton<IGeometrySystem>();
        _modeManager   = packet.GetSingleton<IEditorModeManager>();
        _gizmoProvider = packet.GetSingleton<IGizmoProvider>();
        _logger        = packet.GetSingleton<ILogger>();
    }

    public void Activate(IViewportContext context)
    {
        context.AddState(new EditToolState());

        if (!EditorModeTransitions.EnterEdit(_modeManager, _system))
        {
            _logger.Information("[EditTool] There is no mesh to edit yet");
        }
    }

    public void Deactivate(IViewportContext context)
    {
        context.RemoveState<EditToolState>();
        ClearGizmos();
    }

    public void Tick(IViewportContext context, InputFrame input)
    {
        var state = context.GetState<EditToolState>();
        var mesh  = _system.ActiveMesh;

        if (_modeManager.Mode != EditorMode.Edit || mesh is null)
        {
            state.IsDragging = false;
            ClearGizmos();
            return;
        }

        var ray = ViewportPicking.RayThrough(context, input.Pointer);

        if (input.IsMouseButtonJustPressed(MouseButton.Left))
        {
            TrySelect(mesh, ray, input.Raw.IsKeyHeld(Key.LeftShift));
            state.IsDragging = TryGetGroundPoint(ray, out state.DragStart);
            input.ConsumeMouse();
        }
        else if (state.IsDragging && input.IsMouseButtonHeld(MouseButton.Left))
        {
            if (TryGetGroundPoint(ray, out var current))
            {
                MoveSelected(mesh, current - state.DragStart);
                state.DragStart = current;
            }

            input.ConsumeMouse();
        }
        else
        {
            // Released, or the mouse was taken by something higher in the chain.
            state.IsDragging = false;
        }

        RebuildGizmos(mesh);
    }

    private void TrySelect(IGeometryMesh mesh, Ray ray, bool additive)
    {
        if (!additive)
            _system.DeselectAll();

        switch (_system.SelectionMode)
        {
            case SelectionMode.Vertex when _system.Pick(ray, mesh, out IVertex v):
                if (v.Selected) v.Selected = false;
                else _system.Select(mesh, v, additive: true);
                break;
            case SelectionMode.Edge when _system.Pick(ray, mesh, out IEdge edge):
                if (edge.Selected) edge.Selected = false;
                else _system.Select(mesh, edge, additive: true);
                break;
            case SelectionMode.Face when _system.Pick(ray, mesh, out IFace face):
                if (face.Selected) face.Selected = false;
                else _system.Select(mesh, face, additive: true);
                break;
        }
    }

    private void MoveSelected(IGeometryMesh mesh, Vector3 delta)
    {
        if (delta == Vector3.Zero) return;

        var movedVertices = new HashSet<IVertex>();

        switch (_system.SelectionMode)
        {
            case SelectionMode.Vertex:
                foreach (var v in mesh.Vertices.Where(v => v.Selected))
                    movedVertices.Add(v);
                break;

            case SelectionMode.Edge:
                foreach (var edge in mesh.Edges.Where(e => e.Selected && e.HalfEdge?.Next is not null))
                {
                    movedVertices.Add(edge.HalfEdge.Origin);
                    movedVertices.Add(edge.HalfEdge.Next.Origin);
                }
                break;

            case SelectionMode.Face:
                foreach (var face in mesh.Faces.Where(f => f.Selected))
                    foreach (var fv in mesh.GetFaceVertices(face))
                        movedVertices.Add(fv);
                break;
        }

        foreach (var v in movedVertices)
            v.Position += delta;

        _system.InvalidateGeometry();
    }

    private void ClearGizmos()
    {
        foreach (var g in _ownedGizmos)
            _gizmoProvider.Gizmos.Remove(g);
        _ownedGizmos.Clear();
    }

    private void RebuildGizmos(IGeometryMesh mesh)
    {
        ClearGizmos();

        foreach (var v in mesh.Vertices.Where(v => v.Selected))
        {
            AddMarker(v.Position, Color.Orange);
        }

        foreach (var f in mesh.Faces.Where(f => f.Selected))
        {
            var faceVerts = mesh.GetFaceVertices(f).ToList();
            var centroid = faceVerts.Aggregate(Vector3.Zero, (acc, v) => acc + v.Position) / faceVerts.Count;
            AddMarker(centroid, Color.CornflowerBlue);
        }
    }

    private void AddMarker(Vector3 position, Color color)
    {
        var cube = _packet.CreateScoped<IGizmoCube>();
        cube.Box = new OrientedBoundingBox(position - Vector3.One * 0.05f, position + Vector3.One * 0.05f);
        cube.Color = color;
        _gizmoProvider.Gizmos.Add(cube);
        _ownedGizmos.Add(cube);
    }

    private static bool TryGetGroundPoint(Ray ray, out Vector3 point)
    {
        var plane = new Plane(Vector3.Zero, Vector3.Up);
        return ray.Intersects(ref plane, out point);
    }
}
