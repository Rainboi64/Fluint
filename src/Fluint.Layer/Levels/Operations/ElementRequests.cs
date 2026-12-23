//
// ElementRequests.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using System.ComponentModel;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Levels.Operations;

// Edit mode's drags. See the note in TransformRequests.cs.

/// <summary>Moves vertices, edges and faces of one solid; what is attached stretches along.</summary>
public sealed record MoveElementsRequest
{
    [Description("Name or id of the solid.")]
    public required string Object
    {
        get;
        init;
    }

    [Description("How far, in metres as [east, up, south].")]
    public required Vector3 By
    {
        get;
        init;
    }

    [Description("Vertex ids.")]
    public IReadOnlyList<int> Vertices
    {
        get;
        init;
    } = [];

    [Description("Edges as pairs of vertex ids, for example [[0, 1]].")]
    public IReadOnlyList<SolidEdge> Edges
    {
        get;
        init;
    } = [];

    [Description("Face ids or directions.")]
    public FaceSelector? Faces
    {
        get;
        init;
    }
}

/// <summary>Pulls faces out of a solid, or pushes them in, with new sides. Touching faces move together.</summary>
public sealed record ExtrudeFacesRequest
{
    [Description("Name or id of the solid.")]
    public required string Object
    {
        get;
        init;
    }

    [Description("Face ids or directions.")]
    public required FaceSelector Faces
    {
        get;
        init;
    }

    [Description("In metres along the faces' normal. Negative pushes in; inset first, or there is nothing to push into.")]
    public required float Distance
    {
        get;
        init;
    }
}

/// <summary>Draws a smaller copy inside each face, with a rim around it.</summary>
public sealed record InsetFacesRequest
{
    [Description("Name or id of the solid.")]
    public required string Object
    {
        get;
        init;
    }

    [Description("Face ids or directions. Each is inset on its own.")]
    public required FaceSelector Faces
    {
        get;
        init;
    }

    [Description("Width of the rim in metres.")]
    public required float Distance
    {
        get;
        init;
    }
}
