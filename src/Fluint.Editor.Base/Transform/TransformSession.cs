using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Editor.Base.Commands;
using Fluint.Layer.Editor;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Editor.Transform;
using Fluint.Layer.Graphics.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Base.Transform;

public sealed class TransformSession
{
    public TransformType  Type       { get; }
    public AxisConstraint Constraint { get; private set; }
    public string         NumericInput => _numericInput;

    /// <summary>How many vertices the session moves. Zero means nothing was selected when it was created.</summary>
    public int            TargetCount  => _targets.Count;

    private readonly IGeometrySystem               _system;
    private readonly IUndoStack                    _undoStack;
    private readonly Dictionary<IVertex, Vector3>  _beforeSnapshot;
    private readonly Vector3                       _centroid;
    private readonly List<IVertex>                 _targets;

    private Vector2 _ndcAccumulated;
    private float   _angleAccumulated;
    private float   _scaleAccumulated = 1f;
    private Vector2 _prevMousePos;
    private bool    _firstUpdate = true;

    private string        _numericInput = string.Empty;
    private int           _constraintPressCount;
    private AxisConstraint _lastConstraintKey;

    public TransformSession(TransformType type, AxisConstraint constraint,
                            IGeometrySystem system, IUndoStack undoStack)
    {
        Type       = type;
        Constraint = constraint;
        _system    = system;
        _undoStack = undoStack;

        _targets = [];
        foreach (var mesh in system.Meshes)
        {
            if (mesh.Selected)
            {
                _targets.AddRange(mesh.Vertices);
                continue;
            }
            if (system.ActiveMesh == null || mesh != system.ActiveMesh) continue;

            switch (system.SelectionMode)
            {
                case SelectionMode.Vertex:
                    _targets.AddRange(mesh.Vertices.Where(v => v.Selected));
                    break;
                case SelectionMode.Edge:
                {
                    var seen = new HashSet<IVertex>();
                    foreach (var e in mesh.Edges.Where(e => e.Selected))
                    {
                        if (seen.Add(e.HalfEdge.Origin))      _targets.Add(e.HalfEdge.Origin);
                        if (seen.Add(e.HalfEdge.Next.Origin)) _targets.Add(e.HalfEdge.Next.Origin);
                    }
                    break;
                }
                case SelectionMode.Face:
                {
                    var seen = new HashSet<IVertex>();
                    foreach (var f in mesh.Faces.Where(f => f.Selected))
                    {
                        var he = f.HalfEdge;
                        var start = he;
                        do
                        {
                            if (seen.Add(he.Origin)) _targets.Add(he.Origin);
                            he = he.Next;
                        } while (he != start);
                    }
                    break;
                }
            }
        }

        _beforeSnapshot = [with(_targets.Count)];
        var sum = Vector3.Zero;
        foreach (var v in _targets)
        {
            _beforeSnapshot[v] = v.Position;
            sum += v.Position;
        }
        _centroid = _targets.Count > 0 ? sum / _targets.Count : Vector3.Zero;
    }

    public void Update(Vector2 mouseDelta, Matrix viewProj, Vector2 viewportSize, Vector2 mousePos,
                       Vector2 vpPos = default)
    {
        if (_firstUpdate)
        {
            _prevMousePos = mousePos;
            _firstUpdate  = false;
        }

        if (!string.IsNullOrEmpty(_numericInput))
        {
            ApplyNumericValue(viewProj);
            return;
        }

        switch (Type)
        {
            case TransformType.Translate: ApplyTranslate(mouseDelta, viewProj, viewportSize);        break;
            case TransformType.Scale:     ApplyScale(mousePos);                                      break;
            case TransformType.Rotate:    ApplyRotate(mousePos, viewProj, viewportSize, vpPos);      break;
        }

        _prevMousePos = mousePos;
        _system.InvalidateGeometry();
    }

    public void SetConstraint(AxisConstraint axis)
    {
        if (axis == _lastConstraintKey && _constraintPressCount == 1)
        {
            Constraint = axis switch
            {
                AxisConstraint.X => AxisConstraint.LocalX,
                AxisConstraint.Y => AxisConstraint.LocalY,
                AxisConstraint.Z => AxisConstraint.LocalZ,
                _                => axis
            };
            _constraintPressCount = 0;
        }
        else
        {
            Constraint            = axis;
            _lastConstraintKey    = axis;
            _constraintPressCount = 1;
        }
        _ndcAccumulated   = Vector2.Zero;
        _scaleAccumulated = 1f;
        _angleAccumulated = 0f;
        _firstUpdate      = true;
    }

    public void AppendNumericInput(char c)
    {
        if (c == '\b')
        {
            if (_numericInput.Length > 0)
                _numericInput = _numericInput[..^1];
        }
        else if (char.IsDigit(c) || c == '-' || c == '.')
        {
            _numericInput += c;
        }
    }

    public bool Confirm()
    {
        var after = new Dictionary<IVertex, Vector3>(_targets.Count);
        foreach (var v in _targets) after[v] = v.Position;
        _undoStack.Push(new TransformCommand(_beforeSnapshot, after, _system));
        return true;
    }

    public void Cancel()
    {
        foreach (var (v, pos) in _beforeSnapshot) v.Position = pos;
        _system.InvalidateGeometry();
    }

    // ── Translate ──────────────────────────────────────────────────────────

    private void ApplyTranslate(Vector2 mouseDelta, Matrix viewProj, Vector2 viewportSize)
    {
        if (Constraint == AxisConstraint.Free)
        {
            // Free: accumulate 2D NDC offset and unproject to world
            _ndcAccumulated += new Vector2(
                 mouseDelta.X / viewportSize.X * 2f,
                -mouseDelta.Y / viewportSize.Y * 2f
            );
            var invVP    = Matrix.Invert(viewProj);
            var centClip = Vector4.Transform(new Vector4(_centroid, 1f), viewProj);
            var centNdc  = centClip / centClip.W;
            var tNdc     = new Vector4(centNdc.X + _ndcAccumulated.X,
                                       centNdc.Y + _ndcAccumulated.Y,
                                       centNdc.Z, 1f);
            var tWorld   = Vector4.Transform(tNdc, invVP); tWorld /= tWorld.W;
            var delta    = new Vector3(tWorld.X, tWorld.Y, tWorld.Z) - _centroid;
            foreach (var v in _targets) v.Position = _beforeSnapshot[v] + delta;
            return;
        }

        // Constrained: project mouse movement onto the screen-space direction of the world axis.
        // This ensures dragging along the visible axis arrow produces movement on that axis,
        // regardless of camera orientation.
        var worldAxis  = ConstraintToWorldAxis();
        var screenAxis = ProjectAxisToScreen(worldAxis, viewProj, viewportSize);
        float axisLen  = screenAxis.Length();
        if (axisLen < float.Epsilon) return;

        // mouseDelta and screenAxis are both in ImGui screen space (Y-down);
        // ProjectAxisToScreen already negates Y for the NDC→screen conversion.
        var screenDelta = new Vector2(mouseDelta.X, mouseDelta.Y);
        float projPx    = Vector2.Dot(screenDelta, screenAxis / axisLen);

        // projPx pixels = (projPx / axisLen) world units along worldAxis
        _ndcAccumulated.X += projPx / axisLen;

        var totalDelta = worldAxis * _ndcAccumulated.X;
        foreach (var v in _targets) v.Position = _beforeSnapshot[v] + totalDelta;
    }

    /// <summary>
    /// Returns the screen-space vector (in pixels, viewport-relative) that corresponds
    /// to moving 1 world unit along <paramref name="worldAxis"/> from the centroid.
    /// vpPos cancels out in the delta, so only vpSize is needed.
    /// </summary>
    private Vector2 ProjectAxisToScreen(Vector3 worldAxis, Matrix viewProj, Vector2 viewportSize)
    {
        var c0 = Vector4.Transform(new Vector4(_centroid,             1f), viewProj);
        var c1 = Vector4.Transform(new Vector4(_centroid + worldAxis, 1f), viewProj);
        if (MathF.Abs(c0.W) < float.Epsilon || MathF.Abs(c1.W) < float.Epsilon) return Vector2.Zero;
        var ndc0 = new Vector2(c0.X / c0.W, c0.Y / c0.W);
        var ndc1 = new Vector2(c1.X / c1.W, c1.Y / c1.W);
        // NDC → screen pixels; Y flipped (NDC +Y = screen −Y)
        return new Vector2(
             (ndc1.X - ndc0.X) * viewportSize.X * 0.5f,
            -(ndc1.Y - ndc0.Y) * viewportSize.Y * 0.5f
        );
    }

    // ── Scale ──────────────────────────────────────────────────────────────

    private void ApplyScale(Vector2 mousePos)
    {
        var mouseDelta    = mousePos - _prevMousePos;
        var scaleDelta    = 1f + mouseDelta.X * 0.005f;
        _scaleAccumulated *= scaleDelta;
        var scale         = MathF.Max(_scaleAccumulated, 0.001f);

        foreach (var v in _targets)
        {
            var offset = _beforeSnapshot[v] - _centroid;
            offset     = ConstrainScale(offset, scale);
            v.Position = _centroid + offset;
        }
    }

    private Vector3 ConstrainScale(Vector3 offset, float scale)
    {
        return Constraint switch
        {
            AxisConstraint.X      => new Vector3(offset.X * scale, offset.Y, offset.Z),
            AxisConstraint.Y      => new Vector3(offset.X, offset.Y * scale, offset.Z),
            AxisConstraint.Z      => new Vector3(offset.X, offset.Y, offset.Z * scale),
            AxisConstraint.LocalX => ProjectOntoAxis(offset, GetLocalAxis(0)) * scale
                                   + (offset - ProjectOntoAxis(offset, GetLocalAxis(0))),
            AxisConstraint.LocalY => ProjectOntoAxis(offset, GetLocalAxis(1)) * scale
                                   + (offset - ProjectOntoAxis(offset, GetLocalAxis(1))),
            AxisConstraint.LocalZ => ProjectOntoAxis(offset, GetLocalAxis(2)) * scale
                                   + (offset - ProjectOntoAxis(offset, GetLocalAxis(2))),
            _ => offset * scale
        };
    }

    // ── Rotate ────────────────────────────────────────────────────────────

    private void ApplyRotate(Vector2 mousePos, Matrix viewProj, Vector2 viewportSize, Vector2 vpPos)
    {
        var clip     = Vector4.Transform(new Vector4(_centroid, 1f), viewProj);
        var ndc      = clip / clip.W;
        var screenCx = (ndc.X * 0.5f + 0.5f) * viewportSize.X + vpPos.X;
        var screenCy = (1f - (ndc.Y * 0.5f + 0.5f)) * viewportSize.Y + vpPos.Y;
        var screenC  = new Vector2(screenCx, screenCy);

        var prev = _prevMousePos - screenC;
        var curr = mousePos      - screenC;
        if (prev.LengthSquared() < 1f || curr.LengthSquared() < 1f) return;

        var angleDelta    = MathF.Atan2(curr.Y, curr.X) - MathF.Atan2(prev.Y, prev.X);
        _angleAccumulated += angleDelta;

        var rotAxis = GetRotationAxis(viewProj);
        var rot     = Quaternion.RotationAxis(rotAxis, _angleAccumulated);

        foreach (var v in _targets)
        {
            var offset  = _beforeSnapshot[v] - _centroid;
            v.Position  = _centroid + Vector3.Transform(offset, rot);
        }
    }

    private Vector3 GetRotationAxis(Matrix viewProj)
    {
        var camForward = new Vector3(-viewProj.M13, -viewProj.M23, -viewProj.M33);
        return Constraint switch
        {
            AxisConstraint.X or AxisConstraint.LocalX => Vector3.UnitX,
            AxisConstraint.Y or AxisConstraint.LocalY => Vector3.UnitY,
            AxisConstraint.Z or AxisConstraint.LocalZ => Vector3.UnitZ,
            _                                         => Vector3.Normalize(camForward)
        };
    }

    // ── Numeric value override ─────────────────────────────────────────────

    private void ApplyNumericValue(Matrix viewProj)
    {
        if (!float.TryParse(_numericInput, out var value)) return;

        if (Type == TransformType.Translate)
        {
            var axis = ConstraintToWorldAxis();
            foreach (var v in _targets)
                v.Position = _beforeSnapshot[v] + axis * value;
        }
        else if (Type == TransformType.Scale)
        {
            var scale = MathF.Max(value, 0.001f);
            foreach (var v in _targets)
            {
                var offset = _beforeSnapshot[v] - _centroid;
                v.Position = _centroid + ConstrainScale(offset, scale);
            }
        }
        else
        {
            var radians = value * MathF.PI / 180f;
            var axis    = GetRotationAxis(viewProj);
            var rot     = Quaternion.RotationAxis(axis, radians);
            foreach (var v in _targets)
            {
                var offset = _beforeSnapshot[v] - _centroid;
                v.Position = _centroid + Vector3.Transform(offset, rot);
            }
        }

        _system.InvalidateGeometry();
    }

    // ── Helpers ────────────────────────────────────────────────────────────

    private Vector3 ConstraintToWorldAxis()
    {
        return Constraint switch
        {
            AxisConstraint.X or AxisConstraint.LocalX => Vector3.UnitX,
            AxisConstraint.Y or AxisConstraint.LocalY => Vector3.UnitY,
            AxisConstraint.Z or AxisConstraint.LocalZ => Vector3.UnitZ,
            _                                         => Vector3.UnitX
        };
    }

    private static Vector3 GetLocalAxis(int index)
        => index switch { 0 => Vector3.UnitX, 1 => Vector3.UnitY, _ => Vector3.UnitZ };

    private static Vector3 ProjectOntoAxis(Vector3 v, Vector3 axis)
        => axis * Vector3.Dot(v, axis);
}
