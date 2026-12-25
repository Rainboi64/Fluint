//
// CatchShape.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;
using Fluint.Editor.Map.Scene;

namespace Fluint.Editor.Map.Catching;

/// <summary>What of a block can be caught, in its own coordinates and in the order of its own lists. Worked out once for each form.</summary>
/// <param name="IsEdge">By edge: false for one that is only there because something round is made of flat sides.</param>
/// <param name="HasMiddle">By edge: whether its middle means something. That of one of the many sides of a circle does not.</param>
/// <param name="IsCorner">By corner: whether it is one, and not a point on something round.</param>
/// <param name="Centers">Of faces and circles.</param>
internal sealed record CatchShape(bool[] IsEdge, bool[] HasMiddle, bool[] IsCorner, CatchCenter[] Centers)
{
    // Lines that go on into each other with less than 24 degrees between them, and that are about equally long, are parts of something round.
    private const double Longer = 1.5;

    private static readonly ConditionalWeakTable<Solid, CatchShape> Known = [];

    public static CatchShape Of(Solid solid, IRoundEdges? rounds)
    {
        return Known.TryGetValue(solid, out var shape) ? shape : Known.GetValue(solid, _ => Make(solid, rounds));
    }

    private static CatchShape Make(Solid solid, IRoundEdges? rounds)
    {
        var edges = solid.Topology.Edges;
        var turns = EdgeTurns.Of(solid, Pose.Identity);
        var isEdge = new bool[edges.Length];
        var places = new Dictionary<int, int>(solid.Vertices.Length);
        for (var i = 0; i < solid.Vertices.Length; i++)
        {
            places.Add(solid.Vertices[i].Id, i);
        }

        var ways = new List<(int Edge, Double3 Way, double Length)>[solid.Vertices.Length];
        for (var i = 0; i < edges.Length; i++)
        {
            isEdge[i] = turns == null || turns[i] <= 0;
            if (!isEdge[i])
            {
                continue;
            }

            var way = (Double3)solid.Position(edges[i].B) - solid.Position(edges[i].A);
            var length = way.Length;
            if (length > 0)
            {
                (ways[places[edges[i].A]] ??= []).Add((i, way * (1 / length), length));
                (ways[places[edges[i].B]] ??= []).Add((i, way * (-1 / length), length));
            }
        }

        var hasMiddle = (bool[])isEdge.Clone();
        var isCorner = new bool[solid.Vertices.Length];
        for (var i = 0; i < isCorner.Length; i++)
        {
            isCorner[i] = ways[i] != null;
            for (var a = 0; a < ways[i]?.Count; a++)
            {
                for (var b = a + 1; b < ways[i].Count; b++)
                {
                    var (one, other) = (ways[i][a], ways[i][b]);
                    if (-Double3.Dot(one.Way, other.Way) is > EdgeTurns.Roundest and < EdgeTurns.Flattest && Math.Max(one.Length, other.Length) < Math.Min(one.Length, other.Length) * Longer)
                    {
                        isCorner[i] = hasMiddle[one.Edge] = hasMiddle[other.Edge] = false;
                    }
                }
            }
        }

        return new CatchShape(isEdge, hasMiddle, isCorner, [.. CentersOf(solid, turns, rounds)]);
    }

    private static List<CatchCenter> CentersOf(Solid solid, float[]? turns, IRoundEdges? rounds)
    {
        var found = new List<CatchCenter>();
        foreach (var round in rounds?.Of(solid, Pose.Identity) ?? [])
        {
            // The two sides of a hole in a sheet are two circles, and the one in the plane of the other is the same.
            if (!found.Exists(center => (center.Point - round.Center).Length < 1e-4))
            {
                found.Add(new CatchCenter(round.Center, round.Axis, round.Radius, null));
            }
        }

        // One of the many sides of something round is no face that anybody sees.
        var small = new HashSet<int>();
        for (var i = 0; i < turns?.Length; i++)
        {
            if (turns[i] > 0)
            {
                var edge = solid.Topology.Edges[i];
                small.UnionWith(solid.Topology.HalfEdges.Where(half => new SolidEdge(half.From, half.To) == edge).Select(half => half.FaceId));
            }
        }

        foreach (var face in solid.Faces.Where(face => !small.Contains(face.Id)))
        {
            Double3[] corners = [.. face.Vertices.Select(id => (Double3)solid.Position(id))];
            var normal = solid.Normal(face);
            if (Array.TrueForAll(corners, corner => Math.Abs(Double3.Dot(corner - corners[0], normal)) < 2e-3) && MiddleOf(corners, normal) is { } middle
                && !found.Exists(center => (center.Point - middle).Length < 1e-3))
            {
                found.Add(new CatchCenter(middle, normal, 0, face.Id));
            }
        }

        return found;
    }

    // Where it would balance on a needle. The bridges to holes are walked in both directions, so holes are left out by themselves.
    private static Double3? MiddleOf(Double3[] corners, Double3 normal)
    {
        var (area, sum) = (0.0, default(Double3));
        for (var i = 1; i + 1 < corners.Length; i++)
        {
            var part = Double3.Dot(Double3.Cross(corners[i] - corners[0], corners[i + 1] - corners[0]), normal);
            area += part;
            sum += (corners[0] + corners[i] + corners[i + 1]) * (part / 3);
        }

        return Math.Abs(area) < 1e-9 ? null : sum * (1 / area);
    }
}

/// <summary>The centre of a circle, or of a face.</summary>
/// <param name="Radius">0 for a face.</param>
/// <param name="Face">Null for a circle.</param>
internal readonly record struct CatchCenter(Double3 Point, Double3 Direction, double Radius, int? Face);
