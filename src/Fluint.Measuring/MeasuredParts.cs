//
// MeasuredParts.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Measuring;

namespace Fluint.Measuring;

/// <summary>What the operations share.</summary>
internal static class MeasuredParts
{
    public static Entity FindDimension(this IEditContext context, string reference)
    {
        var entity = context.Find(reference);
        return context.Document.Registry.Has<Dimension>(entity) ? entity
            : throw new LevelEditException("not_a_dimension", $"{context.Document.NameOf(entity)} is not a dimension.", "level-measure lists the dimensions.");
    }

    public static Entity FindGuide(this IEditContext context, string reference)
    {
        var entity = context.Find(reference);
        return context.Document.Registry.Has<Guide>(entity) ? entity
            : throw new LevelEditException("not_a_guide", $"{context.Document.NameOf(entity)} is not a guide.", "level-describe with kind guide lists the guides.");
    }

    public static IDimensions Need(IDimensions? dimensions)
    {
        return dimensions ?? throw new LevelEditException("not_loaded", $"This needs {nameof(IDimensions)}, which no loaded module provides.");
    }

    /// <summary>A place whose own Y axis has a direction.</summary>
    public static Pose On(Double3 point, Double3 direction)
    {
        return new Pose(point.ToVector3(), Pose.RotationFromAxes(direction, Math.Abs(direction.X) < 0.9 ? new Double3(1, 0, 0) : new Double3(0, 0, 1)));
    }

    public static Double3 Direction(Vector3 direction, string parameter)
    {
        return ((Double3)direction).Normalized() is var way && way != Double3.Zero ? way : throw Spots.NoDirection(parameter);
    }
}
