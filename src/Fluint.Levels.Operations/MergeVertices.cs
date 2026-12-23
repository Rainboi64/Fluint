//
// MergeVertices.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;
using Fluint.Levels.Operations.Geometry;

namespace Fluint.Levels.Operations;

/// <summary>Turns several vertices into one. Faces that collapse to a line disappear.</summary>
public sealed record MergeVerticesRequest
{
    [Description("Name or id of the solid.")]
    public required string Object
    {
        get;
        init;
    }

    [Description("Two or more vertex ids. The first keeps its id.")]
    public required IReadOnlyList<int> Vertices
    {
        get;
        init;
    }

    [Description("Where the merged vertex goes, in metres in the world. The middle of them when left out.")]
    public Vector3? At
    {
        get;
        init;
    }
}

public sealed class MergeVertices : LevelOperation<MergeVerticesRequest>
{
    public override string Name => "merge_vertices";

    public override string Description =>
        "Turns several vertices of a solid into one. Merging the four corners of a box's top makes a pyramid.";

    protected override void Execute(MergeVerticesRequest request, IEditContext context)
    {
        var entity = context.Find(request.Object);
        var solid = context.SolidOf(entity);
        var vertices = request.Vertices.Distinct().ToList();
        if (vertices.Count < 2)
        {
            throw new LevelEditException("nothing_selected", "Merging needs at least two different vertices.");
        }

        solid.CheckVertices(vertices);
        var at = request.At is { } point
            ? context.Document.PoseOf(entity).ToLocal(context.Snap(point))
            : PolygonMath.Center(vertices.Select(id => (Double3)solid.Position(id)).ToArray());
        var merged = SolidEdits.MergeVertices(solid, vertices, at);
        if (merged.Faces.IsEmpty)
        {
            throw new LevelEditException("nothing_left", "Nothing would be left of the solid.", "Use delete to remove the object.");
        }

        context.Set(entity, new SolidShape(merged.CheckNotInsideOut(solid, context.Document.NameOf(entity))));
    }
}
