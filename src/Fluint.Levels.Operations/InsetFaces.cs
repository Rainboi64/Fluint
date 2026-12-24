//
// InsetFaces.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Levels.Operations.Geometry;

namespace Fluint.Levels.Operations;

public sealed class InsetFaces(ILevelQueries queries, ISolidTriangulator triangulator) : LevelOperation<InsetFacesRequest>
{
    public override string Name => "inset_faces";

    public override string Description =>
        "Draws a smaller copy of each face inside it, with a rim of new faces that get its material. The inner face keeps the id. Extrude the inner face afterwards for a panel or a pit.";

    protected override void Execute(InsetFacesRequest request, IEditContext context)
    {
        var entity = context.Find(request.Object);
        var solid = context.SolidOf(entity);
        var faces = context.FindFaces(entity, request.Faces);
        if (!float.IsFinite(request.Distance) || request.Distance <= 0.001f)
        {
            throw new LevelEditException("out_of_range", "distance must be more than 0.", "It is the width of the rim in metres.");
        }

        context.Set(entity, new SolidShape(SolidEdits.Inset(solid, faces, request.Distance)
            .CheckEdit(solid, context.Document.NameOf(entity), queries, triangulator)));
    }
}
