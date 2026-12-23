//
// PolygonWithHoles.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Levels.Operations.Geometry;

/// <summary>Divides a polygon that has holes into convex polygons without holes, adding no vertices.</summary>
internal static class PolygonWithHoles
{
    /// <param name="outline">Vertex ids, counter-clockwise about <paramref name="normal" />.</param>
    /// <param name="holes">Vertex ids, clockwise.</param>
    /// <param name="positions">Where the vertices are.</param>
    /// <param name="normal">The direction the polygon faces.</param>
    /// <param name="triangulator">Makes the first division, which is then simplified.</param>
    public static List<List<int>> Divide(List<int> outline, List<List<int>> holes, Dictionary<int, Double3> positions,
        Double3 normal, ISolidTriangulator triangulator)
    {
        var (u, v) = PolygonMath.PlaneAxes(normal);
        var origin = positions[outline[0]];
        Double2 Flat(int vertex)
        {
            var offset = positions[vertex] - origin;
            return new Double2(Double3.Dot(offset, u), Double3.Dot(offset, v));
        }

        // Join each hole to the outline by walking to it, around it and back along the same line. The hole that
        // reaches furthest right goes first, so that its line cannot cross a hole that is still waiting.
        var loop = new List<int>(outline);
        foreach (var hole in holes.OrderByDescending(hole => hole.Max(vertex => Flat(vertex).X)))
        {
            var bridge = FindBridge(loop, hole, holes, Flat);
            var joined = loop.GetRange(0, bridge.Outline + 1);
            for (var i = 0; i <= hole.Count; i++)
            {
                joined.Add(hole[(bridge.Hole + i) % hole.Count]);
            }

            joined.AddRange(loop.GetRange(bridge.Outline, loop.Count - bridge.Outline));
            loop = joined;
        }

        var triangles = triangulator.Triangulate(loop.Select(Flat).ToArray());
        var pieces = new List<List<int>>();
        for (var i = 0; i < triangles.Length; i += 3)
        {
            pieces.Add([loop[triangles[i]], loop[triangles[i + 1]], loop[triangles[i + 2]]]);
        }

        MergeConvex(pieces, Flat);
        return pieces;
    }

    private static (int Outline, int Hole) FindBridge(List<int> loop, List<int> hole, List<List<int>> holes,
        Func<int, Double2> flat)
    {
        // The shortest line between a corner of the hole and one of the outline that touches nothing else.
        var candidates = from o in Enumerable.Range(0, loop.Count)
            from h in Enumerable.Range(0, hole.Count)
            let d = flat(loop[o]) - flat(hole[h])
            orderby d.X * d.X + d.Y * d.Y, o, h
            select (Outline: o, Hole: h);
        var rings = holes.Append(loop).ToArray();
        foreach (var candidate in candidates)
        {
            var (a, b) = (flat(loop[candidate.Outline]), flat(hole[candidate.Hole]));
            if (!rings.Any(ring => Blocks(ring, a, b, flat)) && LeavesInwards(loop, candidate.Outline, b, flat))
            {
                return candidate;
            }
        }

        return (0, 0);
    }

    private static bool Blocks(List<int> ring, Double2 a, Double2 b, Func<int, Double2> flat)
    {
        for (var i = 0; i < ring.Count; i++)
        {
            var (c, d) = (flat(ring[i]), flat(ring[(i + 1) % ring.Count]));
            if (c == a || c == b || d == a || d == b)
            {
                continue;
            }

            if (Double2.Turn(a, b, c) * Double2.Turn(a, b, d) <= 0 && Double2.Turn(c, d, a) * Double2.Turn(c, d, b) <= 0)
            {
                return true;
            }
        }

        return false;
    }

    // An outline that was already joined to a hole visits some corners twice, with different surroundings. The
    // line must start from the visit whose inside it goes into.
    private static bool LeavesInwards(List<int> loop, int index, Double2 target, Func<int, Double2> flat)
    {
        var before = flat(loop[(index + loop.Count - 1) % loop.Count]);
        var here = flat(loop[index]);
        var after = flat(loop[(index + 1) % loop.Count]);
        var leftOfIncoming = Double2.Turn(before, here, target) > 0;
        var leftOfOutgoing = Double2.Turn(here, after, target) > 0;
        return Double2.Turn(before, here, after) >= 0
            ? leftOfIncoming && leftOfOutgoing
            : leftOfIncoming || leftOfOutgoing;
    }

    // Take away the line between two pieces as long as what remains is convex (Hertel and Mehlhorn's method).
    private static void MergeConvex(List<List<int>> pieces, Func<int, Double2> flat)
    {
        var merged = true;
        while (merged)
        {
            merged = false;
            for (var i = 0; i < pieces.Count && !merged; i++)
            {
                for (var j = i + 1; j < pieces.Count && !merged; j++)
                {
                    if (Join(pieces[i], pieces[j]) is { } joined
                        && PolygonMath.IsConvex(joined.Select(flat).ToArray()))
                    {
                        pieces[i] = joined;
                        pieces.RemoveAt(j);
                        merged = true;
                    }
                }
            }
        }
    }

    private static List<int>? Join(List<int> first, List<int> second)
    {
        for (var i = 0; i < first.Count; i++)
        {
            var (from, to) = (first[i], first[(i + 1) % first.Count]);
            for (var j = 0; j < second.Count; j++)
            {
                if (second[j] != to || second[(j + 1) % second.Count] != from)
                {
                    continue;
                }

                var joined = new List<int>();
                for (var k = 0; k < first.Count; k++)
                {
                    joined.Add(first[(i + 1 + k) % first.Count]);
                }

                for (var k = 2; k < second.Count; k++)
                {
                    joined.Add(second[(j + k) % second.Count]);
                }

                return joined.Distinct().Count() == joined.Count ? joined : null;
            }
        }

        return null;
    }
}
