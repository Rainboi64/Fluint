//
// SpacePicture.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Flows.Panel;

/// <summary>What a box has made, as lines from above at an angle, in the way all small drawings of Fluint are.</summary>
internal sealed class SpacePicture
{
    // With more of them the lines would be one white spot.
    private const int Few = 12;

    // Thinner than this part of the whole, and both sides would be on the same line.
    private const float Thin = 0.06f;

    private readonly int _count;
    private readonly Vector2 _high;
    private readonly List<(Vector2 From, Vector2 To)> _lines = [];
    private readonly Vector2 _low;

    /// <param name="forms">At least one.</param>
    public SpacePicture(IReadOnlyList<SpaceForm> forms)
    {
        _count = forms.Count;
        (_low, _high) = (new Vector2(float.MaxValue, float.MaxValue), new Vector2(float.MinValue, float.MinValue));
        var corners = new Vector2[forms.Count][];
        for (var i = 0; i < forms.Count; i++)
        {
            corners[i] = CornersOf(forms[i]);
            foreach (var corner in corners[i])
            {
                (_low, _high) = (Vector2.Min(_low, corner), Vector2.Max(_high, corner));
            }
        }

        var thin = (_high - _low).Length() * Thin;
        for (var i = 0; i < forms.Count; i++)
        {
            Add(forms[i].Size, corners[i], thin);
        }
    }

    public void Draw(ICanvas canvas, Vector2 at, Vector2 size)
    {
        var span = Vector2.Max(_high - _low, new Vector2(1e-4f, 1e-4f));
        var scale = Math.Min(size.X / span.X, size.Y / span.Y);
        var offset = at + (size - span * scale) / 2 - _low * scale;
        foreach (var (from, to) in _lines)
        {
            canvas.Line(from * scale + offset, to * scale + offset, _count > Few ? ThemeColor.Muted : ThemeColor.Text, 1);
        }
    }

    private void Add(Vector3 size, Vector2[] corners, float thin)
    {
        // Bit 0 is the X axis, bit 1 Y and bit 2 Z. One that is thin in two directions is a line along the third.
        for (var axis = 0; axis < 3; axis++)
        {
            var (one, other) = (1 << ((axis + 1) % 3), 1 << ((axis + 2) % 3));
            if (Along(size, (axis + 1) % 3) < thin && Along(size, (axis + 2) % 3) < thin)
            {
                _lines.Add(((corners[0] + corners[one | other]) / 2, (corners[1 << axis] + corners[7]) / 2));
                return;
            }
        }

        for (var axis = 0; axis < 3; axis++)
        {
            for (var corner = 0; corner < 8; corner++)
            {
                if ((corner & (1 << axis)) == 0)
                {
                    _lines.Add((corners[corner], corners[corner | (1 << axis)]));
                }
            }
        }
    }

    private static float Along(Vector3 size, int axis)
    {
        return axis switch { 0 => size.X, 1 => size.Y, _ => size.Z };
    }

    private static Vector2[] CornersOf(SpaceForm form)
    {
        var corners = new Vector2[8];
        for (var i = 0; i < corners.Length; i++)
        {
            // Its place is the middle of its underside.
            var own = new Vector3(((i & 1) == 0 ? -0.5f : 0.5f) * form.Size.X, (i & 2) == 0 ? 0 : form.Size.Y, ((i & 4) == 0 ? -0.5f : 0.5f) * form.Size.Z);
            var point = form.Pose.Position + Vector3.Transform(own, form.Pose.Rotation);
            corners[i] = new Vector2((point.X - point.Z) * 0.87f, (point.X + point.Z) * 0.42f - point.Y);
        }

        return corners;
    }
}
