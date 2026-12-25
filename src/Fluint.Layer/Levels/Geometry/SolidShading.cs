//
// SolidShading.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace Fluint.Layer.Levels.Geometry;

/// <summary>
///     Where the surface of a solid looks at every corner, so that something round is shaded as round although it consists of flat parts.
///     Whoever draws or exports a solid asks this one, so that all of them agree.
/// </summary>
/// <remarks>
///     Only faces with <see cref="SolidFace.Smooth" /> have a say. Two of them that share a mark are one surface. A flat face beside one goes on into it
///     when both nearly look the same way, and then the round one looks exactly where the flat one does. Every other edge is sharp.
/// </remarks>
public sealed class SolidShading
{
    // A round face and a flat one with less than 40 degrees between them.
    private const double GoesOn = 0.766;

    private readonly Dictionary<int, ImmutableArray<Double3>> _normals;
    private readonly HashSet<SolidEdge> _soft;

    private SolidShading(Dictionary<int, ImmutableArray<Double3>> normals, HashSet<SolidEdge> soft)
    {
        (_normals, _soft) = (normals, soft);
    }

    /// <summary>Null when the solid has nothing round, which is nearly always and quick to see.</summary>
    public static SolidShading? Of(Solid solid)
    {
        ArgumentNullException.ThrowIfNull(solid);
        foreach (var face in solid.Faces)
        {
            if (face.Smooth != 0)
            {
                return Calculate(solid);
            }
        }

        return null;
    }

    /// <summary>For a round face: the direction of length 1 at each of its corners, in their order. Null for a flat one, which looks the same way everywhere.</summary>
    public ImmutableArray<Double3>? NormalsOf(SolidFace face)
    {
        ArgumentNullException.ThrowIfNull(face);
        return _normals.TryGetValue(face.Id, out var normals) ? normals : null;
    }

    /// <summary>Whether the surface goes on over an edge without a bend that anybody should see.</summary>
    public bool IsSoft(SolidEdge edge)
    {
        return _soft.Contains(edge);
    }

    private static SolidShading Calculate(Solid solid)
    {
        // Large faces count more. A long flat part then stays as it is where it ends at many small ones.
        var areas = solid.Faces.ToDictionary(face => face.Id, face => PolygonMath.AreaVector(solid.Corners(face)));
        var units = areas.ToDictionary(pair => pair.Key, pair => pair.Value.Normalized());
        var halfEdges = solid.Topology.HalfEdges;
        var soft = new HashSet<SolidEdge>();
        var previous = new int[halfEdges.Length];
        for (var i = 0; i < halfEdges.Length; i++)
        {
            previous[halfEdges[i].Next] = i;
            if (halfEdges[i].Twin > i && IsOne(halfEdges[i].FaceId, halfEdges[halfEdges[i].Twin].FaceId))
            {
                soft.Add(new SolidEdge(halfEdges[i].From, halfEdges[i].To));
            }
        }

        var normals = new Dictionary<int, ImmutableArray<Double3>>();
        var first = 0;
        foreach (var face in solid.Faces)
        {
            if (face.Smooth != 0)
            {
                var own = ImmutableArray.CreateBuilder<Double3>(face.Vertices.Length);
                for (var corner = 0; corner < face.Vertices.Length; corner++)
                {
                    own.Add(NormalAt(first + corner));
                }

                normals.Add(face.Id, own.MoveToImmutable());
            }

            first += face.Vertices.Length;
        }

        return new SolidShading(normals, soft);

        bool IsOne(int a, int b)
        {
            if (a == b)
            {
                return false;
            }

            var (one, other) = (solid.Face(a).Smooth, solid.Face(b).Smooth);
            return (one & other) != 0 || (one == 0 != (other == 0) && Double3.Dot(units[a], units[b]) > GoesOn);
        }

        // From face to face around the corner, both ways, as long as the surface goes on.
        Double3 NormalAt(int start)
        {
            var own = halfEdges[start].FaceId;
            var (round, flat) = (areas[own], Double3.Zero);
            if (Walk(true))
            {
                Walk(false);
            }

            var sum = (flat == Double3.Zero ? round : flat).Normalized();
            return sum == Double3.Zero ? units[own] : sum;

            // False when it came back to where it began.
            bool Walk(bool isForward)
            {
                var at = start;
                while (true)
                {
                    // The edge to the next face around this corner is the one that leaves here, or the one that arrives.
                    var over = isForward ? at : previous[at];
                    if (halfEdges[over].Twin < 0 || !soft.Contains(new SolidEdge(halfEdges[over].From, halfEdges[over].To)))
                    {
                        return true;
                    }

                    at = isForward ? halfEdges[halfEdges[over].Twin].Next : halfEdges[over].Twin;
                    if (at == start)
                    {
                        return false;
                    }

                    var face = halfEdges[at].FaceId;
                    if (solid.Face(face).Smooth == 0)
                    {
                        flat += units[face];
                        return true;
                    }

                    round += areas[face];
                }
            }
        }
    }
}
