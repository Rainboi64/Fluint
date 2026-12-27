//
// SolidValidator.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Levels.Queries;

/// <summary>Looks for everything that can be wrong with a solid. It reports and never repairs.</summary>
internal static class SolidValidator
{
    // Cutting treats points within Tolerance of the plane as lying in it, so a sound face can be off by twice that.
    private const double Unevenness = 2 * Solid.Tolerance;

    public static SolidReport Check(Solid solid, ISolidTriangulator triangulator)
    {
        var topology = solid.Topology;
        var problems = ImmutableArray.CreateBuilder<SolidProblem>();

        AddEdges(SolidProblemKind.Open, topology.OpenEdges, "have a face on one side only: the surface has a hole");
        AddEdges(SolidProblemKind.NonManifold, topology.CrowdedEdges, "have more than two faces");
        AddEdges(SolidProblemKind.InconsistentWinding, topology.InconsistentEdges,
            "join two faces that look to opposite sides");

        var degenerate = new List<int>();
        var isPlanar = true;
        var creases = 0.0;
        var crossing = new List<int>();
        foreach (var face in solid.Faces)
        {
            var corners = solid.Corners(face);
            var area = PolygonMath.AreaVector(corners);
            if (area.Length < Solid.Tolerance * Solid.Tolerance || HasRepeatedCorner(corners))
            {
                degenerate.Add(face.Id);
                continue;
            }

            if (PolygonMath.Unevenness(corners) > Unevenness)
            {
                isPlanar = false;
                creases += CreaseVolume(corners, triangulator.Triangulate(solid, face));
            }

            if (CrossesItself(PolygonMath.Flatten(corners, area.Normalized())) || HasStrayHole(solid, face, area.Normalized()))
            {
                crossing.Add(face.Id);
            }
        }

        AddFaces(SolidProblemKind.Degenerate, degenerate, "have no area or two corners in the same place");
        AddFaces(SolidProblemKind.SelfCrossing, crossing, "have an outline that crosses itself or a hole outside of it");

        double? volume = null;
        if (topology.IsClosed)
        {
            var signed = solid.SignedVolume() + creases;
            volume = Math.Abs(signed);
            if (volume > 1e-9 && signed > 0 != (solid.Orientation == SolidOrientation.Outward))
            {
                problems.Add(new SolidProblem(SolidProblemKind.InsideOut,
                    solid.Orientation == SolidOrientation.Outward
                        ? "The faces look inwards, but the solid is meant to be seen from outside. The operation turn_out turns them."
                        : "The faces look outwards, but the solid is meant to be seen from inside. The operation turn_out turns them."));
            }
        }

        var convex = topology.IsClosed && topology.Shells.Length == 1 && isPlanar && degenerate.Count == 0
                     && IsConvex(solid);
        return new SolidReport(topology.IsClosed, topology.CrowdedEdges.IsEmpty, isPlanar, convex, volume,
            problems.ToImmutable());

        void AddEdges(SolidProblemKind kind, ImmutableArray<SolidEdge> edges, string what)
        {
            if (!edges.IsEmpty)
            {
                problems.Add(new SolidProblem(kind, $"{edges.Length} edges {what}.") { Edges = edges });
            }
        }

        void AddFaces(SolidProblemKind kind, List<int> faces, string what)
        {
            if (faces.Count > 0)
            {
                problems.Add(new SolidProblem(kind, $"{faces.Count} faces {what}.") { Faces = [.. faces] });
            }
        }
    }

    // Solid.SignedVolume measures a face as a fan from its first corner. A bent one is drawn with the triangulator's
    // creases instead, and this is the volume between the two. The fan itself adds nothing, seen from that corner.
    private static double CreaseVolume(Double3[] corners, int[] triangles)
    {
        var six = 0.0;
        for (var i = 0; i < triangles.Length; i += 3)
        {
            six += Double3.Dot(corners[triangles[i]] - corners[0], Double3.Cross(
                corners[triangles[i + 1]] - corners[0], corners[triangles[i + 2]] - corners[0]));
        }

        return six / 6;
    }

    // Convex means: seen from any face, the whole solid is behind it.
    private static bool IsConvex(Solid solid)
    {
        var front = solid.Orientation == SolidOrientation.Outward ? 1 : -1;
        var points = new Double3[solid.Vertices.Length];
        for (var i = 0; i < points.Length; i++)
        {
            points[i] = solid.Vertices[i].Position;
        }

        var seen = new HashSet<SolidPlane>(); // Many faces of a divided block are in one plane.
        foreach (var face in solid.Faces)
        {
            var corners = solid.Corners(face);
            var plane = SolidPlane.FromPointNormal(PolygonMath.Center(corners), PolygonMath.AreaVector(corners));
            if (!seen.Add(plane))
            {
                continue;
            }

            foreach (var point in points)
            {
                if (plane.DistanceTo(point) * front > Unevenness)
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool HasRepeatedCorner(Double3[] corners)
    {
        for (var i = 0; i < corners.Length; i++)
        {
            if ((corners[i] - corners[(i + 1) % corners.Length]).Length < Solid.Tolerance)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether a hole is outside of the face's outline or inside another hole.</summary>
    private static bool HasStrayHole(Solid solid, SolidFace face, Double3 normal)
    {
        var loops = solid.Loops(face);
        if (loops.Length < 2)
        {
            return false;
        }

        var points = PolygonMath.Flatten(solid.Corners(face with { Vertices = [.. loops.SelectMany(loop => loop)] }), normal);
        var outlines = new List<Double2[]>();
        foreach (var loop in loops)
        {
            var start = outlines.Sum(outline => outline.Length);
            outlines.Add(points[start..(start + loop.Length)]);
        }

        // The middle of an edge, because a hole may touch the outline in a corner.
        return outlines.Skip(1).Any(hole =>
        {
            var middle = new Double2((hole[0].X + hole[1].X) / 2, (hole[0].Y + hole[1].Y) / 2);
            return !PolygonMath.Contains(outlines[0], middle)
                   || outlines.Skip(1).Any(other => other != hole && PolygonMath.Contains(other, middle));
        });
    }

    /// <summary>Whether the outline crosses itself.</summary>
    private static bool CrossesItself(ReadOnlySpan<Double2> polygon)
    {
        // Sorted from left to right, an edge can only cross those that begin before it ends. A wall with many windows has hundreds.
        var edges = new (double From, double To, int Index)[polygon.Length];
        for (var i = 0; i < polygon.Length; i++)
        {
            var (x, next) = (polygon[i].X, polygon[(i + 1) % polygon.Length].X);
            edges[i] = (Math.Min(x, next), Math.Max(x, next), i);
        }

        Array.Sort(edges);
        for (var at = 0; at < edges.Length; at++)
        {
            for (var other = at + 1; other < edges.Length && edges[other].From <= edges[at].To; other++)
            {
                var (i, j) = (Math.Min(edges[at].Index, edges[other].Index), Math.Max(edges[at].Index, edges[other].Index));
                if (j == i + 1 || (i == 0 && j == polygon.Length - 1))
                {
                    continue; // These two edges are neighbours.
                }

                var (a, b, c, d) = (polygon[i], polygon[i + 1], polygon[j], polygon[(j + 1) % polygon.Length]);
                if (Opposite(Double2.Turn(a, b, c), Double2.Turn(a, b, d))
                    && Opposite(Double2.Turn(c, d, a), Double2.Turn(c, d, b)))
                {
                    return true;
                }
            }
        }

        return false;

        static bool Opposite(double x, double y)
        {
            return (x > 1e-9 && y < -1e-9) || (x < -1e-9 && y > 1e-9);
        }
    }
}
