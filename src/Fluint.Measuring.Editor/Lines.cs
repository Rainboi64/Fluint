//
// Lines.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI.Panels;

namespace Fluint.Measuring.Editor;

/// <summary>Lines on the screen: without end, dashed, and how far away the mouse is.</summary>
internal static class Lines
{
    // In metres. Farther than anybody builds, and near enough for floats.
    private const float Far = 5000;

    /// <summary>The part of a line without end that is in the view, in its points, or null when nothing is.</summary>
    public static (Vector2 From, Vector2 To)? InView(MapView view, Vector3 at, Vector3 way)
    {
        // Around the place that is looked at, because the guide can begin anywhere.
        var near = at + way * Vector3.Dot(view.Camera.Target - at, way);
        return InView(view, near - way * Far, near + way * Far, 0);
    }

    /// <summary>The part of a line that is in the view and a little around it.</summary>
    public static (Vector2 From, Vector2 To)? InView(MapView view, Vector3 from, Vector3 to, float around)
    {
        if (!view.ClipToFront(ref from, ref to))
        {
            return null;
        }

        return Clip(view.ToScreen(from), view.ToScreen(to), new Vector2(-around, -around), view.Size + new Vector2(around, around));
    }

    private static (Vector2 From, Vector2 To)? Clip(Vector2 from, Vector2 to, Vector2 min, Vector2 max)
    {
        // In doubles: the ends can be millions of points away.
        var (x, y, dx, dy) = ((double)from.X, (double)from.Y, (double)to.X - from.X, (double)to.Y - from.Y);
        var (enter, leave) = (0.0, 1.0);
        foreach (var (step, room) in (ReadOnlySpan<(double, double)>)[(-dx, x - min.X), (dx, max.X - x), (-dy, y - min.Y), (dy, max.Y - y)])
        {
            if (step == 0)
            {
                if (room < 0)
                {
                    return null;
                }

                continue;
            }

            if (step < 0)
            {
                enter = Math.Max(enter, room / step);
            }
            else
            {
                leave = Math.Min(leave, room / step);
            }
        }

        return enter >= leave || double.IsNaN(enter) || double.IsNaN(leave) ? null
            : (new Vector2((float)(x + dx * enter), (float)(y + dy * enter)), new Vector2((float)(x + dx * leave), (float)(y + dy * leave)));
    }

    /// <summary>A dashed line between two points that are both in the view.</summary>
    public static void Dashed(ICanvas canvas, Vector2 from, Vector2 to, CanvasColor color, float width, float dash, float gap)
    {
        var length = Vector2.Distance(from, to);
        if (!(length > 0.5f))
        {
            return;
        }

        var way = (to - from) / length;
        for (var at = 0f; at < length; at += dash + gap)
        {
            canvas.Line(from + way * at, from + way * Math.Min(at + dash, length), color, width);
        }
    }

    public static float DistanceTo(Vector2 point, Vector2 from, Vector2 to)
    {
        var way = to - from;
        var part = way.LengthSquared() > 0 ? Math.Clamp(Vector2.Dot(point - from, way) / way.LengthSquared(), 0, 1) : 0;
        return Vector2.Distance(point, from + way * part);
    }

    /// <summary>The direction among several that goes on the screen where the mouse has gone.</summary>
    public static Vector3 Best(MapView view, Vector3 at, IReadOnlyList<Vector3> ways, Vector2 moved)
    {
        var (best, most) = (ways[0], float.NegativeInfinity);
        foreach (var way in ways)
        {
            var step = view.MetresPerPoint(at) * 30;
            if (!view.TryToScreen(at, out var here) || !view.TryToScreen(at + way * step, out var there))
            {
                continue;
            }

            var shown = there - here;
            var length = shown.Length();
            // One that points at the viewer is short on the screen, and a small movement would be many metres.
            var fits = length < 2 ? 0 : Vector2.Dot(shown / length, Vector2.Normalize(moved)) * Math.Min(length / 15, 1);
            if (Math.Abs(fits) > most)
            {
                (best, most) = (fits < 0 ? -way : way, Math.Abs(fits));
            }
        }

        return best;
    }

    /// <summary>The axes of the world at right angles to a direction, or as near to that as it is possible.</summary>
    public static List<Vector3> Across(Vector3 way)
    {
        var found = new List<Vector3>();
        foreach (var axis in (ReadOnlySpan<Vector3>)[Vector3.UnitY, Vector3.UnitX, Vector3.UnitZ])
        {
            var side = axis - way * Vector3.Dot(axis, way);
            if (side.Length() > 0.3f)
            {
                side = Vector3.Normalize(side);
                if (!found.Exists(other => Math.Abs(Vector3.Dot(other, side)) > 0.999f))
                {
                    found.Add(side);
                }
            }
        }

        return found;
    }

    /// <summary>Where the mouse is on a plane, or null when it looks along it.</summary>
    public static Vector3? OnPlane(MapView view, Vector2 pointer, Vector3 point, Vector3 normal)
    {
        var ray = view.RayAt(pointer);
        var steep = Vector3.Dot(ray.Direction, normal);
        if (Math.Abs(steep) < 0.02f)
        {
            return null;
        }

        var away = Vector3.Dot(point - ray.Origin, normal) / steep;
        return view.IsFlat || away > 0 ? ray.At(away) : null;
    }
}
