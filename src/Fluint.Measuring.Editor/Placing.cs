//
// Placing.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Measuring;

namespace Fluint.Measuring.Editor;

/// <summary>Where the line of a dimension goes that follows the mouse, and which part of the distance is meant there.</summary>
internal static class Placing
{
    // How near the mouse has to be to the line of another dimension to go on in line with it, in points.
    private const float Reach = 8;

    /// <summary>The ways to measure that are meant where the mouse is, the most likely first. Not all of them have to be possible.</summary>
    public static IReadOnlyList<DimensionWay> WaysAt(MapView view, Vector2 pointer, Pointed from, Pointed? to)
    {
        var seen = !view.IsFlat ? DimensionWay.Straight : view.Depth switch { LevelAxis.Y => DimensionWay.Top, LevelAxis.Z => DimensionWay.Front, _ => DimensionWay.Side };
        List<DimensionWay> ways = [];
        if (to != null && from.Kind == PointedKind.Point && to.Kind == PointedKind.Point && PlaneOf(view, from.At, to.At) is var (u, v) && Lines.OnPlane(view, pointer, from.At, Unit(3 - u - v)) is { } mouse)
        {
            // Pulled out to the side of both points: only what is between them in that direction counts.
            var (isInU, isInV) = (IsBetween(u), IsBetween(v));
            if (isInU != isInV && Math.Abs(from.At[u] - to.At[u]) > 1e-4f && Math.Abs(from.At[v] - to.At[v]) > 1e-4f)
            {
                ways.Add(DimensionWay.X + (isInU ? u : v));
            }

            bool IsBetween(int axis)
            {
                return mouse[axis] >= Math.Min(from.At[axis], to.At[axis]) && mouse[axis] <= Math.Max(from.At[axis], to.At[axis]);
            }
        }

        ways.Add(DimensionWay.Straight);
        if (seen != DimensionWay.Straight)
        {
            ways.Add(seen);
        }

        return ways;
    }

    // The two axes of the plane that both points are in, as it is seen.
    private static (int U, int V)? PlaneOf(MapView view, Vector3 from, Vector3 to)
    {
        var (across, most) = (-1, 0f);
        for (var axis = 0; axis < 3; axis++)
        {
            var towards = Math.Abs(Vector3.Dot(view.Forward, Unit(axis)));
            if ((view.IsFlat || Math.Abs(from[axis] - to[axis]) < 1e-3f) && towards > most)
            {
                (across, most) = (axis, towards);
            }
        }

        return across switch { 0 => (1, 2), 1 => (0, 2), 2 => (0, 1), _ => null };
    }

    private static Vector3 Unit(int axis)
    {
        return axis switch { 0 => Vector3.UnitX, 1 => Vector3.UnitY, _ => Vector3.UnitZ };
    }

    /// <summary>What to give as the place of the line, or null when the mouse says nothing about it.</summary>
    /// <param name="view">Where the mouse is.</param>
    /// <param name="pointer">In the view.</param>
    /// <param name="reading">The dimension with any place.</param>
    /// <param name="step">The grid, or 0.</param>
    /// <param name="others">The other dimensions. It keeps in line with them.</param>
    public static Vector3? AsideAt(MapView view, Vector2 pointer, DimensionReading reading, float step, IEnumerable<DimensionReading> others)
    {
        var middle = reading.Middle.ToVector3();
        if (reading.Kind != DimensionKind.Distance && !reading.IsLost)
        {
            var center = reading.Center.ToVector3();
            var axis = reading.Kind == DimensionKind.Circle ? reading.Axis : Double3.Cross(reading.LineFrom - reading.Center, reading.LineTo - reading.Center).Normalized();
            if (Lines.OnPlane(view, pointer, center, axis.ToVector3()) is not { } on || Vector3.Distance(on, center) is not (> 1e-3f and var far))
            {
                return null;
            }

            if (!view.IsFlat && view.TryToScreen(center, out var seen))
            {
                // Seen flat, the plane of a circle goes far away within a few points. The line stays about as long as it looks.
                far = Math.Min(far, 2 * Vector2.Distance(seen, pointer) * view.MetresPerPoint(center));
            }

            var snapped = step > 0 && reading.Kind == DimensionKind.Angle ? Math.Max(MathF.Round(far / step) * step, step) : far;
            return Vector3.Normalize(on - center) * snapped;
        }

        var way = (reading.LineTo - reading.LineFrom).Normalized().ToVector3();
        if (way == Vector3.Zero)
        {
            return null;
        }

        var normal = view.Forward;
        if (!view.IsFlat)
        {
            foreach (var candidate in Lines.Across(way))
            {
                normal = normal == view.Forward || Math.Abs(Vector3.Dot(candidate, view.Forward)) > Math.Abs(Vector3.Dot(normal, view.Forward)) + 1e-3f ? candidate : normal;
            }
        }

        var outwards = Vector3.Cross(normal, way);
        if (outwards.Length() < 1e-3f || Lines.OnPlane(view, pointer, middle, normal) is not { } mouse)
        {
            return null;
        }

        outwards = Vector3.Normalize(outwards);
        var away = Vector3.Dot(mouse - middle, outwards);
        var reach = Reach * view.MetresPerPoint(middle + outwards * away);
        float? inLine = null;
        foreach (var other in others)
        {
            if (other.Kind != DimensionKind.Distance || Math.Abs(Double3.Dot((other.LineTo - other.LineFrom).Normalized(), way)) < 0.9999)
            {
                continue;
            }

            var from = other.LineFrom.ToVector3() - middle;
            var there = Vector3.Dot(from, outwards);
            if (Math.Abs(there - away) < reach && (view.IsFlat || Math.Abs(Vector3.Dot(from, normal)) < 1e-3f))
            {
                (inLine, reach) = (there, Math.Abs(there - away));
            }
        }

        return outwards * (inLine ?? Snapped(middle, outwards, away, step));
    }

    // Along an axis of the world the line is on the grid, otherwise its distance is.
    private static float Snapped(Vector3 middle, Vector3 way, float away, float step)
    {
        if (step <= 0)
        {
            return away;
        }

        var start = 0f;
        for (var axis = 0; axis < 3; axis++)
        {
            start = Math.Abs(way[axis]) > 0.9999f ? middle[axis] * way[axis] : start;
        }

        return MathF.Round((start + away) / step) * step - start;
    }
}
