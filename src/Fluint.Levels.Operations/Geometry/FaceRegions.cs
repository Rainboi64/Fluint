//
// FaceRegions.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Levels.Operations.Geometry;

/// <summary>
///     Goes back and forth between the two ways to describe a flat area: by the directed edges around it (the area is
///     on the left of each) and by the outlines of faces.
/// </summary>
/// <remarks>
///     Edges are the convenient form for calculating. Two areas are joined by putting their edges together: where they
///     touch, both have the same edge in opposite directions, and those two cancel out. What remains is the edge of the
///     joined area, holes included.
/// </remarks>
internal static class FaceRegions
{
    public static IEnumerable<(int From, int To)> EdgesOf(IReadOnlyList<int> loop)
    {
        for (var i = 0; i < loop.Count; i++)
        {
            yield return (loop[i], loop[(i + 1) % loop.Count]);
        }
    }

    /// <summary>Turns the edges around one or more flat areas into outlines for faces, the largest area first.</summary>
    /// <param name="edges">With the area on their left, in any order.</param>
    /// <param name="positions">Where the vertices are.</param>
    /// <param name="normal">The direction the area faces.</param>
    /// <returns>One outline per connected area. Holes are joined to it by bridges.</returns>
    public static List<List<int>> ToOutlines(IEnumerable<(int From, int To)> edges, IReadOnlyDictionary<int, Double3> positions,
        Double3 normal)
    {
        return ToAreas(edges, positions, normal).Select(area => Join(area.Outline, area.Holes, positions, normal)).ToList();
    }

    /// <summary>Like <see cref="ToOutlines" />, but with each area's holes kept apart.</summary>
    public static List<(List<int> Outline, List<List<int>> Holes)> ToAreas(IEnumerable<(int From, int To)> edges,
        IReadOnlyDictionary<int, Double3> positions, Double3 normal)
    {
        return ToCells(Cancel(edges), positions, normal);
    }

    /// <summary>
    ///     Like <see cref="ToAreas" />, but an edge that is there in both directions is a cut: the areas on its two sides are not
    ///     joined.
    /// </summary>
    public static List<(List<int> Outline, List<List<int>> Holes)> ToCells(IEnumerable<(int From, int To)> edges,
        IReadOnlyDictionary<int, Double3> positions, Double3 normal)
    {
        var outlines = new List<(List<int> Loop, double Area)>();
        var holes = new List<(List<int> Loop, double Area)>();
        foreach (var loop in TraceLoops(edges, positions, normal))
        {
            var area = Double3.Dot(PolygonMath.AreaVector(Points(loop, positions)), normal);
            (area > 0 ? outlines : holes).Add((loop, Math.Abs(area)));
        }

        outlines.Sort((a, b) => b.Area.CompareTo(a.Area));
        var areas = outlines.ConvertAll(outline => (outline.Loop, Holes: new List<List<int>>()));
        foreach (var (hole, size) in holes)
        {
            // The smallest outline around it. There is always one unless the solid was broken before. What a cut has taken out of
            // the middle fills the hole exactly, and is not around it.
            var around = outlines.FindLastIndex(outline => outline.Area > size * (1 + 1e-9));
            var owner = around < 0 ? -1 : areas.FindLastIndex(around, area => IsInside(area.Loop, hole, positions, normal));
            if (owner >= 0)
            {
                areas[owner].Holes.Add(hole);
            }
        }

        return areas;
    }

    /// <summary>Tells the edges around areas that face the way of the normal from those that face the other way.</summary>
    /// <param name="edges">With the area on their left, seen from the side it faces, in any order. The areas do not overlap.</param>
    /// <param name="positions">Where the vertices are.</param>
    /// <param name="normal">Of the plane all of them lie in.</param>
    public static (List<(int From, int To)> Front, List<(int From, int To)> Back) BySide(IEnumerable<(int From, int To)> edges,
        IReadOnlyDictionary<int, Double3> positions, Double3 normal)
    {
        var loops = TraceLoops(Cancel(edges), positions, normal)
            .ConvertAll(loop => (Loop: loop, IsLeft: Double3.Dot(PolygonMath.AreaVector(Points(loop, positions)), normal) > 0));
        var (front, back) = (new List<(int, int)>(), new List<(int, int)>());
        for (var i = 0; i < loops.Count; i++)
        {
            // Around an area that faces the viewer the outline turns left, and around a hole in it to the right. For the back it
            // is the other way round. So what counts is how many areas there are to the left of this outline.
            var around = 0;
            for (var j = 0; j < loops.Count; j++)
            {
                around += i != j && IsInside(loops[j].Loop, loops[i].Loop, positions, normal) ? loops[j].IsLeft ? 1 : -1 : 0;
            }

            (around + (loops[i].IsLeft ? 1 : 0) > 0 ? front : back).AddRange(EdgesOf(loops[i].Loop));
        }

        return (front, back);
    }

    /// <summary>
    ///     Joins holes to an outline: the walk goes to the hole, around it and back along the same line. No vertices
    ///     are added.
    /// </summary>
    /// <param name="outline">Vertex ids, counter-clockwise about <paramref name="normal" />.</param>
    /// <param name="holes">Vertex ids, clockwise.</param>
    /// <param name="positions">Where the vertices are.</param>
    /// <param name="normal">The direction the face looks in.</param>
    /// <returns>
    ///     One outline. A hole that cannot be reached is left out, which leaves the solid open there, so that the
    ///     caller's check finds it.
    /// </returns>
    public static List<int> Join(IReadOnlyList<int> outline, IEnumerable<IReadOnlyList<int>> holes,
        IReadOnlyDictionary<int, Double3> positions, Double3 normal)
    {
        var loop = new List<int>(outline);
        var waiting = holes.ToList();
        if (waiting.Count == 0)
        {
            return loop;
        }

        var (u, v) = PolygonMath.PlaneAxes(normal);
        var origin = positions[outline[0]];
        var known = new Dictionary<int, Double2>();
        Double2 Flat(int vertex)
        {
            if (!known.TryGetValue(vertex, out var point))
            {
                var offset = positions[vertex] - origin;
                known.Add(vertex, point = new Double2(Double3.Dot(offset, u), Double3.Dot(offset, v)));
            }

            return point;
        }

        // How far each corner of a hole is from the outline. With it, only few pairs of corners have to be looked at for a bridge.
        var joined = new HashSet<int>(outline);
        Double2[] around = [.. outline.Select(Flat)];
        var nearest = waiting.ConvertAll(hole => hole.Select(corner => NearestOf(corner, around)).ToArray());
        double NearestOf(int corner, Double2[] to)
        {
            var here = Flat(corner);
            var least = double.PositiveInfinity;
            foreach (var point in to)
            {
                least = Math.Min(least, Squared(point - here));
            }

            return least;
        }

        while (waiting.Count > 0)
        {
            if ((FindTouching(loop, joined, waiting, Flat) ?? FindBridge(loop, waiting, nearest, Flat)) is not { } bridge)
            {
                break;
            }

            var hole = waiting[bridge.Hole];
            waiting.RemoveAt(bridge.Hole);
            nearest.RemoveAt(bridge.Hole);
            joined.UnionWith(hole);
            around = [.. hole.Select(Flat)];
            for (var i = 0; i < waiting.Count; i++)
            {
                for (var corner = 0; corner < nearest[i].Length; corner++)
                {
                    nearest[i][corner] = Math.Min(nearest[i][corner], NearestOf(waiting[i][corner], around));
                }
            }

            // Around the hole from the corner the bridge ends in, back to that corner. Where the hole touches the
            // outline in a corner no bridge is needed, and the walk just takes the detour.
            var touches = loop[bridge.At] == hole[bridge.Corner];
            var detour = Enumerable.Range(touches ? 1 : 0, hole.Count + (touches ? 0 : 1))
                .Select(i => hole[(bridge.Corner + i) % hole.Count]).ToList();
            if (!touches)
            {
                detour.Add(loop[bridge.At]);
            }

            loop.InsertRange(bridge.At + 1, detour);
        }

        return loop;
    }

    /// <summary>Takes out pairs of edges that run between the same vertices in opposite directions.</summary>
    private static List<(int From, int To)> Cancel(IEnumerable<(int From, int To)> edges)
    {
        var count = new Dictionary<(int From, int To), int>();
        foreach (var edge in edges)
        {
            if (count.GetValueOrDefault((edge.To, edge.From)) > 0)
            {
                count[(edge.To, edge.From)]--;
            }
            else
            {
                count[edge] = count.GetValueOrDefault(edge) + 1;
            }
        }

        return count.SelectMany(pair => Enumerable.Repeat(pair.Key, pair.Value)).ToList();
    }

    /// <summary>Joins directed edges into closed outlines. Edges that do not close are ignored.</summary>
    /// <remarks>
    ///     Where several outlines touch in one vertex there is a choice of where to go next. Taking the sharpest
    ///     left turn keeps them apart, because the area belonging to an outline is on its left.
    /// </remarks>
    private static List<List<int>> TraceLoops(IEnumerable<(int From, int To)> edges,
        IReadOnlyDictionary<int, Double3> positions, Double3 normal)
    {
        var outgoing = new Dictionary<int, List<int>>();
        foreach (var (from, to) in edges)
        {
            if (!outgoing.TryGetValue(from, out var list))
            {
                outgoing.Add(from, list = []);
            }

            list.Add(to);
        }

        var loops = new List<List<int>>();
        foreach (var start in outgoing.Keys.Order().ToArray())
        {
            while (outgoing[start].Count > 0)
            {
                var loop = new List<int> { start };
                var previous = start;
                var current = Take(outgoing[start], 0);
                while (current != start)
                {
                    loop.Add(current);
                    if (!outgoing.TryGetValue(current, out var options) || options.Count == 0)
                    {
                        loop.Clear(); // A dead end: the solid was open here already.
                        break;
                    }

                    var next = Take(options, LeftMost(positions, normal, previous, current, options));
                    (previous, current) = (current, next);
                }

                // A walk that passes the same vertex twice is two outlines that touch there.
                loops.AddRange(Solid.SeparateLoops(loop).Select(part => part.ToList()));
            }
        }

        return loops;

        static int Take(List<int> list, int index)
        {
            var value = list[index];
            list.RemoveAt(index);
            return value;
        }
    }

    private static int LeftMost(IReadOnlyDictionary<int, Double3> positions, Double3 normal, int previous, int current,
        List<int> options)
    {
        if (options.Count == 1)
        {
            return 0;
        }

        var incoming = (positions[current] - positions[previous]).Normalized();
        var left = Double3.Cross(normal, incoming);
        var best = 0;
        var bestAngle = double.NegativeInfinity;
        for (var i = 0; i < options.Count; i++)
        {
            var direction = positions[options[i]] - positions[current];
            var angle = Math.Atan2(Double3.Dot(direction, left), Double3.Dot(direction, incoming));
            if (options[i] == previous)
            {
                angle = double.NegativeInfinity; // Straight back is the last choice.
            }

            if (angle > bestAngle)
            {
                (best, bestAngle) = (i, angle);
            }
        }

        return best;
    }

    private static Double3[] Points(IReadOnlyList<int> loop, IReadOnlyDictionary<int, Double3> positions)
    {
        return loop.Select(vertex => positions[vertex]).ToArray();
    }

    private static bool IsInside(List<int> outline, List<int> hole, IReadOnlyDictionary<int, Double3> positions, Double3 normal)
    {
        var flat = PolygonMath.Flatten(Points([.. outline, .. hole], positions), normal);
        var polygon = flat.AsSpan(0, outline.Count);

        // The middle of a hole's edge, not a corner: a corner may touch the outline.
        var (a, b) = (flat[outline.Count], flat[outline.Count + 1]);
        return PolygonMath.Contains(polygon, new Double2((a.X + b.X) / 2, (a.Y + b.Y) / 2));
    }

    // A hole that shares a corner with what has been joined so far.
    private static (int At, int Hole, int Corner)? FindTouching(List<int> loop, HashSet<int> joined, List<IReadOnlyList<int>> holes, Func<int, Double2> flat)
    {
        for (var hole = 0; hole < holes.Count; hole++)
        {
            for (var corner = 0; corner < holes[hole].Count; corner++)
            {
                if (!joined.Contains(holes[hole][corner]))
                {
                    continue;
                }

                for (var at = loop.IndexOf(holes[hole][corner]); at >= 0; at = loop.IndexOf(holes[hole][corner], at + 1))
                {
                    if (LeavesInwards(loop, at, flat(holes[hole][(corner + 1) % holes[hole].Count]), flat))
                    {
                        return (at, hole, corner);
                    }
                }
            }
        }

        return null;
    }

    // The shortest line between a corner of a hole and one of the outline that touches nothing else. The nearest pairs come
    // first, and only when none of them will do the ones that are further away.
    private static (int At, int Hole, int Corner)? FindBridge(List<int> loop, List<IReadOnlyList<int>> holes, List<double[]> nearest,
        Func<int, Double2> flat)
    {
        var points = loop.ConvertAll(vertex => flat(vertex));
        // The corners of all outlines, looked up once.
        Double2[][] rings = [.. holes.Select(hole => hole.Select(flat).ToArray()), [.. points]];
        var candidates = new List<(double Distance, int At, int Hole, int Corner)>();
        var tried = double.NegativeInfinity;
        // In rows of holes many pairs are equally near but for rounding. So at first it reaches only a little further each time.
        var further = 1.0001;
        for (var reach = nearest.Min(distances => distances.Min());; reach = reach > 0 ? reach * further : 1e-12, further = Math.Min(1 + (further - 1) * 10, 4))
        {
            candidates.Clear();
            var isAll = true;
            for (var hole = 0; hole < holes.Count; hole++)
            {
                for (var corner = 0; corner < holes[hole].Count; corner++)
                {
                    if (nearest[hole][corner] > reach)
                    {
                        isAll = false;
                        continue;
                    }

                    var here = rings[hole][corner];
                    for (var at = 0; at < points.Count; at++)
                    {
                        var distance = Squared(points[at] - here);
                        if (distance > reach)
                        {
                            isAll = false;
                        }
                        else if (distance > tried)
                        {
                            candidates.Add((distance, at, hole, corner));
                        }
                    }
                }
            }

            candidates.Sort();
            foreach (var (_, at, hole, corner) in candidates)
            {
                var (a, b) = (points[at], rings[hole][corner]);
                if (a != b && LeavesInwards(loop, at, b, flat) && !Array.Exists(rings, ring => Blocks(ring, a, b)))
                {
                    return (at, hole, corner);
                }
            }

            if (isAll || !double.IsFinite(reach))
            {
                return null;
            }

            tried = reach;
        }
    }

    private static double Squared(Double2 d)
    {
        return d.X * d.X + d.Y * d.Y;
    }

    private static bool Blocks(Double2[] ring, Double2 a, Double2 b)
    {
        for (var i = 0; i < ring.Length; i++)
        {
            var (c, d) = (ring[i], ring[(i + 1) % ring.Length]);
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
}
