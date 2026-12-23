//
// SolidTriangulator.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Levels.Queries;

/// <summary>
///     Cuts polygons into triangles by <i>ear clipping</i>, which is right for concave polygons too.
/// </summary>
/// <remarks>
///     An "ear" is a corner whose two neighbours can be joined by a line inside the polygon. Every simple polygon
///     has at least two; cut one off, and repeat with what is left. The simpler triangle <i>fan</i> from corner 0
///     draws triangles outside of an L-shaped face. Of all ears the one with the best-shaped triangle is taken,
///     because long thin triangles light and interpolate badly. The result only depends on the input.
/// </remarks>
public sealed class SolidTriangulator : ISolidTriangulator
{
    public int[] Triangulate(ReadOnlySpan<Double2> polygon)
    {
        var remaining = new List<int>(polygon.Length);
        for (var i = 0; i < polygon.Length; i++)
        {
            remaining.Add(i);
        }

        var triangles = new List<int>((polygon.Length - 2) * 3);
        while (remaining.Count > 3)
        {
            var ear = FindEar(polygon, remaining);
            if (ear < 0)
            {
                // Either only a straight line is left (nothing to draw), or the outline crosses itself.
                ear = MostConvex(polygon, remaining);
            }

            Emit(polygon, triangles, remaining, ear);
            remaining.RemoveAt(ear);
        }

        if (remaining.Count == 3)
        {
            Emit(polygon, triangles, remaining, 1);
        }

        return triangles.ToArray();
    }

    public int[] Triangulate(Solid solid, SolidFace face)
    {
        var corners = solid.Corners(face);
        if (corners.Length == 3)
        {
            return [0, 1, 2];
        }

        return Triangulate(PolygonMath.Flatten(corners, PolygonMath.AreaVector(corners).Normalized()));
    }

    private static void Emit(ReadOnlySpan<Double2> polygon, List<int> triangles, List<int> remaining, int ear)
    {
        var a = remaining[(ear + remaining.Count - 1) % remaining.Count];
        var b = remaining[ear];
        var c = remaining[(ear + 1) % remaining.Count];
        if (Math.Abs(Double2.Turn(polygon[a], polygon[b], polygon[c])) > 1e-12)
        {
            triangles.Add(a);
            triangles.Add(b);
            triangles.Add(c);
        }
    }

    private static int FindEar(ReadOnlySpan<Double2> polygon, List<int> remaining)
    {
        var best = -1;
        var bestShape = 0.0;
        for (var i = 0; i < remaining.Count; i++)
        {
            var a = polygon[remaining[(i + remaining.Count - 1) % remaining.Count]];
            var b = polygon[remaining[i]];
            var c = polygon[remaining[(i + 1) % remaining.Count]];
            var shape = Shape(a, b, c);
            if (shape <= 1e-9 || shape <= bestShape * (1 + 1e-9))
            {
                continue; // Not a corner that sticks out, or no better than what was found.
            }

            var empty = true;
            foreach (var index in remaining)
            {
                var p = polygon[index];

                // Holes are joined to the outline by a double line, so a corner can appear twice.
                if (p == a || p == b || p == c)
                {
                    continue;
                }

                if (Double2.Turn(a, b, p) >= -1e-12 && Double2.Turn(b, c, p) >= -1e-12
                                                    && Double2.Turn(c, a, p) >= -1e-12)
                {
                    empty = false;
                    break;
                }
            }

            if (empty)
            {
                best = i;
                bestShape = shape;
            }
        }

        return best;
    }

    // Area relative to the longest side squared: the largest for an equilateral triangle, 0 for a line,
    // negative for a corner that points inwards.
    private static double Shape(Double2 a, Double2 b, Double2 c)
    {
        var longest = Math.Max(Squared(b - a), Math.Max(Squared(c - b), Squared(a - c)));
        return longest <= 0 ? 0 : Double2.Turn(a, b, c) / longest;

        static double Squared(Double2 v)
        {
            return v.X * v.X + v.Y * v.Y;
        }
    }

    private static int MostConvex(ReadOnlySpan<Double2> polygon, List<int> remaining)
    {
        var best = 0;
        var bestTurn = double.NegativeInfinity;
        for (var i = 0; i < remaining.Count; i++)
        {
            var turn = Double2.Turn(polygon[remaining[(i + remaining.Count - 1) % remaining.Count]],
                polygon[remaining[i]], polygon[remaining[(i + 1) % remaining.Count]]);
            if (turn > bestTurn)
            {
                (best, bestTurn) = (i, turn);
            }
        }

        return best;
    }
}
