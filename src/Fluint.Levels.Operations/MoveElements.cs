//
// MoveElements.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;

namespace Fluint.Levels.Operations;

public sealed class MoveElements(ILevelQueries queries, ISolidTriangulator triangulator)
    : ElementOperation<MoveElementsRequest>(queries, triangulator)
{
    public override string Name => "move_elements";

    public override string Description =>
        "Moves vertices, edges or faces of one solid. Moving a single corner of a box bends the faces around it. They stay single faces; triangulate_faces cuts them if you want that.";

    protected override ElementMap MapOf(MoveElementsRequest request, IEditContext context, LevelBounds box)
    {
        Double3 by = context.Snap(request.By);
        return new ElementMap(point => point + by);
    }
}
