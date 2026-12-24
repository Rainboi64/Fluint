//
// ScaleImage.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.ComponentModel;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Operations;

/// <summary>Makes the image on faces larger or smaller.</summary>
public sealed record ScaleImageRequest : ImageRequest
{
    [Description("[across, up]: [2, 2] is twice as large as now, [-1, 1] mirrors it.")]
    public required Vector2 Factor
    {
        get;
        init;
    }
}

public sealed class ScaleImage : ImageOperation<ScaleImageRequest>
{
    private const float Least = 1e-4f;

    public override string Name => "scale_image";

    public override string Description => "Makes the image of the material on faces larger or smaller, from the middle of all these faces, without changing the faces.";

    protected override void Execute(ScaleImageRequest request, IEditContext context)
    {
        var factor = request.Factor;
        var middle = MiddleOf(request, context);
        Change(request, context, face =>
        {
            var scale = new Vector2(face.Mapping.Scale.X * factor.X, face.Mapping.Scale.Y * factor.Y);
            return !(Math.Abs(scale.X) >= Least && Math.Abs(scale.Y) >= Least && Math.Abs(scale.X) <= 1 / Least && Math.Abs(scale.Y) <= 1 / Least)
                ? throw new LevelEditException("out_of_range", FormattableString.Invariant($"factor is [{factor.X}, {factor.Y}], which would make the image too small or too large to see."),
                    "Use 1 for a direction that should stay as it is.")
                : face.Around(middle, face.Mapping with { Scale = scale });
        });
    }
}
