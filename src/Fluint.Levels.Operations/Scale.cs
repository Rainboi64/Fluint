//
// Scale.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;
using Fluint.Levels.Operations.Geometry;

namespace Fluint.Levels.Operations;

public sealed class Scale : LevelOperation<ScaleRequest>
{
    public override string Name => "scale";

    public override string Description =>
        "Makes objects larger or smaller by changing their vertices. Copies of prefabs keep their link and get another size. Entities only move.";

    protected override void Execute(ScaleRequest request, IEditContext context)
    {
        var factor = request.Factor;
        if (Math.Abs(factor.X) < 1e-4f || Math.Abs(factor.Y) < 1e-4f || Math.Abs(factor.Z) < 1e-4f)
        {
            throw new LevelEditException("out_of_range",
                FormattableString.Invariant($"factor is [{factor.X}, {factor.Y}, {factor.Z}]; 0 would make the objects flat."),
                "Use 1 for axes that should stay as they are.");
        }

        var objects = context.FindMovable(request.Objects);
        Double3 pivot = request.Pivot ?? context.MiddleOf(objects);
        context.MapObjects(objects, point =>
        {
            var offset = point - pivot;
            return pivot + new Double3(offset.X * factor.X, offset.Y * factor.Y, offset.Z * factor.Z);
        }, factor.X * factor.Y * factor.Z < 0);
    }
}
