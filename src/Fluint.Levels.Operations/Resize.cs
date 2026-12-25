//
// Resize.cs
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

public sealed class Resize : LevelOperation<ResizeRequest>
{
    public override string Name => "resize";

    public override string Description =>
        "Stretches objects so that the box around all of them becomes the box between two corners. World-aligned textures stay where they are.";

    protected override void Execute(ResizeRequest request, IEditContext context)
    {
        var objects = context.FindMovable(request.Objects);
        LevelBounds? bounds = null;
        foreach (var entity in objects)
        {
            if (context.Document.ContentOf(entity)?.Problem is { } problem)
            {
                throw new LevelEditException("unusable_prefab", $"{context.Document.NameOf(entity)} cannot be stretched to a box, because it is not known how large it is. {problem}",
                    "Use scale, or bring the prefab back first.");
            }

            // A joint in it goes along, but it takes no room.
            bounds = context.Document.KindOf(entity) == LevelObjectKind.Joint ? bounds : LevelBounds.Union(bounds, context.Document.BoundsOf(entity));
        }

        var to = context.SnapBox(request.Min, request.Max);
        var from = bounds ?? default;
        if (Math.Min(from.Size.X, Math.Min(from.Size.Y, from.Size.Z)) < 1e-4f)
        {
            throw new LevelEditException("invalid_size", "The objects are flat, so they cannot be stretched.",
                "Resize works on solids; move entities with translate.");
        }

        context.MapObjects(objects, point => new Double3(
            Stretch(point.X, from.Min.X, from.Max.X, to.Min.X, to.Max.X),
            Stretch(point.Y, from.Min.Y, from.Max.Y, to.Min.Y, to.Max.Y),
            Stretch(point.Z, from.Min.Z, from.Max.Z, to.Min.Z, to.Max.Z)), false);

        static double Stretch(double value, double fromMin, double fromMax, double toMin, double toMax)
        {
            return toMin + (value - fromMin) / (fromMax - fromMin) * (toMax - toMin);
        }
    }
}
