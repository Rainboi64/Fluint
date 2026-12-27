//
// SolidTriangulator.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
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
///     Cutting one off changes only its two neighbours, and a corner that was in the way of another ear stays in its way
///     until it is cut off itself. Remembering both keeps a face with a hundred holes quick.
/// </remarks>
public sealed class SolidTriangulator : ISolidTriangulator
{
    // A wall with many windows has a side with hundreds of corners. It takes long, and the views, the checks and the exports all ask for it.
    private const int Large = 24;

    // Of large faces only, for as long as somebody has the solid, which never changes.
    private readonly ConditionalWeakTable<Solid, ConcurrentDictionary<int, int[]>> _known = [];

    public int[] Triangulate(ReadOnlySpan<Double2> polygon)
    {
        var remaining = new List<int>(polygon.Length);
        for (var i = 0; i < polygon.Length; i++)
        {
            remaining.Add(i);
        }

        var ears = new Ear[polygon.Length];
        var isGone = new bool[polygon.Length];
        var triangles = new List<int>((polygon.Length - 2) * 3);
        while (remaining.Count > 3)
        {
            var ear = FindEar(polygon, remaining, ears, isGone);
            if (ear < 0)
            {
                // Either only a straight line is left (nothing to draw), or the outline crosses itself.
                ear = MostConvex(polygon, remaining);
            }

            Emit(polygon, triangles, remaining, ear);
            isGone[remaining[ear]] = true;
            ears[remaining[(ear + remaining.Count - 1) % remaining.Count]] = default;
            ears[remaining[(ear + 1) % remaining.Count]] = default;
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

        return corners.Length >= Large && solid.TryGetFace(face.Id, out var own) && ReferenceEquals(own, face)
            ? _known.GetOrCreateValue(solid).GetOrAdd(face.Id, _ => Cut(corners)) : Cut(corners);

        int[] Cut(Double3[] outline)
        {
            return Triangulate(PolygonMath.Flatten(outline, PolygonMath.AreaVector(outline).Normalized()));
        }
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

    private static int FindEar(ReadOnlySpan<Double2> polygon, List<int> remaining, Ear[] ears, bool[] isGone)
    {
        var best = -1;
        var bestShape = 0.0;
        for (var i = 0; i < remaining.Count; i++)
        {
            ref var ear = ref ears[remaining[i]];
            if (!ear.IsKnown)
            {
                ear = new Ear(true, Shape(polygon[remaining[(i + remaining.Count - 1) % remaining.Count]], polygon[remaining[i]],
                    polygon[remaining[(i + 1) % remaining.Count]]), null);
            }

            if (ear.Shape <= 1e-9 || ear.Shape <= bestShape * (1 + 1e-9))
            {
                continue; // Not a corner that sticks out, or no better than what was found.
            }

            if (ear.InTheWay is not { } corner || (corner >= 0 && isGone[corner]))
            {
                ear = ear with { InTheWay = InTheWay(polygon, remaining, i) };
            }

            if (ear.InTheWay < 0)
            {
                best = i;
                bestShape = ear.Shape;
            }
        }

        return best;
    }

    /// <returns>A corner that lies in the triangle at a corner, or -1.</returns>
    private static int InTheWay(ReadOnlySpan<Double2> polygon, List<int> remaining, int i)
    {
        var a = polygon[remaining[(i + remaining.Count - 1) % remaining.Count]];
        var b = polygon[remaining[i]];
        var c = polygon[remaining[(i + 1) % remaining.Count]];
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
                return index;
            }
        }

        return -1;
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

    /// <param name="IsKnown">False until it was looked at, and again when a neighbour is gone.</param>
    /// <param name="Shape">How well shaped the triangle at this corner is.</param>
    /// <param name="InTheWay">A corner that lies in it, -1 when there is none, null when nobody has looked.</param>
    private readonly record struct Ear(bool IsKnown, double Shape, int? InTheWay);
}
