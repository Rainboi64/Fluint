//
// SolidSplitter.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Levels.Operations.Geometry;

/// <summary>Cuts a solid in two with a plane and closes the cut. Works for concave solids and hollow ones.</summary>
/// <remarks>
///     <para>
///         <b>How.</b> Each edge that crosses the plane gets one new vertex, shared by both faces beside it, so no
///         crack can open. Each face that crosses is divided along the plane; a concave face may fall into more
///         than two pieces. Afterwards both parts are open where the plane went through. The rim of the opening is
///         exactly the set of edges with a face on one side only, and walking along it gives the outline of the
///         <i>cap</i>. An outline inside another one is a hole (cutting through a pipe leaves a ring); such a cap
///         is divided into convex pieces because a face cannot have holes.
///     </para>
///     <para>
///         <b>Ids.</b> Vertices and faces keep their ids in the part they end up in. A face that was cut keeps its
///         id in both parts, for its first piece.
///     </para>
/// </remarks>
public sealed class SolidSplitter(ISolidTriangulator triangulator) : ISolidSplitter
{
    public SolidSplit Split(Solid solid, SolidPlane plane, string? capMaterial = null)
    {
        ArgumentNullException.ThrowIfNull(solid);

        var side = solid.Vertices.ToDictionary(vertex => vertex.Id, vertex => SideOf(plane, vertex.Position));
        if (!side.ContainsValue(-1))
        {
            return new SolidSplit(solid, null, [], []);
        }

        if (!side.ContainsValue(1))
        {
            return new SolidSplit(null, solid, [], []);
        }

        capMaterial ??= solid.Faces.GroupBy(face => face.Material).OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key, StringComparer.Ordinal).First().Key;

        var positions = solid.Vertices.ToDictionary(vertex => vertex.Id, vertex => (Double3)vertex.Position);
        var nextVertex = solid.NextVertexId;
        var crossings = new Dictionary<SolidEdge, int>();
        var front = new Part(positions, solid.NextFaceId, triangulator);
        var back = new Part(positions, solid.NextFaceId, triangulator);

        foreach (var face in solid.Faces)
        {
            // The outline with the crossing points put in: afterwards no edge passes through the plane.
            var loop = new List<int>(face.Vertices.Length + 2);
            for (var i = 0; i < face.Vertices.Length; i++)
            {
                var from = face.Vertices[i];
                var to = face.Vertices[(i + 1) % face.Vertices.Length];
                loop.Add(from);
                if (side[from] * side[to] >= 0)
                {
                    continue;
                }

                var edge = new SolidEdge(from, to);
                if (!crossings.TryGetValue(edge, out var crossing))
                {
                    crossing = nextVertex++;
                    crossings.Add(edge, crossing);
                    side[crossing] = 0;

                    // Always from the smaller id to the larger, so the rounding does not depend on the face.
                    var (a, b) = (positions[edge.A], positions[edge.B]);
                    var (da, db) = (plane.DistanceTo(a), plane.DistanceTo(b));
                    positions[crossing] = ((Double3)(a + (b - a) * (da / (da - db))).ToVector3());
                }

                loop.Add(crossing);
            }

            var hasFront = loop.Exists(vertex => side[vertex] > 0);
            var hasBack = loop.Exists(vertex => side[vertex] < 0);
            if (hasFront && hasBack)
            {
                DivideFace(face, loop, side, positions, plane, front, back);
            }
            else if (hasFront || hasBack)
            {
                (hasFront ? front : back).Faces.Add(face with { Vertices = [.. loop] });
            }
            else
            {
                // The face lies in the plane. It belongs to the part whose inside it borders.
                var facesFront = Double3.Dot(solid.Normal(face), plane.Normal) > 0;
                var insideInFront = facesFront == (solid.Orientation == SolidOrientation.Inward);
                (insideInFront ? front : back).Faces.Add(face);
            }
        }

        // Seen from outside, the front part's cap looks back through the plane. An inward solid is the reverse.
        var outward = solid.Orientation == SolidOrientation.Outward;
        front.Close(outward ? -plane.Normal : plane.Normal, side, capMaterial);
        back.Close(outward ? plane.Normal : -plane.Normal, side, capMaterial);

        return new SolidSplit(front.Build(solid.Orientation, nextVertex), back.Build(solid.Orientation, nextVertex),
            [.. front.Cap], [.. back.Cap]);
    }

    private static int SideOf(SolidPlane plane, Double3 point)
    {
        var distance = plane.DistanceTo(point);
        return distance > Solid.Tolerance ? 1 : distance < -Solid.Tolerance ? -1 : 0;
    }

    private static void DivideFace(SolidFace face, List<int> loop, Dictionary<int, int> side,
        Dictionary<int, Double3> positions, SolidPlane plane, Part front, Part back)
    {
        var corners = loop.Select(vertex => positions[vertex]).ToArray();
        var normal = PolygonMath.AreaVector(corners).Normalized();

        // Walking along this direction, the front of the plane is on the left (seen from the face's front).
        var along = Double3.Cross(plane.Normal, normal).Normalized();
        var frontEdges = new List<(int From, int To)>();
        var backEdges = new List<(int From, int To)>();
        var inPlane = new HashSet<SolidEdge>();

        for (var i = 0; i < loop.Count; i++)
        {
            var (from, to) = (loop[i], loop[(i + 1) % loop.Count]);
            var which = side[from] + side[to];
            if (which == 0)
            {
                // This edge of the face already runs in the plane. The face is on its left.
                inPlane.Add(new SolidEdge(from, to));
                which = Double3.Dot(positions[to] - positions[from], along) > 0 ? 1 : -1;
            }

            (which > 0 ? frontEdges : backEdges).Add((from, to));
        }

        // Order the points in the plane along the cut. Between two neighbours the cut runs either through the
        // face or, where a concave face has a gap, through empty space.
        var flat = PolygonMath.Flatten(corners, normal);
        var (u, v) = PolygonMath.PlaneAxes(normal);
        var cuts = loop.Where(vertex => side[vertex] == 0).Distinct()
            .OrderBy(vertex => Double3.Dot(positions[vertex], along)).ToArray();
        for (var i = 0; i + 1 < cuts.Length; i++)
        {
            var (from, to) = (cuts[i], cuts[i + 1]);
            var middle = (positions[from] + positions[to]) / 2 - corners[0];
            if (inPlane.Contains(new SolidEdge(from, to))
                || !PolygonMath.Contains(flat, new Double2(Double3.Dot(middle, u), Double3.Dot(middle, v))))
            {
                continue;
            }

            frontEdges.Add((from, to));
            backEdges.Add((to, from));
        }

        front.AddPieces(face, frontEdges, normal);
        back.AddPieces(face, backEdges, normal);
    }

    /// <summary>Joins directed edges into closed outlines. Edges that do not close are ignored.</summary>
    /// <remarks>
    ///     Where several outlines touch in one vertex there is a choice of where to go next. Taking the sharpest
    ///     left turn keeps them apart, because the area belonging to an outline is on its left.
    /// </remarks>
    private static List<List<int>> TraceLoops(IEnumerable<(int From, int To)> edges, Dictionary<int, Double3> positions,
        Double3 normal)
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

                if (loop.Count >= 3)
                {
                    loops.AddRange(SeparateTouching(loop));
                }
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

    // A walk that passes the same vertex twice is two outlines that touch there.
    private static IEnumerable<List<int>> SeparateTouching(List<int> loop)
    {
        var walk = new List<int>();
        foreach (var vertex in loop)
        {
            var seen = walk.IndexOf(vertex);
            if (seen >= 0)
            {
                var inner = walk.GetRange(seen, walk.Count - seen);
                walk.RemoveRange(seen, walk.Count - seen);
                if (inner.Count >= 3)
                {
                    yield return inner;
                }
            }

            walk.Add(vertex);
        }

        if (walk.Count >= 3)
        {
            yield return walk;
        }
    }

    private static int LeftMost(Dictionary<int, Double3> positions, Double3 normal, int previous, int current,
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

    /// <summary>One of the two parts while it is being put together.</summary>
    private sealed class Part(Dictionary<int, Double3> positions, int nextFace, ISolidTriangulator triangulator)
    {
        private int _nextFace = nextFace;

        public List<int> Cap
        {
            get;
        } = [];

        public List<SolidFace> Faces
        {
            get;
        } = [];

        public void AddPieces(SolidFace original, List<(int, int)> edges, Double3 normal)
        {
            var id = original.Id;
            foreach (var loop in TraceLoops(edges, positions, normal))
            {
                Faces.Add(original with { Id = id, Vertices = [.. loop] });
                id = _nextFace++;
            }
        }

        public void Close(Double3 normal, Dictionary<int, int> side, string material)
        {
            var count = new Dictionary<(int, int), int>();
            foreach (var face in Faces)
            {
                for (var i = 0; i < face.Vertices.Length; i++)
                {
                    var (from, to) = (face.Vertices[i], face.Vertices[(i + 1) % face.Vertices.Length]);
                    if (side[from] == 0 && side[to] == 0)
                    {
                        count[(from, to)] = count.GetValueOrDefault((from, to)) + 1;
                    }
                }
            }

            // The cap walks the rim in the opposite direction to the faces that end there.
            var rim = count.Where(pair => pair.Value > count.GetValueOrDefault((pair.Key.Item2, pair.Key.Item1)))
                .Select(pair => (pair.Key.Item2, pair.Key.Item1));

            var outlines = new List<List<int>>();
            var holes = new List<List<int>>();
            foreach (var loop in TraceLoops(rim, positions, normal))
            {
                var area = Double3.Dot(PolygonMath.AreaVector(Points(loop)), normal);
                (area > 0 ? outlines : holes).Add(loop);
            }

            var owned = outlines.Select(_ => new List<List<int>>()).ToArray();
            foreach (var hole in holes)
            {
                // The smallest outline around it. There is always one unless the solid was broken before.
                var owner = -1;
                var ownerArea = double.PositiveInfinity;
                for (var i = 0; i < outlines.Count; i++)
                {
                    var area = PolygonMath.AreaVector(Points(outlines[i])).Length;
                    if (area < ownerArea && IsInside(outlines[i], hole, normal))
                    {
                        (owner, ownerArea) = (i, area);
                    }
                }

                if (owner >= 0)
                {
                    owned[owner].Add(hole);
                }
            }

            for (var i = 0; i < outlines.Count; i++)
            {
                var pieces = owned[i].Count == 0
                    ? [outlines[i]]
                    : PolygonWithHoles.Divide(outlines[i], owned[i], positions, normal, triangulator);
                foreach (var piece in pieces)
                {
                    Cap.Add(_nextFace);
                    Faces.Add(new SolidFace(_nextFace++, [.. piece], material, TextureMapping.Default));
                }
            }
        }

        public Solid? Build(SolidOrientation orientation, int nextVertex)
        {
            if (Faces.Count == 0)
            {
                return null;
            }

            var used = Faces.SelectMany(face => face.Vertices).ToHashSet();
            return new Solid(positions.Where(pair => used.Contains(pair.Key))
                .Select(pair => new SolidVertex(pair.Key, pair.Value.ToVector3())), Faces, orientation, nextVertex, _nextFace);
        }

        private Double3[] Points(List<int> loop)
        {
            return loop.Select(vertex => positions[vertex]).ToArray();
        }

        private bool IsInside(List<int> outline, List<int> hole, Double3 normal)
        {
            var points = Points([.. outline, .. hole]);
            var flat = PolygonMath.Flatten(points, normal);
            var polygon = flat.AsSpan(0, outline.Count);

            // The middle of a hole's edge, not a corner: a corner may touch the outline.
            var (a, b) = (flat[outline.Count], flat[outline.Count + 1]);
            return PolygonMath.Contains(polygon, new Double2((a.X + b.X) / 2, (a.Y + b.Y) / 2));
        }
    }
}
