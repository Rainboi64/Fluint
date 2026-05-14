using Fluint.Editor.Base.Gizmos.ImGuizmo;
using Fluint.Editor.Base.Transform;
using Fluint.Layer.Editor;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Editor.Transform;
using Fluint.Layer.Mathematics;
using ImGuiNET;

namespace Fluint.Editor.Base.Gizmos;

public sealed class TransformGizmo
{
    private readonly IGeometrySystem _system;
    private readonly IUndoStack      _undoStack;

    private GizmoHandle      _hovered = GizmoHandle.None;
    private GizmoHandle      _active  = GizmoHandle.None;
    private TransformSession _session;

    public TransformGizmo(IGeometrySystem system, IUndoStack undoStack)
    {
        _system    = system;
        _undoStack = undoStack;
    }

    /// <summary>
    /// Call once per ImGui frame, inside the viewport Begin/End block.
    /// mousePos, mouseDelta: viewport pixel coordinates.
    /// mouseDown: true on the first frame LMB is pressed.
    /// mouseReleased: true on the frame LMB is released.
    /// </summary>
    public void Tick(Vector2 mousePos, Vector2 mouseDelta, bool mouseDown, bool mouseReleased,
                     Matrix viewProj, Vector2 vpPos, Vector2 vpSize)
    {
        var centroid = ComputeCentroid();
        if (centroid == null) return;
        var c = centroid.Value;

        var screenFactor = ImGuizmoMath.ComputeScreenFactor(c, viewProj, vpSize);
        _hovered = ImGuizmoHitTest.Test(mousePos, c, screenFactor, viewProj, vpPos, vpSize, _active);

        if (mouseDown && _session == null && _hovered != GizmoHandle.None)
        {
            _active  = _hovered;
            _session = new TransformSession(
                HandleToTransformType(_hovered),
                HandleToAxisConstraint(_hovered),
                _system, _undoStack);
        }

        if (_session != null)
        {
            _session.Update(mouseDelta, viewProj, vpSize, mousePos);
            if (mouseReleased)
            {
                _session.Confirm();
                _session = null;
                _active  = GizmoHandle.None;
            }
        }

        var dl = ImGui.GetWindowDrawList();
        ImGuizmoRenderer.DrawTranslate(dl, c, screenFactor, _hovered, _active, viewProj, vpPos, vpSize);
    }

    private Vector3? ComputeCentroid()
    {
        var sum   = Vector3.Zero;
        int count = 0;
        foreach (var mesh in _system.Meshes)
        {
            if (mesh.Selected)
            {
                foreach (var v in mesh.Vertices) { sum += v.Position; count++; }
            }
            else if (_system.ActiveMesh == mesh)
            {
                foreach (var v in mesh.Vertices)
                    if (v.Selected) { sum += v.Position; count++; }
            }
        }
        return count > 0 ? sum / count : null;
    }

    private static TransformType HandleToTransformType(GizmoHandle h)
    {
        if (h >= GizmoHandle.RotateX && h <= GizmoHandle.RotateScreen) return TransformType.Rotate;
        if (h >= GizmoHandle.ScaleX  && h <= GizmoHandle.ScaleXYZ)     return TransformType.Scale;
        return TransformType.Translate;
    }

    private static AxisConstraint HandleToAxisConstraint(GizmoHandle h) => h switch
    {
        GizmoHandle.TranslateX or GizmoHandle.ScaleX or GizmoHandle.RotateX => AxisConstraint.X,
        GizmoHandle.TranslateY or GizmoHandle.ScaleY or GizmoHandle.RotateY => AxisConstraint.Y,
        GizmoHandle.TranslateZ or GizmoHandle.ScaleZ or GizmoHandle.RotateZ => AxisConstraint.Z,
        _ => AxisConstraint.Free
    };
}
