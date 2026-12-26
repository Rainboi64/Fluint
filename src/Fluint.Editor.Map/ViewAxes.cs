//
// ViewAxes.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map;

/// <summary>The axes in the lower corner of a view. They say where x, y and z are, and a click on one looks along it.</summary>
/// <remarks>A click on the axis that one looks along already goes to its other side, and one on the middle back to the 3D view.</remarks>
internal static class ViewAxes
{
    private const float Length = 22, Reach = 9;

    /// <summary>Where they begin, and where each letter is. In a flat view the one that points at the viewer is beside the corner where the others meet.</summary>
    private static (Vector2 Middle, Vector2 X, Vector2 Y, Vector2 Z) Places(MapView view, Vector2 size)
    {
        var origin = new Vector2(26, size.Y - 26);
        Span<Vector2> letters = stackalloc Vector2[3];
        if (view.IsFlat)
        {
            // The arrows point to where the coordinates grow: downwards for z in the top view, to the left for x from the back.
            var direction = new Vector2(view.Right[(int)view.Across], -view.Up[(int)view.Along]);
            var start = origin + new Vector2(direction.X < 0 ? Length : 0, direction.Y > 0 ? -Length : 0);
            letters.Fill(start - direction * 11);
            letters[(int)view.Across] = start + new Vector2(direction.X * (Length + 8), 0);
            letters[(int)view.Along] = start + new Vector2(0, direction.Y * (Length + 8));
            return (start, letters[0], letters[1], letters[2]);
        }

        origin += new Vector2(8, -8);
        for (var axis = 0; axis < 3; axis++)
        {
            var world = ((LevelAxis)axis).ToVector();
            letters[axis] = origin + new Vector2(Vector3.Dot(world, view.Right), -Vector3.Dot(world, view.Up)) * (Length + 8);
        }

        return (origin, letters[0], letters[1], letters[2]);
    }

    /// <summary>What is under a point of a view: an axis, the middle, or nothing.</summary>
    /// <returns>Null when there is nothing. <c>Axis</c> is null for the middle.</returns>
    internal static (LevelAxis? Axis, Vector2 At)? Under(MapView view, Vector2 size, Vector2 point)
    {
        var (middle, x, y, z) = Places(view, size);
        (LevelAxis? Axis, Vector2 At)? best = null;
        var nearest = Reach;
        ReadOnlySpan<Vector2> letters = [x, y, z];
        for (var axis = 0; axis < 3; axis++)
        {
            if ((point - letters[axis]).Length() is var away && away < nearest)
            {
                (best, nearest) = (((LevelAxis)axis, letters[axis]), away);
            }
        }

        // In the 3D view there is nothing to go back to.
        return view.IsFlat && (point - middle).Length() < Math.Min(nearest, Reach - 1) ? (null, middle) : best;
    }

    internal static void Draw(ICanvas canvas, MapView view, Vector2? pointer)
    {
        var (middle, x, y, z) = Places(view, canvas.Size);
        if (pointer is { } point && Under(view, canvas.Size, point) is { } under)
        {
            canvas.Fill(under.At - new Vector2(Reach, Reach), under.At + new Vector2(Reach, Reach), ThemeColor.Hover, 0.95f, Reach);
        }

        ReadOnlySpan<Vector2> letters = [x, y, z];
        for (var axis = 0; axis < 3; axis++)
        {
            var color = ThemeColor.AxisX + axis;
            if (!view.IsFlat || axis == (int)view.Across || axis == (int)view.Along)
            {
                canvas.Line(middle, middle + (letters[axis] - middle) * (Length / (Length + 8)), color, 1.6f);
            }

            canvas.Text(letters[axis] - new Vector2(3, 7), axis switch { 0 => "x", 1 => "y", _ => "z" }, color);
        }

        if (view.IsFlat)
        {
            canvas.Fill(middle - new Vector2(2.5f, 2.5f), middle + new Vector2(2.5f, 2.5f), ThemeColor.Muted, 1, 2.5f);
        }
    }
}
