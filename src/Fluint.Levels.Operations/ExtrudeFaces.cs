//
// ExtrudeFaces.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Levels.Operations.Geometry;

namespace Fluint.Levels.Operations;

public sealed class ExtrudeFaces(ILevelQueries queries, ISolidTriangulator triangulator) : LevelOperation<ExtrudeFacesRequest>
{
    public override string Name => "extrude_faces";

    public override string Description =>
        "Pulls faces out along their normal, with new faces around them that get their material. Touching faces move together along their average normal, "
        + "with nothing between them. The faces keep their ids. A negative distance pushes in.";

    protected override void Execute(ExtrudeFacesRequest request, IEditContext context)
    {
        var entity = context.Find(request.Object);
        var solid = context.SolidOf(entity);
        var faces = context.FindFaces(entity, request.Faces);
        if (!float.IsFinite(request.Distance) || Math.Abs(request.Distance) <= 0.001f)
        {
            throw new LevelEditException("out_of_range", FormattableString.Invariant($"distance is {request.Distance}."), "Use metres, at least 0.001; negative pushes in.");
        }

        context.Set(entity, new SolidShape(SolidEdits.Extrude(solid, faces, request.Distance)
            .CheckEdit(solid, context.Document.NameOf(entity), queries, triangulator)));
    }
}
