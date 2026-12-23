using Fluint.Editor.Base.Gizmos.ImGuizmo;
using Fluint.Editor.Base.Transform;
using Fluint.Editor.Base.Viewport;
using Fluint.Layer.Editor;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Editor.Transform;
using Fluint.Layer.Editor.Viewport;
using Fluint.Layer.Graphics.Geometry;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;
using ImGuiNET;

namespace Fluint.Editor.Base.Gizmos;

/// <summary>
///     The move / scale / rotate handles drawn on the selection.
///     <para>
///         It has two halves that run at different times. <see cref="Tick" /> is the input half: the tool
///         manager calls it first in the input chain, so a press on a handle is consumed before any tool can
///         treat it as a click on the scene. <see cref="Draw" /> is the picture half: the viewport panel calls
///         it while the UI is being drawn.
///     </para>
/// </summary>
public sealed class TransformGizmo : IInputLayer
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

    public void Tick(IViewportContext ctx, InputFrame input)
    {
        var viewProj = ViewportPicking.ViewProjectionOf(ctx);
        var vpPos    = new Vector2(ctx.Location.X, ctx.Location.Y);
        var vpSize   = ViewportPicking.SizeOf(ctx);
        var mousePos = input.Raw.MouseLocation;

        // A handle is being dragged: the drag owns the frame until the button comes up.
        if (_session != null)
        {
            _session.Update(input.Raw.MouseMovementDelta, viewProj, vpSize, mousePos, vpPos);
            if (!input.Raw.IsMouseButtonHeld(MouseButton.Left))
            {
                _session.Confirm();
                _session = null;
                _active  = GizmoHandle.None;
            }

            input.ConsumeAll();
            return;
        }

        _hovered = GizmoHandle.None;

        // A modal operation (a G/S/R session, fly navigation) is already transforming or steering; starting
        // a second transform on the same vertices from a handle would make the two fight.
        if (ctx.Tools.Modal != null) return;

        // Show the handles that match the last transform shortcut (G/S/R, same keys as TransformTool).
        if (input.IsShortcutJustPressed(Key.G)) _mode = TransformType.Translate;
        if (input.IsShortcutJustPressed(Key.S)) _mode = TransformType.Scale;
        if (input.IsShortcutJustPressed(Key.R)) _mode = TransformType.Rotate;

        if (!input.MouseAvailable) return;

        var centroid = ComputeCentroid();
        if (centroid == null) return;
        var c = centroid.Value;

        var screenFactor = ImGuizmoMath.ComputeScreenFactor(c, viewProj, vpSize);
        _hovered = TestHit(mousePos, c, screenFactor, viewProj, vpPos, vpSize);

        if (_hovered != GizmoHandle.None && input.IsMouseButtonJustPressed(MouseButton.Left))
        {
            _active  = _hovered;
            _session = new TransformSession(
                HandleToTransformType(_hovered),
                HandleToAxisConstraint(_hovered),
                _system, _undoStack);

            // The press landed on a handle, so nothing below may also treat it as a click on the scene.
            input.ConsumeAll();
        }
    }

    /// <summary>Draws the handles. Call it from the UI pass, with the rectangle the viewport's picture occupies.</summary>
    public void Draw(Matrix viewProj, Vector2 vpPos, Vector2 vpSize)
    {
        var centroid = ComputeCentroid();
        if (centroid == null) return;
        var c = centroid.Value;

        var screenFactor = ImGuizmoMath.ComputeScreenFactor(c, viewProj, vpSize);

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
