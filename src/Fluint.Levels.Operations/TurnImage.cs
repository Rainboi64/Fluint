//
// TurnImage.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.ComponentModel;
using Fluint.Layer.Levels.Operations;

namespace Fluint.Levels.Operations;

/// <summary>Turns the image on faces.</summary>
public sealed record TurnImageRequest : ImageRequest
{
    [Description("How far, counter-clockwise as seen from the front of the face.")]
    public required float Degrees
    {
        get;
        init;
    }
}

public sealed class TurnImage : ImageOperation<TurnImageRequest>
{
    public override string Name => "turn_image";

    public override string Description => "Turns the image of the material on faces around the middle of all these faces, without turning the faces.";

    protected override void Execute(TurnImageRequest request, IEditContext context)
    {
        var middle = MiddleOf(request, context);
        Change(request, context, face => face.Around(middle, face.Mapping with { Rotation = MathF.IEEERemainder(face.Mapping.Rotation + request.Degrees, 360) }));
    }
}
