//
// ExtrudeFaces.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;
using Fluint.Levels.Operations.Geometry;

namespace Fluint.Levels.Operations;

public sealed class ExtrudeFaces : LevelOperation<ExtrudeFacesRequest>
{
    public override string Name => "extrude_faces";

    public override string Description =>
        "Pulls faces out along their normal, with new faces around them. Touching faces move together. A negative distance pushes in.";

    protected override void Execute(ExtrudeFacesRequest request, IEditContext context)
    {
        var entity = context.Find(request.Object);
        var solid = context.SolidOf(entity);
        var faces = context.FindFaces(entity, request.Faces);
        if (!(Math.Abs(request.Distance) > 0.001f))
        {
            throw new LevelEditException("out_of_range", "distance is 0.", "Use metres; negative pushes in.");
        }

        context.Set(entity, new SolidShape(SolidEdits.Extrude(solid, faces, request.Distance)
            .CheckNotInsideOut(solid, context.Document.NameOf(entity))));
    }
}
