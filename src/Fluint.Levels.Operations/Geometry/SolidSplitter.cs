//
// SolidSplitter.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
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
///         <i>cap</i>. An outline inside another one is a hole (cutting through a pipe leaves a ring); see
///         <see cref="FaceRegions" /> for how a face has holes.
///     </para>
///     <para>
///         <b>Ids.</b> Vertices and faces keep their ids in the part they end up in. A face that was cut keeps its
///         id in both parts, for its first piece.
///     </para>
/// </remarks>
public sealed class SolidSplitter : ISolidSplitter
{
    public SolidSplit Split(Solid solid, SolidPlane plane, string? capMaterial = null)
    {
        return Split(solid, plane, capMaterial, null);
    }

    /// <param name="solid">The solid to cut.</param>
    /// <param name="plane">The plane, relative to the solid's own origin.</param>
    /// <param name="capMaterial">The material of the new faces.</param>
    /// <param name="divided">Gets every edge that was cut, with the vertex that is now in the middle of it.</param>
    internal static SolidSplit Split(Solid solid, SolidPlane plane, string? capMaterial, IDictionary<SolidEdge, int>? divided)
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
        var front = new Part(positions, solid.NextFaceId);
        var back = new Part(positions, solid.NextFaceId);

        foreach (var face in solid.Faces)
        {
            // The outlines with the crossing points put in: afterwards no edge passes through the plane.
            var loops = solid.Loops(face).Select(WithCrossings).ToList();
            var hasFront = loops.Exists(loop => loop.Exists(vertex => side[vertex] > 0));
            var hasBack = loops.Exists(loop => loop.Exists(vertex => side[vertex] < 0));
            if (hasFront && hasBack)
            {
                var (frontEdges, backEdges, normal) = DivideFace(loops, side, positions, plane.Normal);
                front.AddPieces(face, frontEdges, normal);
                back.AddPieces(face, backEdges, normal);
            }
            else if (hasFront || hasBack)
            {
                (hasFront ? front : back).Faces.Add(face);
            }
            else
            {
                // The face lies in the plane. It belongs to the part whose inside it borders.
                var facesFront = Double3.Dot(solid.Normal(face), plane.Normal) > 0;
                var insideInFront = facesFront == (solid.Orientation == SolidOrientation.Inward);
                (insideInFront ? front : back).Faces.Add(face);
            }
        }

        if (divided != null)
        {
            foreach (var (edge, middle) in crossings)
            {
                divided[edge] = middle;
            }
        }

        // Seen from outside, the front part's cap looks back through the plane. An inward solid is the reverse.
        var outward = solid.Orientation == SolidOrientation.Outward;
        front.Close(outward ? -plane.Normal : plane.Normal, side, capMaterial);
        back.Close(outward ? plane.Normal : -plane.Normal, side, capMaterial);

        return new SolidSplit(front.Build(solid.Orientation, nextVertex), back.Build(solid.Orientation, nextVertex),
            [.. front.Cap], [.. back.Cap]);

        List<int> WithCrossings(ImmutableArray<int> outline)
        {
            var loop = new List<int>(outline.Length + 2);
            foreach (var (from, to) in FaceRegions.EdgesOf(outline))
            {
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

            return loop;
        }
    }

    private static int SideOf(SolidPlane plane, Double3 point)
    {
        var distance = plane.DistanceTo(point);
        return distance > Solid.Tolerance ? 1 : distance < -Solid.Tolerance ? -1 : 0;
    }

    /// <summary>Divides a face along a plane, also one that is concave or has holes.</summary>
    /// <param name="loops">Its outlines. No edge of them passes through the plane.</param>
    /// <param name="side">Of each vertex: 1 in front of the plane, -1 behind it, 0 in it.</param>
    /// <param name="positions">Where the vertices are.</param>
    /// <param name="across">The normal of the plane.</param>
    /// <returns>The edges around what is on each side, for <see cref="FaceRegions.ToOutlines" />, and where the face looks.</returns>
    internal static (List<(int From, int To)> Front, List<(int From, int To)> Back, Double3 Normal) DivideFace(IReadOnlyList<IReadOnlyList<int>> loops,
        IReadOnlyDictionary<int, int> side, IReadOnlyDictionary<int, Double3> positions, Double3 across)
    {
        var corners = loops.Select(loop => loop.Select(vertex => positions[vertex]).ToArray()).ToList();
        var normal = corners.Aggregate(Double3.Zero, (sum, loop) => sum + PolygonMath.AreaVector(loop)).Normalized();

        // Walking along this direction, the front of the plane is on the left (seen from the face's front).
        var along = Double3.Cross(across, normal).Normalized();
        var frontEdges = new List<(int From, int To)>();
        var backEdges = new List<(int From, int To)>();
        var inPlane = new HashSet<SolidEdge>();

        foreach (var (from, to) in loops.SelectMany(FaceRegions.EdgesOf))
        {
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
        var (u, v) = PolygonMath.PlaneAxes(normal);
        var origin = corners[0][0];
        var flat = corners.ConvertAll(loop => Array.ConvertAll(loop, Flat));
        var cuts = loops.SelectMany(loop => loop).Where(vertex => side[vertex] == 0).Distinct()
            .OrderBy(vertex => Double3.Dot(positions[vertex], along)).ToArray();
        for (var i = 0; i + 1 < cuts.Length; i++)
        {
            var (from, to) = (cuts[i], cuts[i + 1]);
            var middle = Flat((positions[from] + positions[to]) / 2);

            // Inside the face means inside an odd number of its outlines: the outer one, but no hole.
            if (inPlane.Contains(new SolidEdge(from, to))
                || flat.Count(loop => PolygonMath.Contains(loop, middle)) % 2 == 0)
            {
                continue;
            }

            frontEdges.Add((from, to));
            backEdges.Add((to, from));
        }

        return (frontEdges, backEdges, normal);

        Double2 Flat(Double3 point)
        {
            return new Double2(Double3.Dot(point - origin, u), Double3.Dot(point - origin, v));
        }
    }

    /// <summary>One of the two parts while it is being put together.</summary>
    private sealed class Part(Dictionary<int, Double3> positions, int nextFace)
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
            foreach (var loop in FaceRegions.ToOutlines(edges, positions, normal))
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

            foreach (var loop in FaceRegions.ToOutlines(rim, positions, normal))
            {
                Cap.Add(_nextFace);
                Faces.Add(new SolidFace(_nextFace++, [.. loop], material, TextureMapping.Default));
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
    }
}
