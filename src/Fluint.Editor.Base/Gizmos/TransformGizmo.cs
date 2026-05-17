using Fluint.Editor.Base.Gizmos.ImGuizmo;
using Fluint.Editor.Base.Transform;
using Fluint.Layer.Editor;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Editor.Transform;
using Fluint.Layer.Graphics.Geometry;
using Fluint.Layer.Mathematics;
using ImGuiNET;

namespace Fluint.Editor.Base.Gizmos;

public sealed class TransformGizmo
{
    private readonly IGeometrySystem _system;
    private readonly IUndoStack      _undoStack;

    private TransformType    _mode    = TransformType.Translate;
    private GizmoHandle      _hovered = GizmoHandle.None;
    private GizmoHandle      _active  = GizmoHandle.None;
    private TransformSession _session;

    public TransformGizmo(IGeometrySystem system, IUndoStack undoStack)
    {
        _system    = system;
        _undoStack = undoStack;
    }

    public void Tick(Vector2 mousePos, Vector2 mouseDelta, bool mouseDown, bool mouseReleased,
                     Matrix viewProj, Vector2 vpPos, Vector2 vpSize)
    {
        // Switch gizmo mode when no drag is in progress (G/S/R, matching keyboard tool shortcuts)
        if (_session == null)
        {
            if (ImGui.IsKeyReleased(ImGuiKey.G)) _mode = TransformType.Translate;
            if (ImGui.IsKeyReleased(ImGuiKey.S)) _mode = TransformType.Scale;
            if (ImGui.IsKeyReleased(ImGuiKey.R)) _mode = TransformType.Rotate;
        }

        var centroid = ComputeCentroid();
        if (centroid == null) return;
        var c = centroid.Value;

        var screenFactor = ImGuizmoMath.ComputeScreenFactor(c, viewProj, vpSize);
        _hovered = TestHit(mousePos, c, screenFactor, viewProj, vpPos, vpSize);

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
            _session.Update(mouseDelta, viewProj, vpSize, mousePos, vpPos);
            if (mouseReleased)
            {
                _session.Confirm();
                _session = null;
                _active  = GizmoHandle.None;
            }
        }

        var dl = ImGui.GetForegroundDrawList();
        switch (_mode)
        {
            case TransformType.Translate:
                ImGuizmoRenderer.DrawTranslate(dl, c, screenFactor, _hovered, _active, viewProj, vpPos, vpSize);
                break;
            case TransformType.Scale:
                ImGuizmoRenderer.DrawScale(dl, c, screenFactor, _hovered, _active, viewProj, vpPos, vpSize);
                break;
            case TransformType.Rotate:
                ImGuizmoRenderer.DrawRotate(dl, c, screenFactor, _hovered, _active, viewProj, vpPos, vpSize);
                break;
        }
    }

    // ── Hit-test filtered to the current mode ────────────────────────────────

    private GizmoHandle TestHit(Vector2 mousePos, Vector3 origin, float sf,
                                 Matrix viewProj, Vector2 vpPos, Vector2 vpSize)
    {
        var full = ImGuizmoHitTest.Test(mousePos, origin, sf, viewProj, vpPos, vpSize, _active);
        return _mode switch
        {
            TransformType.Translate => IsTranslateHandle(full) ? full : GizmoHandle.None,
            TransformType.Scale     => IsScaleHandle(full)     ? full : GizmoHandle.None,
            TransformType.Rotate    => IsRotateHandle(full)    ? full : GizmoHandle.None,
            _                       => GizmoHandle.None,
        };
    }

    private static bool IsTranslateHandle(GizmoHandle h) =>
        h is GizmoHandle.TranslateX or GizmoHandle.TranslateY or GizmoHandle.TranslateZ
          or GizmoHandle.TranslateXY or GizmoHandle.TranslateXZ or GizmoHandle.TranslateYZ
          or GizmoHandle.TranslateScreen;

    private static bool IsScaleHandle(GizmoHandle h) =>
        h is GizmoHandle.ScaleX or GizmoHandle.ScaleY or GizmoHandle.ScaleZ or GizmoHandle.ScaleXYZ;

    private static bool IsRotateHandle(GizmoHandle h) =>
        h is GizmoHandle.RotateX or GizmoHandle.RotateY or GizmoHandle.RotateZ or GizmoHandle.RotateScreen;

    // ── Helpers ───────────────────────────────────────────────────────────────

    private Vector3? ComputeCentroid()
    {
        var sum   = Vector3.Zero;
        int count = 0;
        foreach (var mesh in _system.Meshes)
        {
            if (mesh.Selected)
            {
                foreach (var v in mesh.Vertices) { sum += v.Position; count++; }
                continue;
            }
            if (_system.ActiveMesh == null || mesh != _system.ActiveMesh) continue;

            switch (_system.SelectionMode)
            {
                case SelectionMode.Vertex:
                    foreach (var v in mesh.Vertices)
                        if (v.Selected) { sum += v.Position; count++; }
                    break;
                case SelectionMode.Edge:
                {
                    var seen = new System.Collections.Generic.HashSet<IVertex>();
                    foreach (var e in mesh.Edges)
                        if (e.Selected)
                        {
                            if (seen.Add(e.HalfEdge.Origin))      { sum += e.HalfEdge.Origin.Position;      count++; }
                            if (seen.Add(e.HalfEdge.Next.Origin)) { sum += e.HalfEdge.Next.Origin.Position; count++; }
                        }
                    break;
                }
                case SelectionMode.Face:
                {
                    var seen = new System.Collections.Generic.HashSet<IVertex>();
                    foreach (var f in mesh.Faces)
                        if (f.Selected)
                        {
                            var he = f.HalfEdge;
                            var start = he;
                            do
                            {
                                if (seen.Add(he.Origin)) { sum += he.Origin.Position; count++; }
                                he = he.Next;
                            } while (he != start);
                        }
                    break;
                }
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
