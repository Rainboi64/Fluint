//
// RoundEdgesRequest.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using System.ComponentModel;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Layer.Levels.Operations;

/// <summary>Rounds edges of one solid, or cuts them off flat.</summary>
public sealed record RoundEdgesRequest
{
    /// <summary>The name of the operation.</summary>
    public const string Operation = "round_edges";

    /// <summary>What <see cref="Steps" /> is when nobody says anything.</summary>
    public const int UsualSteps = 4;

    [Description("Name or id of the solid.")]
    public required string Object
    {
        get;
        init;
    }

    [Description("Edges as pairs of vertex ids, for example [[0, 1]]. All edges of the solid when edges and faces are left out.")]
    public IReadOnlyList<SolidEdge> Edges
    {
        get;
        init;
    } = [];

    [Description("Face ids or directions: all edges around them. \"up\" is the rim of a table top.")]
    public FaceSelector? Faces
    {
        get;
        init;
    }

    [Description("The radius in metres. At square edges that is also how far the faces beside them become shorter. What does not fit becomes the largest size that does, with a warning.")]
    public required float Size
    {
        get;
        init;
    }

    [Description("How many flat parts each edge becomes, 1 to 32. 1 is a bevel, more is round and shaded smoothly.")]
    public int Steps
    {
        get;
        init;
    } = UsualSteps;

    [Description("Material of the new faces. That of the larger face beside each edge when left out.")]
    public string? Material
    {
        get;
        init;
    }

    /// <summary>
    ///     The edges that a request means. Those that somebody names are taken as they are. Around faces, or of a whole solid, edges that
    ///     are round already or not bent at all are left out.
    /// </summary>
    /// <param name="solid">The solid.</param>
    /// <param name="edges">Edges by themselves.</param>
    /// <param name="faces">The faces whose edges are meant as well.</param>
    public static IReadOnlyCollection<SolidEdge> EdgesOf(Solid solid, IReadOnlyCollection<SolidEdge> edges, IReadOnlyCollection<int> faces)
    {
        var isAll = edges.Count == 0 && faces.Count == 0;
        var found = new SortedSet<SolidEdge>(edges);
        var shading = SolidShading.Of(solid);
        foreach (var edge in isAll ? solid.Topology.Edges : SolidElements.EdgesAround(solid, faces))
        {
            if (shading?.IsSoft(edge) != true)
            {
                found.Add(edge);
            }
        }

        return found;
    }
}
