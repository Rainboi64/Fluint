//
// SolidHole.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace Fluint.Layer.Levels.Geometry;

/// <summary>A hole in a solid, found from one of its walls: an outline that goes straight into the solid, or all the way through.</summary>
/// <param name="Outline">Its corners on the surface where it begins, in the space of the solid.</param>
/// <param name="Looks">Out of the hole, of length 1.</param>
/// <param name="Depth">How far it goes in.</param>
/// <param name="IsThrough">Whether it comes out on the other side.</param>
/// <param name="Faces">The ids of its walls and of its floor.</param>
public sealed record SolidHole(ImmutableArray<Double3> Outline, Double3 Looks, double Depth, bool IsThrough, ImmutableArray<int> Faces)
{
    // How far from its plane a corner may be, and how far from straight a wall.
    private const double Unevenness = 1e-3;

    /// <summary>Looks for the hole that a face is in.</summary>
    /// <param name="solid">The solid.</param>
    /// <param name="face">A wall or the floor of the hole.</param>
    /// <param name="problem">Why there is none, as a sentence, or null.</param>
    /// <remarks>
    ///     A hole begins where a wall meets a flat side of the solid, at an edge that bends outwards. That side says which way the
    ///     hole goes. Its walls are then all faces that can be reached without crossing such an edge. Edges that run along the
    ///     hole may bend either way: a hole in the form of an L has a corner of the solid sticking into it.
    /// </remarks>
    public static SolidHole? Of(Solid solid, int face, out string? problem)
    {
        ArgumentNullException.ThrowIfNull(solid);
        problem = "This is not in a hole.";
        if (!solid.TryGetFace(face, out _) || !solid.Topology.IsClosed || solid.Orientation != SolidOrientation.Outward)
        {
            return null;
        }

        var topology = solid.Topology;
        var normals = new Dictionary<int, Double3>();
        var tried = new List<Double3>();
        foreach (var looks in topology.Around(face).Select(edge => (Edge: edge, Other: topology.FaceAcross(edge)))
                     .Where(it => it.Other is { } other && other != face && BendsOutwards(it.Edge, other)).Select(it => NormalOf(it.Other!.Value)).Append(NormalOf(face)))
        {
            if (tried.Exists(other => Double3.Dot(other, looks) > 1 - Unevenness))
            {
                continue;
            }

            tried.Add(looks);
            if (Towards(looks, ref problem) is { } hole)
            {
                problem = null;
                return hole;
            }
        }

        return null;

        SolidHole? Towards(Double3 looks, ref string? problem)
        {
            var found = new HashSet<int> { face };
            var open = new Queue<int>([face]);
            var rim = new Dictionary<int, SolidHalfEdge>();
            while (open.TryDequeue(out var current))
            {
                foreach (var edge in topology.Around(current))
                {
                    if (topology.FaceAcross(edge) is not { } other || other == current)
                    {
                        continue;
                    }

                    if (BendsOutwards(edge, other) && !RunsAlong(edge))
                    {
                        if (!rim.TryAdd(edge.From, edge))
                        {
                            return null; // Two rims meet in a corner.
                        }
                    }
                    else if (found.Add(other))
                    {
                        open.Enqueue(other);
                    }
                }
            }

            var loops = LoopsOf(rim);
            if (loops?.Find(loop => loop.TrueForAll(edge => Double3.Dot(NormalOf(topology.FaceAcross(edge)!.Value), looks) > 1 - Unevenness)) is not { } start)
            {
                return null;
            }

            // Around a hole the walls go to the left, seen from outside. Around the solid itself they go to the right.
            var corners = start.ConvertAll(edge => (Double3)solid.Position(edge.From)).ToArray();
            if (Double3.Dot(PolygonMath.AreaVector(corners), looks) <= 0)
            {
                return null;
            }

            var walls = found.Where(id => Math.Abs(Double3.Dot(NormalOf(id), looks)) < Unevenness).ToHashSet();
            var floors = found.Except(walls).ToList();
            if (corners.Any(corner => Math.Abs(DepthOf(corner)) > Unevenness) || floors.Exists(id => Double3.Dot(NormalOf(id), looks) < 1 - Unevenness))
            {
                problem = "This hole does not go straight into a flat side.";
                return null;
            }

            var isThrough = floors.Count == 0;
            var depth = found.SelectMany(id => solid.Face(id).Vertices).Max(id => DepthOf(solid.Position(id)));
            var ends = isThrough ? [.. loops.Where(loop => loop != start).SelectMany(loop => loop).Select(edge => edge.From)] : floors.SelectMany(id => solid.Face(id).Vertices).ToList();
            if (loops.Count != (isThrough ? 2 : 1) || depth < Unevenness || ends.Exists(id => depth - DepthOf(solid.Position(id)) > Unevenness))
            {
                problem = "This hole has steps, or does not end flat.";
                return null;
            }

            return new SolidHole([.. corners], looks, depth, isThrough, [.. found.Order()]);

            double DepthOf(Double3 point)
            {
                return Double3.Dot(corners[0] - point, looks);
            }

            bool RunsAlong(SolidHalfEdge edge)
            {
                return Math.Abs(Double3.Dot(Along(edge), looks)) > 1 - Unevenness;
            }
        }

        Double3 NormalOf(int id)
        {
            return normals.TryGetValue(id, out var known) ? known : normals[id] = solid.Normal(solid.Face(id));
        }

        Double3 Along(SolidHalfEdge edge)
        {
            return ((Double3)solid.Position(edge.To) - solid.Position(edge.From)).Normalized();
        }

        bool BendsOutwards(SolidHalfEdge edge, int other)
        {
            return Double3.Dot(Double3.Cross(NormalOf(edge.FaceId), NormalOf(other)), Along(edge)) > 1e-4;
        }
    }

    private static List<List<SolidHalfEdge>>? LoopsOf(Dictionary<int, SolidHalfEdge> rim)
    {
        var loops = new List<List<SolidHalfEdge>>();
        while (rim.Count > 0)
        {
            var (start, _) = rim.First();
            var loop = new List<SolidHalfEdge>();
            for (var at = start; rim.Remove(at, out var edge); at = edge.To)
            {
                loop.Add(edge);
            }

            if (loop[^1].To != start)
            {
                return null;
            }

            loops.Add(loop);
        }

        return loops;
    }
}
