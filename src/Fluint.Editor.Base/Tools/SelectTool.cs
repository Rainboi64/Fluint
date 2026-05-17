using System;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Editor;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Editor.Viewport;
using Fluint.Layer.Graphics.Geometry;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;
using Fluint.Layer.StateManagement;

namespace Fluint.Editor.Base.Tools;

public class SelectTool : ITool
{
    private sealed class SelectToolState : IState
    {
        public bool    BoxSelectActive;
        public Vector2 BoxSelectStart;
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

    public void Begin(IViewportContext context)
    {
        context.AddState(new SelectToolState());
        context.OnTick += OnTick;
    }

    private void OnTick(object sender, TickEventArgs e)
    {
        if (sender is not IViewportContext ctx || !ctx.Focused) return;
        if (ctx.Camera is null || ctx.Viewport is null || ctx.InputManager is null) return;

        var input = ctx.InputManager;
        var state = ctx.GetState<SelectToolState>();

        if (ctx.BindingsManager.Get("MOVE_CAMERA") == InputState.Repeat) return;

        if (input.IsKeyReleased(Key.Tab))
        {
            _modeManager.ToggleMode();
            _logger.Information("[SelectTool] Mode toggled → {0}", _modeManager.Mode);
            return;
        }

        if (input.WasKeyPressed(Key.A))
        {
            ToggleSelectAll();
            _logger.Debug("[SelectTool] Toggle-select-all in mode={0}", _modeManager.Mode);
            return;
        }

        if (input.WasKeyPressed(Key.B) && !state.BoxSelectActive)
        {
            state.BoxSelectActive = true;
            state.BoxSelectStart  = input.MouseLocation;
            _logger.Debug("[SelectTool] Box-select started at {0}", state.BoxSelectStart);
            return;
        }

        if (state.BoxSelectActive)
        {
            if (input.StopDragging(MouseButton.Left))
            {
                ExecuteBoxSelect(ctx, state.BoxSelectStart, input.MouseLocation);
                _logger.Debug("[SelectTool] Box-select confirmed: {0} → {1}", state.BoxSelectStart, input.MouseLocation);
                state.BoxSelectActive = false;
            }
            else if (input.WasKeyPressed(Key.Escape))
            {
                state.BoxSelectActive = false;
                _logger.Debug("[SelectTool] Box-select cancelled");
            }
            return;
        }

        if (!input.StopDragging(MouseButton.Left)) return;

        var additive = input.IsKeyPressed(Key.LeftShift);
        var ray      = ScreenPointToRay(input.MouseLocation, ctx);

        if (_modeManager.Mode == EditorMode.Object)
            HandleObjectPick(ray, additive);
        else
            HandleEditPick(ray, additive);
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

        if (mode == SelectionMode.Vertex && _system.Pick(ray, out IVertex v))
        {
            _system.Select(_system.ActiveMesh, v, additive);
            _logger.Debug("[SelectTool] Vertex selected (additive={0})", additive);
        }
        else if (mode == SelectionMode.Edge && _system.Pick(ray, out IEdge edge))
        {
            _system.Select(_system.ActiveMesh, edge, additive);
            _logger.Debug("[SelectTool] Edge selected (additive={0})", additive);
        }
        else if (mode == SelectionMode.Face && _system.Pick(ray, out IFace face))
        {
            _system.Select(_system.ActiveMesh, face, additive);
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
                if (any) break;
            }
            if (any) _system.DeselectAll();
            else     _system.SelectAll();
        }
    }

    private void ExecuteBoxSelect(IViewportContext ctx, Vector2 start, Vector2 end)
    {
        var rMin = new Vector2(MathF.Min(start.X, end.X), MathF.Min(start.Y, end.Y));
        var rMax = new Vector2(MathF.Max(start.X, end.X), MathF.Max(start.Y, end.Y));

        var cam  = ctx.Camera;
        var vp   = ctx.Viewport;
        var view = cam.GetViewMatrix();
        var proj = cam.GetProjectionMatrix();
        var mode = _system.SelectionMode;

        foreach (var mesh in _system.Meshes)
        {
            if (mode == SelectionMode.Vertex)
            {
                foreach (var v in mesh.Vertices)
                {
                    var s = ProjectToScreen(v.Position, view, proj, vp);
                    if (s.X >= rMin.X && s.X <= rMax.X && s.Y >= rMin.Y && s.Y <= rMax.Y)
                        _system.Select(mesh, v, additive: true);
                }
            }
            else if (mode == SelectionMode.Edge)
            {
                foreach (var edge in mesh.Edges)
                {
                    var mid = (edge.HalfEdge.Origin.Position +
                               edge.HalfEdge.Twin.Origin.Position) * 0.5f;
                    var s = ProjectToScreen(mid, view, proj, vp);
                    if (s.X >= rMin.X && s.X <= rMax.X && s.Y >= rMin.Y && s.Y <= rMax.Y)
                        _system.Select(mesh, edge, additive: true);
                }
            }
            else
            {
                foreach (var face in mesh.Faces)
                {
                    var centroid = FaceCentroid(mesh, face);
                    var s        = ProjectToScreen(centroid, view, proj, vp);
                    if (s.X >= rMin.X && s.X <= rMax.X && s.Y >= rMin.Y && s.Y <= rMax.Y)
                        _system.Select(mesh, face, additive: true);
                }
            }
        }
    }

    private static Ray ScreenPointToRay(Vector2 mousePos, IViewportContext ctx)
    {
        var cam  = ctx.Camera;
        var vp   = ctx.Viewport;
        var view = cam.GetViewMatrix();
        var proj = cam.GetProjectionMatrix();

        float ndcX =  (mousePos.X - vp.X) / vp.Width  *  2f - 1f;
        float ndcY = -((mousePos.Y - vp.Y) / vp.Height *  2f - 1f);

        var invProj = Matrix.Invert(proj);
        var invView = Matrix.Invert(view);

        var nearNdc   = new Vector4(ndcX, ndcY, 0f, 1f);
        var farNdc    = new Vector4(ndcX, ndcY, 1f, 1f);

        var nearView  = Vector4.Transform(nearNdc, invProj); nearView /= nearView.W;
        var farView   = Vector4.Transform(farNdc,  invProj); farView  /= farView.W;

        var nearWorld = Vector4.Transform(nearView, invView);
        var farWorld  = Vector4.Transform(farView,  invView);

        var origin    = new Vector3(nearWorld.X, nearWorld.Y, nearWorld.Z);
        var direction = Vector3.Normalize(new Vector3(farWorld.X  - nearWorld.X,
                                                      farWorld.Y  - nearWorld.Y,
                                                      farWorld.Z  - nearWorld.Z));
        return new Ray(origin, direction);
    }

    private static Vector2 ProjectToScreen(Vector3 world, Matrix view, Matrix proj, Layer.Mathematics.Viewport vp)
    {
        var clip = Vector4.Transform(new Vector4(world, 1f), view * proj);
        var ndc  = new Vector2(clip.X / clip.W, clip.Y / clip.W);
        return new Vector2(
            (ndc.X * 0.5f + 0.5f) * vp.Width  + vp.X,
            (1f - (ndc.Y * 0.5f + 0.5f)) * vp.Height + vp.Y
        );
    }

    private static Vector3 FaceCentroid(IGeometryMesh mesh, IFace face)
    {
        var sum = Vector3.Zero;
        int n   = 0;
        foreach (var v in mesh.GetFaceVertices(face)) { sum += v.Position; n++; }
        return n > 0 ? sum / n : Vector3.Zero;
    }
}
