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
    /// <summary>
    ///     The volume two closed solids share. Exact also for concave ones.
    /// </summary>
    /// <remarks>
    ///     Each triangle and one fixed point span a tetrahedron. Added up with their signs they make up exactly the
    ///     solid, whatever its shape (see <see cref="Solid.SignedVolume" />). So the volume the solids share is the
    ///     signed sum of what each tetrahedron of the first shares with each of the second, and those are convex and
    ///     easy to cut.
    /// </remarks>
    public static double SharedVolume(IReadOnlyList<Triangle> first, IReadOnlyList<Triangle> second)
    {
        var secondTetrahedra = Tetrahedra(second);
        var total = 0.0;
        foreach (var a in Tetrahedra(first))
        {
            foreach (var b in secondTetrahedra)
            {
                if (a.Min.X < b.Max.X && b.Min.X < a.Max.X && a.Min.Y < b.Max.Y && b.Min.Y < a.Max.Y
                    && a.Min.Z < b.Max.Z && b.Min.Z < a.Max.Z)
                {
                    total += a.Sign * b.Sign * ConvexVolume.Shared(a.Corners, b.Corners);
                }
            }
        }

        // A solid that faces inwards has only negative signs; the volume is the same.
        return Math.Abs(total);
    }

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

        foreach (var s in first)
        {
            foreach (var t in second)
            {
                if (distance <= 0)
                {
                    return best;
                }

                if (BoxDistanceSquared(s, t) >= distance)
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

    private static double BoxDistanceSquared(Triangle s, Triangle t)
    {
        var sum = 0.0;
        for (var axis = 0; axis < 3; axis++)
        {
            var (sMin, sMax) = (Math.Min(s.A[axis], Math.Min(s.B[axis], s.C[axis])), Math.Max(s.A[axis], Math.Max(s.B[axis], s.C[axis])));
            var (tMin, tMax) = (Math.Min(t.A[axis], Math.Min(t.B[axis], t.C[axis])), Math.Max(t.A[axis], Math.Max(t.B[axis], t.C[axis])));
            var apart = Math.Max(0, Math.Max(sMin - tMax, tMin - sMax));
            sum += apart * apart;
        }

        return sum;
    }

    /// <remarks>
    ///     A solid can consist of many pieces, such as the posts of a railing. Each gets a tip of its own: with one for
    ///     all, the tetrahedra would reach across the whole solid and nearly all of them would have to be compared.
    /// </remarks>
    private static List<Tetrahedron> Tetrahedra(IReadOnlyList<Triangle> triangles)
    {
        return Pieces(triangles).SelectMany(piece => Tetrahedra(piece, piece[0].A)).ToList();
    }

    /// <summary>Splits a surface into parts that have no corner in common.</summary>
    internal static List<List<Triangle>> Pieces(IReadOnlyList<Triangle> triangles)
    {
        // Every corner points to another one of its piece, or to itself when it stands for the piece ("union-find").
        var parents = new Dictionary<Double3, Double3>();
        foreach (var t in triangles)
        {
            parents[Find(t.B)] = Find(t.A);
            parents[Find(t.C)] = Find(t.A);
        }

        return triangles.GroupBy(t => Find(t.A)).Select(group => group.ToList()).ToList();

        Double3 Find(Double3 corner)
        {
            parents.TryAdd(corner, corner);
            while (parents[corner] != corner)
            {
                corner = parents[corner] = parents[parents[corner]];
            }

            return corner;
        }
    }

    private static List<Tetrahedron> Tetrahedra(List<Triangle> triangles, Double3 tip)
    {
        var result = new List<Tetrahedron>();
        foreach (var triangle in triangles)
        {
            var volume = Double3.Dot(triangle.A - tip, triangle.AreaVector);
            if (Math.Abs(volume) < 1e-12)
            {
                continue;
            }

            // Bring all of them into the same winding; the sign is kept separately.
            Double3[] corners = volume > 0
                ? [tip, triangle.A, triangle.B, triangle.C]
                : [tip, triangle.A, triangle.C, triangle.B];
            result.Add(new Tetrahedron(corners, Math.Sign(volume),
                new Double3(corners.Min(p => p.X), corners.Min(p => p.Y), corners.Min(p => p.Z)),
                new Double3(corners.Max(p => p.X), corners.Max(p => p.Y), corners.Max(p => p.Z))));
        }

        return result;
    }

    private sealed record Tetrahedron(Double3[] Corners, int Sign, Double3 Min, Double3 Max);
}

/// <summary>Cuts a convex body down with planes and measures what is left.</summary>
internal static class ConvexVolume
{
    // The faces of a tetrahedron [tip, a, b, c] whose far side a, b, c looks away from the tip.
    private static readonly int[][] Sides = [[1, 2, 3], [0, 2, 1], [0, 3, 2], [0, 1, 3]];

    public static double Shared(Double3[] first, Double3[] second)
    {
        var faces = Sides.Select(side => side.Select(i => first[i]).ToList()).ToList();
        foreach (var side in Sides)
        {
            var (a, b, c) = (second[side[0]], second[side[1]], second[side[2]]);
            CutOff(faces, SolidPlane.FromPointNormal(a, Double3.Cross(b - a, c - a)));
            if (faces.Count < 4)
            {
                return 0;
            }
        }

        var origin = faces[0][0];
        return Math.Max(0, faces.Sum(face =>
            Double3.Dot(face[0] - origin, PolygonMath.AreaVector([.. face]))) / 3);
    }

    /// <summary>Removes what is in front of the plane and closes the body again.</summary>
    private static void CutOff(List<List<Double3>> faces, SolidPlane plane)
    {
        const double margin = 1e-10;
        if (faces.All(face => face.All(point => plane.DistanceTo(point) <= margin)))
        {
            return;
        }

        var rim = new List<Double3>();
        for (var i = faces.Count - 1; i >= 0; i--)
        {
            var kept = new List<Double3>();
            var face = faces[i];
            for (var j = 0; j < face.Count; j++)
            {
                var (here, next) = (face[j], face[(j + 1) % face.Count]);
                var (from, to) = (plane.DistanceTo(here), plane.DistanceTo(next));
                if (from <= margin)
                {
                    kept.Add(here);
                    if (from >= -margin)
                    {
                        rim.Add(here);
                    }
                }

                if ((from > margin && to < -margin) || (from < -margin && to > margin))
                {
                    var crossing = here + (next - here) * (from / (from - to));
                    kept.Add(crossing);
                    rim.Add(crossing);
                }
            }

            if (kept.Count >= 3)
            {
                faces[i] = kept;
            }
            else
            {
                faces.RemoveAt(i);
            }
        }

        if (faces.Count == 0 || rim.Count < 3)
        {
            return;
        }

        // The body is convex, so its cut surface is too: going around the middle by angle gives the outline.
        var middle = PolygonMath.Center([.. rim]);
        var (u, v) = PolygonMath.PlaneAxes(plane.Normal);
        faces.Add(rim.OrderBy(p => Math.Atan2(Double3.Dot(p - middle, v), Double3.Dot(p - middle, u))).ToList());
    }
}
