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
            if (context.Document.Registry.TryGet<PrefabLink>(entity, out var link))
            {
                if (!CopyMapping.TryMap(pose, link.Factor, map, out var place, out var factor))
                {
                    throw new LevelEditException("cannot_skew", $"{context.Document.NameOf(entity)} is a copy that is turned, so stretching it this way would make its corners crooked.",
                        "Use the same factor for all axes, turn it back first, or use detach_copy to turn it into normal objects.");
                }

                if (!LevelPrefabs.IsUsable(factor))
                {
                    throw new LevelEditException("out_of_range", FormattableString.Invariant(
                            $"{context.Document.NameOf(entity)} would have the size [{factor.X}, {factor.Y}, {factor.Z}]."),
                        FormattableString.Invariant($"A copy can be {LevelPrefabs.SmallestFactor} to {LevelPrefabs.LargestFactor} times as large as its prefab."));
                }

                context.Set(entity, place);
                context.Set(entity, link.WithFactor(factor));
            }
            else if (context.Document.TryGetSolid(entity, out var solid))
            {
                var (shape, moved) = solid.Map(pose, map, mirrors);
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
