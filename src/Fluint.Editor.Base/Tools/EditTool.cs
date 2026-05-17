using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Editor.Gizmos;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Editor.Viewport;
using Fluint.Layer.Graphics;
using Fluint.Layer.Graphics.Geometry;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Base.Tools;

[Tool("Edit Tool", "./assets/tools/edit_tool_48px.png")]
public class EditTool : ITool
{
    private readonly IGeometrySystem _system;
    private readonly IGizmoProvider _gizmoProvider;
    private readonly ModulePacket _packet;

    private Vector3 _dragStart;
    private bool _isDragging;
    private readonly List<IGizmo> _ownedGizmos = new();

    public EditTool(ModulePacket packet)
    {
        _packet = packet;
        _system = packet.GetSingleton<IGeometrySystem>();
        _gizmoProvider = packet.GetSingleton<IGizmoProvider>();
    }

    public void Begin(IViewportContext context)
    {
        context.OnTick += OnTick;
    }

    private void OnTick(object sender, TickEventArgs e)
    {
        if (sender is not IViewportContext { Focused: true } context) return;
        if (context.Camera is null) return;
        if (context.BindingsManager.GetState("MOVE_CAMERA") == InputState.Repeat) return;

        var ray = GetPickRay(context);

        if (context.InputManager.StartDragging(MouseButton.Button1))
        {
            TrySelect(ray, context.InputManager.IsKeyPressed(Key.LeftShift));
            _dragStart = GetWorldPoint(ray);
            _isDragging = true;
        }
        else if (context.InputManager.IsDragging(MouseButton.Button1) && _isDragging)
        {
            var current = GetWorldPoint(ray);
            var delta = current - _dragStart;
            MoveSelected(delta);
            _dragStart = current;
        }
        else if (context.InputManager.StopDragging(MouseButton.Button1))
        {
            _isDragging = false;
        }

        RebuildGizmos();
    }

    private void TrySelect(Ray ray, bool additive)
    {
        if (!additive)
            ClearSelection();

        if (_system.SelectionMode == SelectionMode.Vertex && _system.Pick(ray, out IVertex v))
            v.Selected = !v.Selected;
        else if (_system.SelectionMode == SelectionMode.Edge && _system.Pick(ray, out IEdge edge))
            edge.Selected = !edge.Selected;
        else if (_system.SelectionMode == SelectionMode.Face && _system.Pick(ray, out IFace face))
            face.Selected = !face.Selected;
    }

    private void ClearSelection()
    {
        foreach (var mesh in _system.Meshes)
        {
            foreach (var v in mesh.Vertices) v.Selected = false;
            foreach (var edge in mesh.Edges) edge.Selected = false;
            foreach (var f in mesh.Faces) f.Selected = false;
        }
    }

    private void MoveSelected(Vector3 delta)
    {
        if (delta == Vector3.Zero) return;

        var movedVertices = new HashSet<IVertex>();
        foreach (var mesh in _system.Meshes)
        {
            foreach (var v in mesh.Vertices.Where(v => v.Selected))
                movedVertices.Add(v);

            if (_system.SelectionMode == SelectionMode.Edge)
                foreach (var edge in mesh.Edges.Where(e => e.Selected))
                {
                    movedVertices.Add(edge.HalfEdge.Origin);
                    if (edge.HalfEdge.Twin != null)
                        movedVertices.Add(edge.HalfEdge.Twin.Origin);
                }

            if (_system.SelectionMode == SelectionMode.Face)
                foreach (var face in mesh.Faces.Where(f => f.Selected))
                    foreach (var fv in mesh.GetFaceVertices(face))
                        movedVertices.Add(fv);
        }

        foreach (var v in movedVertices)
            v.Position += delta;

        _system.InvalidateGeometry();
    }

    private void RebuildGizmos()
    {
        foreach (var g in _ownedGizmos)
            _gizmoProvider.Gizmos.Remove(g);
        _ownedGizmos.Clear();

        foreach (var mesh in _system.Meshes)
        {
            foreach (var v in mesh.Vertices.Where(v => v.Selected))
            {
                var cube = _packet.CreateScoped<IGizmoCube>();
                cube.Box = new OrientedBoundingBox(v.Position - Vector3.One * 0.05f, v.Position + Vector3.One * 0.05f);
                cube.Color = Color.Orange;
                _gizmoProvider.Gizmos.Add(cube);
                _ownedGizmos.Add(cube);
            }

            foreach (var f in mesh.Faces.Where(f => f.Selected))
            {
                var faceVerts = mesh.GetFaceVertices(f).ToList();
                var centroid = faceVerts.Aggregate(Vector3.Zero, (acc, v) => acc + v.Position) / faceVerts.Count;
                var cube = _packet.CreateScoped<IGizmoCube>();
                cube.Box = new OrientedBoundingBox(centroid - Vector3.One * 0.05f, centroid + Vector3.One * 0.05f);
                cube.Color = Color.CornflowerBlue;
                _gizmoProvider.Gizmos.Add(cube);
                _ownedGizmos.Add(cube);
            }
        }
    }

    private static Ray GetPickRay(IViewportContext context)
    {
        var mouse = new Vector2(
            context.InputManager.MouseLocation.X - context.Location.X,
            context.InputManager.MouseLocation.Y - context.Location.Y);

        return Ray.GetPickRay(
            (int)mouse.X,
            context.Camera.Viewport.Height - (int)mouse.Y,
            context.Camera.Viewport,
            context.Camera.GetViewMatrix(),
            context.Camera.GetProjectionMatrix());
    }

    private static Vector3 GetWorldPoint(Ray ray)
    {
        var plane = new Plane(Vector3.Zero, Vector3.Up);
        ray.Intersects(ref plane, out Vector3 point);
        return point;
    }
}
