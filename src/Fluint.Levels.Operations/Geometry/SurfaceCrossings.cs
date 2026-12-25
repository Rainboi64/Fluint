//
// SurfaceCrossings.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Levels.Operations.Geometry;

/// <summary>
///     Finds the places where the surface of a solid touches or goes through another part of itself, such as a pit that is
///     deeper than the block. A look at each face alone cannot find these.
/// </summary>
/// <remarks>
///     Two questions that complete each other. Does an edge go through a face? That is so nearly everywhere where two surfaces
///     cross, but not when both have the same outline, as they often do on a grid. Therefore also: is there empty space right
///     in front of a face? If not, something else is there.
/// </remarks>
internal static class SurfaceCrossings
{
    // Closer than this is touching, in metres.
    private const double Reach = 5 * Solid.Tolerance;

    /// <summary>The vertices that are new or somewhere else.</summary>
    public static HashSet<int> Changed(Solid before, Solid after)
    {
        return [.. after.Vertices.Where(vertex => !before.HasVertex(vertex.Id) || before.Position(vertex.Id) != vertex.Position).Select(vertex => vertex.Id)];
    }

    /// <summary>How many there are around these vertices. 0 for a solid that is not closed: it has no inside.</summary>
    public static int Count(Solid solid, IReadOnlySet<int> vertices, ISolidTriangulator triangulator)
    {
        if (!solid.Topology.IsClosed)
        {
            return 0;
        }

        var faces = solid.Faces.Select(face => new Surface(solid, face, triangulator, face.Vertices.Any(vertices.Contains))).ToList();
        var moved = faces.Where(face => face.IsChanged).ToList();
        if (moved.Count == 0)
        {
            return 0;
        }

        var place = moved.Select(face => face.Box).Aggregate((all, box) => all.With(box));
        var near = faces.Where(face => face.Box.Meets(place)).ToList();
        return solid.Topology.Edges.Sum(edge => Pierced(solid, edge, vertices.Contains(edge.A) || vertices.Contains(edge.B) ? near : moved))
               + near.Count(face => face.IsFlat && IsCovered(solid, face));
    }

    /// <summary>
    ///     Whether two parts of the surface that are not neighbours touch or go through each other. Quicker than <see cref="Count" /> when it
    ///     is known which parts could.
    /// </summary>
    public static bool Meet(Solid solid, IReadOnlyList<int> faces, IReadOnlyList<int> others, ISolidTriangulator triangulator)
    {
        var (one, other) = (SurfacesOf(faces), SurfacesOf(others));
        return EdgesOf(faces).Any(edge => Pierced(solid, edge, other) > 0) || EdgesOf(others).Any(edge => Pierced(solid, edge, one) > 0);

        List<Surface> SurfacesOf(IReadOnlyList<int> ids)
        {
            return [.. ids.Select(id => new Surface(solid, solid.Face(id), triangulator, true))];
        }

        IEnumerable<SolidEdge> EdgesOf(IReadOnlyList<int> ids)
        {
            return ids.SelectMany(id => solid.Topology.Around(id)).Select(half => new SolidEdge(half.From, half.To)).Distinct();
        }
    }

    private static int Pierced(Solid solid, SolidEdge edge, List<Surface> faces)
    {
        Double3 from = solid.Position(edge.A), to = solid.Position(edge.B);
        var further = (to - from).Normalized() * Reach;
        (from, to) = (from - further, to + further);
        var box = Box.Around([from, to]);
        return faces.Count(face => face.Box.Meets(box) && !face.Face.Vertices.Contains(edge.A) && !face.Face.Vertices.Contains(edge.B)
                                   && face.IsPierced(from, to));
    }

    // The winding number: how often the surface goes around a point. In front of a face it has to be the one outside.
    private static bool IsCovered(Solid solid, Surface face)
    {
        var expected = solid.Orientation == SolidOrientation.Outward ? 0 : -1;
        return face.Triangles.Any(triangle =>
        {
            var middle = (triangle.A + triangle.B + triangle.C) * (1 / 3.0);
            var normal = Double3.Cross(triangle.B - triangle.A, triangle.C - triangle.A);
            return normal.Length > Solid.Tolerance * Solid.Tolerance
                   && (int)Math.Round(solid.ViewCovered(middle + normal.Normalized() * Reach, solid.Faces)) != expected;
        });
    }

    private readonly record struct Box(Double3 Min, Double3 Max)
    {
        public static Box Around(IReadOnlyList<Double3> points)
        {
            return new Box(new Double3(points.Min(p => p.X), points.Min(p => p.Y), points.Min(p => p.Z)),
                new Double3(points.Max(p => p.X), points.Max(p => p.Y), points.Max(p => p.Z)));
        }

        public Box With(Box other)
        {
            return Around([Min, Max, other.Min, other.Max]);
        }

        public bool Meets(Box other)
        {
            return Min.X <= other.Max.X + Reach && other.Min.X <= Max.X + Reach && Min.Y <= other.Max.Y + Reach && other.Min.Y <= Max.Y + Reach
                   && Min.Z <= other.Max.Z + Reach && other.Min.Z <= Max.Z + Reach;
        }
    }

    /// <summary>A face as the triangles it is drawn with.</summary>
    private sealed class Surface(Solid solid, SolidFace face, ISolidTriangulator triangulator, bool isChanged)
    {
        private readonly Double3[] _corners = solid.Corners(face);
        private (Double3 A, Double3 B, Double3 C)[]? _triangles;

        public SolidFace Face => face;

        public bool IsChanged => isChanged;

        public Box Box => field == default ? field = Box.Around(_corners) : field;

        public bool IsFlat => PolygonMath.Unevenness(_corners) < 2 * Solid.Tolerance;

        public (Double3 A, Double3 B, Double3 C)[] Triangles => _triangles ??=
        [
            .. triangulator.Triangulate(solid, face).Chunk(3).Select(corner => (_corners[corner[0]], _corners[corner[1]], _corners[corner[2]]))
        ];

        /// <summary>Whether a line goes through the inside of the face. Along its outline does not count.</summary>
        public bool IsPierced(Double3 from, Double3 to)
        {
            foreach (var (a, b, c) in Triangles)
            {
                var normal = Double3.Cross(b - a, c - a).Normalized();
                var (above, below) = (Double3.Dot(from - a, normal), Double3.Dot(to - a, normal));
                if (above > 0 == below > 0 || Math.Abs(above - below) < Solid.Tolerance)
                {
                    continue; // On one side, or along the face.
                }

                var at = from + (to - from) * (above / (above - below));
                if (Side(a, b) && Side(b, c) && Side(c, a) && !IsOnOutline(at))
                {
                    return true;
                }

                bool Side(Double3 start, Double3 end)
                {
                    return Double3.Dot(Double3.Cross(end - start, at - start), normal) >= -1e-9;
                }
            }

            return false;
        }

        private bool IsOnOutline(Double3 point)
        {
            return solid.Topology.Around(face.Id).Any(half =>
            {
                Double3 from = solid.Position(half.From), to = solid.Position(half.To);
                var along = to - from;
                var part = Math.Clamp(Double3.Dot(point - from, along) / Math.Max(along.LengthSquared, 1e-12), 0, 1);
                return (from + along * part - point).Length < Reach;
            });
        }
    }
}
