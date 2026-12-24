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

/// <summary>What the operations on corners, edges and faces of one solid have in common: which of them are meant.</summary>
public abstract record ElementsRequest
{
    [Description("Name or id of the solid.")]
    public required string Object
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

public static class ElementsRequests
{
    /// <summary>The same request for the vertices, edges or faces that a user has picked in Edit mode.</summary>
    public static T Picking<T>(this T request, LevelSelection selection) where T : ElementsRequest
    {
        return request with
        {
            Vertices = selection.Vertices, Edges = selection.Edges,
            Faces = selection.Faces.IsEmpty ? null : FaceSelector.Of(selection.Faces.AsSpan())
        };
    }
}

/// <summary>Moves vertices, edges and faces of one solid; what is attached stretches along.</summary>
public sealed record MoveElementsRequest : ElementsRequest
{
    [Description("How far, in metres as [east, up, south].")]
    public required Vector3 By
    {
        get;
        init;
    }
}

/// <summary>Turns vertices, edges and faces of one solid about one axis.</summary>
public sealed record RotateElementsRequest : ElementsRequest
{
    [Description("The world axis to turn about.")]
    public LevelAxis Axis
    {
        get;
        init;
    } = LevelAxis.Y;

    [Description("The angle. Positive is counter-clockwise seen from the axis's positive end (from above for y).")]
    public required float Degrees
    {
        get;
        init;
    }

    [Description("The point that stays where it is. The middle of the vertices when left out.")]
    public Vector3? Pivot
    {
        get;
        init;
    }
}

/// <summary>Moves vertices, edges and faces of one solid towards a point or away from it.</summary>
public sealed record ScaleElementsRequest : ElementsRequest
{
    [Description("Per axis of the world; [0.5, 1, 0.5] on the top of a box makes a tapered tower. 0 puts them in one plane, a negative number mirrors.")]
    public required Vector3 Factor
    {
        get;
        init;
    }

    [Description("The point that stays where it is. The middle of the vertices when left out.")]
    public Vector3? Pivot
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

    [Description("Face ids or directions. Each is inset on its own, also when they touch.")]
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
