//
// SolidComparison.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Levels.Queries;

/// <summary>A solid's surface as triangles in world space.</summary>
internal readonly record struct Triangle(Double3 A, Double3 B, Double3 C, int Face)
{
    public Double3 AreaVector => Double3.Cross(B - A, C - A) / 2;
}

/// <summary>Measures how two solids lie relative to each other.</summary>
internal static class SolidComparison
{
    /// <summary>The closest points of two surfaces. The same point twice when they cross.</summary>
    public static (Double3 From, Double3 To) Closest(IReadOnlyList<Triangle> first, IReadOnlyList<Triangle> second)
    {
        var best = (From: first[0].A, To: second[0].A);
        var distance = double.PositiveInfinity;

        void Try(Double3 from, Double3 to)
        {
            var candidate = (to - from).LengthSquared;
            if (candidate < distance)
            {
                (best, distance) = ((from, to), candidate);
            }
        }

        // Starting with the triangles nearest to the other solid gives a short distance early, and boxes farther away
        // than that need no closer look.
        var boxes = second.Select(Box).ToArray();
        var whole = boxes.Aggregate((a, b) => (Smaller(a.Min, b.Min), Larger(a.Max, b.Max)));
        foreach (var (s, box, away) in first.Select(s => (s, Box(s), DistanceSquared(Box(s), whole))).OrderBy(item => item.Item3))
        {
            if (away >= distance)
            {
                break;
            }

            for (var i = 0; i < second.Count; i++)
            {
                var t = second[i];
                if (distance <= 1e-12) // They touch; no need to find an even better place.
                {
                    return best;
                }

                if (DistanceSquared(box, boxes[i]) >= distance)
                {
                    continue;
                }

                // The shortest line between two triangles starts or ends in a corner, or joins two edges.
                foreach (var corner in (Double3[])[s.A, s.B, s.C])
                {
                    Try(corner, ClosestOnTriangle(corner, t));
                }

                foreach (var corner in (Double3[])[t.A, t.B, t.C])
                {
                    Try(ClosestOnTriangle(corner, s), corner);
                }

                foreach (var (a, b) in ((Double3, Double3)[])[(s.A, s.B), (s.B, s.C), (s.C, s.A)])
                {
                    if (Crossing(a, b, t) is { } through)
                    {
                        Try(through, through);
                    }

                    foreach (var (c, d) in ((Double3, Double3)[])[(t.A, t.B), (t.B, t.C), (t.C, t.A)])
                    {
                        var (from, to) = ClosestOnLines(a, b, c, d);
                        Try(from, to);
                    }
                }

                foreach (var (c, d) in ((Double3, Double3)[])[(t.A, t.B), (t.B, t.C), (t.C, t.A)])
                {
                    if (Crossing(c, d, s) is { } through)
                    {
                        Try(through, through);
                    }
                }
            }
        }

        return best;
    }

    /// <summary>Where the line from a to b goes through a triangle, or null.</summary>
    public static Double3? Crossing(Double3 a, Double3 b, Triangle t)
    {
        var normal = t.AreaVector;
        var (before, after) = (Double3.Dot(normal, a - t.A), Double3.Dot(normal, b - t.A));
        if (before > 0 == after > 0 || before == after)
        {
            return null;
        }

        var point = a + (b - a) * (before / (before - after));
        return IsInside(point, t, normal) ? point : null;
    }

    public static bool IsInside(Double3 point, Triangle t, Double3 normal)
    {
        // A tiny margin, so that a ray through the shared edge of two triangles always hits one of them.
        var margin = -1e-9 * normal.LengthSquared;
        return Double3.Dot(normal, Double3.Cross(t.B - t.A, point - t.A)) >= margin
               && Double3.Dot(normal, Double3.Cross(t.C - t.B, point - t.B)) >= margin
               && Double3.Dot(normal, Double3.Cross(t.A - t.C, point - t.C)) >= margin;
    }

    private static Double3 ClosestOnTriangle(Double3 point, Triangle t)
    {
        var normal = t.AreaVector;
        if (normal.LengthSquared > 0)
        {
            var below = point - normal * (Double3.Dot(normal, point - t.A) / normal.LengthSquared);
            if (IsInside(below, t, normal))
            {
                return below;
            }
        }

        // Outside: the closest point is on one of the edges.
        return ((Double3[])[OnLine(t.A, t.B), OnLine(t.B, t.C), OnLine(t.C, t.A)]).MinBy(p => (p - point).LengthSquared);

        Double3 OnLine(Double3 a, Double3 b)
        {
            var along = b - a;
            var length = along.LengthSquared;
            return length <= 0 ? a : a + along * Math.Clamp(Double3.Dot(point - a, along) / length, 0, 1);
        }
    }

    private static (Double3, Double3) ClosestOnLines(Double3 a, Double3 b, Double3 c, Double3 d)
    {
        var (u, v, w) = (b - a, d - c, a - c);
        var (uu, uv, vv) = (Double3.Dot(u, u), Double3.Dot(u, v), Double3.Dot(v, v));
        var (uw, vw) = (Double3.Dot(u, w), Double3.Dot(v, w));
        var determinant = uu * vv - uv * uv;
        var s = determinant > 1e-12 * uu * vv ? Math.Clamp((uv * vw - vv * uw) / determinant, 0, 1) : 0;
        var t = vv > 0 ? (uv * s + vw) / vv : 0;
        if (t is < 0 or > 1)
        {
            t = Math.Clamp(t, 0, 1);
            s = uu > 0 ? Math.Clamp((uv * t - uw) / uu, 0, 1) : 0;
        }

        return (a + u * s, c + v * t);
    }

    private static (Double3 Min, Double3 Max) Box(Triangle t)
    {
        return (Smaller(t.A, Smaller(t.B, t.C)), Larger(t.A, Larger(t.B, t.C)));
    }

    private static Double3 Smaller(Double3 a, Double3 b)
    {
        return new Double3(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z));
    }

    private static Double3 Larger(Double3 a, Double3 b)
    {
        return new Double3(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Max(a.Z, b.Z));
    }

    private static double DistanceSquared((Double3 Min, Double3 Max) a, (Double3 Min, Double3 Max) b)
    {
        return Larger(Double3.Zero, Larger(a.Min - b.Max, b.Min - a.Max)).LengthSquared;
    }
}
