//
// FitImage.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.ComponentModel;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Operations;

/// <summary>Makes the image on faces so large that it covers each of them.</summary>
public sealed record FitImageRequest : ImageRequest
{
    [Description("How often it is seen from left to right. With neither across nor up it covers the face once; with only one of them the image keeps its shape.")]
    public float? Across
    {
        get;
        init;
    }

    [Description("How often it is seen from bottom to top.")]
    public float? Up
    {
        get;
        init;
    }
}

/// <param name="materials">Says how large images are. Without it they are one metre.</param>
public sealed class FitImage(IMaterials? materials = null) : ImageOperation<FitImageRequest>
{
    public override string Name => "fit_image";

    public override string Description =>
        "Makes the image of the material just as large as the face, or so that it is seen there a number of times, on each face for itself. " +
        "A turned image stays turned. It is fixed to the object then, so that it still fits after the object was moved.";

    protected override void Execute(FitImageRequest request, IEditContext context)
    {
        foreach (var (name, value) in new[] { ("across", request.Across), ("up", request.Up) })
        {
            if (value is not (null or (>= 0.001f and <= 10_000)))
            {
                throw new LevelEditException("out_of_range", FormattableString.Invariant($"{name} is {value}."), "Use 0.001 to 10000; 1 shows the image once.");
            }
        }

        Change(request, context, face =>
        {
            // The face in metres, along the image.
            var bare = face.Mapping with { Space = TextureSpace.Object, Scale = new Vector2(1, 1), Offset = default };
            var normal = face.Solid.Normal(face.Face);
            var corners = face.Solid.Corners(face.Face).Select(corner => bare.Project(corner, normal, face.Pose)).ToList();
            var (left, right, bottom, top) = (corners.Min(at => at.U), corners.Max(at => at.U), corners.Min(at => at.V), corners.Max(at => at.V));
            var surface = materials?.Find(face.Face.Material)?.Surface ?? new MaterialSurface(null);

            double? x = request.Across is { } across ? (right - left) / (across * surface.Width) : null;
            double? y = request.Up is { } up ? (top - bottom) / (up * surface.Height) : null;
            (x, y) = x == null && y == null ? ((right - left) / surface.Width, (top - bottom) / surface.Height) : (x ?? y, y ?? x);
            var scale = new Vector2(Sized(x!.Value, face.Mapping.Scale.X), Sized(y!.Value, face.Mapping.Scale.Y));
            return bare with
            {
                Scale = scale,
                Offset = new Vector2((float)-Math.Min(left / scale.X, right / scale.X), (float)-Math.Min(bottom / scale.Y, top / scale.Y))
            };
        });

        // A mirrored image stays mirrored.
        static float Sized(double size, float before)
        {
            return (float)Math.Max(size, 1e-4) * (before < 0 ? -1 : 1);
        }
    }
}
