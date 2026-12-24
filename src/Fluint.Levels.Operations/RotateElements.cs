//
// RotateElements.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;

namespace Fluint.Levels.Operations;

public sealed class RotateElements(ILevelQueries queries, ISolidTriangulator triangulator)
    : ElementOperation<RotateElementsRequest>(queries, triangulator)
{
    public override string Name => "rotate_elements";

    public override string Description =>
        "Turns vertices, edges or faces of one solid about an axis through a point. What is attached stretches along.";

    protected override ElementMap MapOf(RotateElementsRequest request, IEditContext context, LevelBounds box)
    {
        if (!float.IsFinite(request.Degrees))
        {
            throw new LevelEditException("out_of_range", "degrees is not a number.");
        }

        Double3 pivot = request.Pivot ?? box.Center;
        var turn = Pose.About(request.Axis, request.Degrees);
        return new ElementMap(point => Pose.Rotate(turn, point - pivot) + pivot);
    }
}
