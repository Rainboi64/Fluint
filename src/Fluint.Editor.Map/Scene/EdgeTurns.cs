//
// EdgeTurns.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Scene;

/// <summary>Finds the edges that are only there because something round is made of flat sides, and says for each where its two sides look to.</summary>
/// <remarks>
///     Both sides are across the edge, so an angle around it is enough for each of them. The one in the middle and how far both are away from it
///     are one number, which the graphics card gets with the line. There it says whether the edge is the outline of what is round.
/// </remarks>
internal static class EdgeTurns
{
    /// <summary>Two sides that look to directions with a product between these are round: up to 24 degrees, but not flat with each other.</summary>
    public const double Roundest = 0.9135, Flattest = 0.9999;

    /// <summary>How many steps the angle in the middle has, and how many half of the one between the sides, up to <see cref="Widest" />.</summary>
    public const int Steps = 16384, Widths = 512;

    /// <summary>A little more than half of 24 degrees.</summary>
    public const double Widest = 0.22;

    /// <summary>Which of the two directions the angle is counted from. No number that anybody would choose, so that both processors decide the same.</summary>
    public const float Upright = 0.87311f;

    // Solids never change, and most things are not round.
    private static readonly ConditionalWeakTable<Solid, Round[]> Known = [];

    private readonly record struct Round(int Edge, Double3 Along, Double3 One, Double3 Other);

    /// <summary>One number for each edge of a block, 0 for one that is not round. Null when none is.</summary>
    public static float[]? Of(Solid solid, Pose pose)
    {
        var rounds = Known.GetValue(solid, Find);
        if (rounds.Length == 0)
        {
            return null;
        }

        var result = new float[solid.Topology.Edges.Length];
        foreach (var round in rounds)
        {
            result[round.Edge] = Pack(pose.DirectionToWorld(round.Along).ToVector3(), pose.DirectionToWorld(round.One).ToVector3(), pose.DirectionToWorld(round.Other).ToVector3());
        }

        return result;
    }

    /// <summary>The number for an edge along a direction between two sides. The shader for lines takes it apart again.</summary>
    public static float Pack(Vector3 along, Vector3 one, Vector3 other)
    {
        along = Vector3.Normalize(along);
        var across = Vector3.Normalize(Vector3.Cross(along, Math.Abs(along.Y) < Upright ? Vector3.UnitY : Vector3.UnitX));
        var up = Vector3.Cross(along, across);
        var first = Math.Atan2(Vector3.Dot(one, up), Vector3.Dot(one, across));
        var between = Math.IEEERemainder(Math.Atan2(Vector3.Dot(other, up), Vector3.Dot(other, across)) - first, Math.Tau);
        var middle = (first + between / 2) / Math.Tau;
        var step = (int)Math.Round((middle - Math.Floor(middle)) * Steps) % Steps;
        // Rather a little too wide: an outline that is drawn twice is one line, and one that is missing is a gap.
        var width = Math.Clamp((int)Math.Ceiling(Math.Abs(between) / 2 / Widest * (Widths - 1)) + 1, 1, Widths - 1);
        return 1 + step * Widths + width;
    }

    private static Round[] Find(Solid solid)
    {
        var found = new List<Round>();
        var topology = solid.Topology;
        var normals = new Dictionary<int, Double3>(solid.Faces.Length);
        foreach (var face in solid.Faces)
        {
            normals.Add(face.Id, solid.Normal(face));
        }

        for (var i = 0; i < topology.HalfEdges.Length; i++)
        {
            var half = topology.HalfEdges[i];
            if (half.Twin <= i || topology.HalfEdges[half.Twin].FaceId == half.FaceId)
            {
                continue;
            }

            var (one, other) = (normals[half.FaceId], normals[topology.HalfEdges[half.Twin].FaceId]);
            if (Double3.Dot(one, other) is > Roundest and < Flattest)
            {
                found.Add(new Round(topology.Edges.AsSpan().BinarySearch(new SolidEdge(half.From, half.To)), solid.Position(half.To) - solid.Position(half.From), one, other));
            }
        }

        return [.. found];
    }
}
