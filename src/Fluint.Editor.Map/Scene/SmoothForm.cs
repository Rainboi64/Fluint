//
// SmoothForm.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Scene;

/// <summary>An edge where something round goes on, which is only seen when it is the outline.</summary>
/// <param name="Left">Where the face on one side looks.</param>
/// <param name="Right">Where the one on the other side looks.</param>
/// <param name="IsPlain">Only drawings leave it out, by <c>is_round</c> of a look. The faces beside it are shaded flat, and then the line between them belongs there.</param>
internal readonly record struct SoftEdge(Vector3 Left, Vector3 Right, bool IsPlain);

/// <summary>What of a solid is round. Worked out once for each form.</summary>
/// <remarks>
///     Faces that say so themselves are shaded as one surface, see <see cref="SolidShading" />. A cylinder has none of those, but with less than 24
///     degrees between two of its sides nobody wants to see all of them in a drawing, or to catch one of them.
/// </remarks>
internal sealed class SmoothForm
{
    /// <summary>Two sides that look to directions with a product between these are round: up to 24 degrees, but not flat with each other.</summary>
    public const double Roundest = 0.9135, Flattest = 0.9999;

    // Solids never change, and most things are not round.
    private static readonly ConditionalWeakTable<Solid, SmoothForm> Known = [];

    private readonly Part[] _parts;

    private readonly record struct Part(int Edge, Double3 Left, Double3 Right, bool IsPlain);

    private SmoothForm(SolidShading? shading, Part[] parts)
    {
        (Shading, _parts) = (shading, parts);
    }

    /// <summary>Null when all faces are shaded flat.</summary>
    public SolidShading? Shading
    {
        get;
    }

    public static SmoothForm Of(Solid solid)
    {
        return Known.GetValue(solid, Find);
    }

    /// <summary>The numbers of the edges where something round goes on, in the order of the topology.</summary>
    public IEnumerable<int> Edges => _parts.Select(part => part.Edge);

    /// <summary>One for each edge of the solid, null for those that everybody sees. Null altogether when nothing is round.</summary>
    public SoftEdge?[]? EdgesAt(Solid solid, Pose pose)
    {
        if (_parts.Length == 0)
        {
            return null;
        }

        var result = new SoftEdge?[solid.Topology.Edges.Length];
        foreach (var part in _parts)
        {
            result[part.Edge] = new SoftEdge(pose.DirectionToWorld(part.Left).ToVector3(), pose.DirectionToWorld(part.Right).ToVector3(), part.IsPlain);
        }

        return result;
    }

    private static SmoothForm Find(Solid solid)
    {
        var shading = SolidShading.Of(solid);
        var found = new List<Part>();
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

            var edge = new SolidEdge(half.From, half.To);
            var (left, right) = (normals[half.FaceId], normals[topology.HalfEdges[half.Twin].FaceId]);
            var isSoft = shading?.IsSoft(edge) == true;
            if (isSoft || Double3.Dot(left, right) is > Roundest and < Flattest)
            {
                found.Add(new Part(topology.Edges.AsSpan().BinarySearch(edge), left, right, !isSoft));
            }
        }

        return new SmoothForm(shading, [.. found.OrderBy(part => part.Edge)]);
    }
}
