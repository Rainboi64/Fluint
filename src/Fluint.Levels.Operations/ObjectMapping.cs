//
// ObjectMapping.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Levels.Operations.Geometry;

namespace Fluint.Levels.Operations;

internal static class ObjectMapping
{
    /// <summary>Moves every point of the objects with a function from world space to world space.</summary>
    public static void MapObjects(this IEditContext context, IEnumerable<Entity> objects, Func<Double3, Double3> map,
        bool mirrors)
    {
        foreach (var entity in objects)
        {
            var pose = context.Document.PoseOf(entity);
            if (context.Document.TryGetSolid(entity, out var solid))
            {
                var (shape, moved) = SolidEdits.Map(solid, pose, map, mirrors);
                context.Set(entity, moved);
                context.Set(entity, new SolidShape(shape));
            }
            else
            {
                context.Set(entity, pose with { Position = map(pose.Position).ToVector3() });
            }
        }
    }
}
