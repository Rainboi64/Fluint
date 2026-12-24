//
// MoveImage.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.ComponentModel;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Operations;

/// <summary>Moves the image on faces.</summary>
public sealed record MoveImageRequest : ImageRequest
{
    [Description("Metres to the right and up, as seen from the front of the face. On floors and ceilings up is north.")]
    public required Vector2 By
    {
        get;
        init;
    }
}

public sealed class MoveImage : ImageOperation<MoveImageRequest>
{
    public override string Name => "move_image";

    public override string Description => "Moves the image of the material on faces, without moving the faces.";

    protected override void Execute(MoveImageRequest request, IEditContext context)
    {
        Change(request, context, face =>
        {
            // The image goes right when every point shows what was left of it.
            var mapping = face.Mapping;
            var (sin, cos) = Math.SinCos(-mapping.Rotation * Math.PI / 180);
            var across = request.By.X * cos - request.By.Y * sin;
            var along = request.By.X * sin + request.By.Y * cos;
            return mapping with
            {
                Offset = new Vector2((float)(mapping.Offset.X - across / mapping.Scale.X), (float)(mapping.Offset.Y - along / mapping.Scale.Y))
            };
        });
    }
}
