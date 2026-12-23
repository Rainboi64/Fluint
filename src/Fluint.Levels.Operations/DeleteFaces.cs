//
// DeleteFaces.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.ComponentModel;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;
using Fluint.Levels.Operations.Geometry;

namespace Fluint.Levels.Operations;

/// <summary>Removes faces and leaves a hole.</summary>
public sealed record DeleteFacesRequest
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
}

public sealed class DeleteFaces : LevelOperation<DeleteFacesRequest>
{
    public override string Name => "delete_faces";

    public override string Description =>
        "Removes faces of a solid and leaves a hole. The solid is no longer closed then, which the result reports.";

    protected override void Execute(DeleteFacesRequest request, IEditContext context)
    {
        var entity = context.Find(request.Object);
        var solid = context.SolidOf(entity);
        var faces = context.FindFaces(entity, request.Faces);
        if (faces.Count == solid.Faces.Length)
        {
            throw new LevelEditException("nothing_left", "These are all the faces of the solid.", "Use delete to remove the object.");
        }

        context.Set(entity, new SolidShape(SolidEdits.DeleteFaces(solid, faces)));
    }
}
