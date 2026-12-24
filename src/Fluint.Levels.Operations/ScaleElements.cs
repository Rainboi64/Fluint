//
// ScaleElements.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;

namespace Fluint.Levels.Operations;

public sealed class ScaleElements(ILevelQueries queries, ISolidTriangulator triangulator)
    : ElementOperation<ScaleElementsRequest>(queries, triangulator)
{
    public override string Name => "scale_elements";

    public override string Description =>
        "Moves vertices, edges or faces of one solid towards a point or away from it, for example the top of a box to make a tapered tower.";

    protected override ElementMap MapOf(ScaleElementsRequest request, IEditContext context, LevelBounds box)
    {
        var factor = request.Factor;
        if (!float.IsFinite(factor.X) || !float.IsFinite(factor.Y) || !float.IsFinite(factor.Z))
        {
            throw new LevelEditException("out_of_range", "factor is not a number.", "Use 1 for axes that should stay as they are.");
        }

        Double3 pivot = request.Pivot ?? box.Center;
        return new ElementMap(point =>
        {
            var offset = point - pivot;
            return pivot + new Double3(offset.X * factor.X, offset.Y * factor.Y, offset.Z * factor.Z);
        }, factor.X * factor.Y * factor.Z < 0);
    }
}
