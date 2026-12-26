//
// ObjectMapping.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Measuring;
using Fluint.Levels.Operations.Geometry;

namespace Fluint.Levels.Operations;

internal static class ObjectMapping
{
    /// <summary>Moves every point of the objects with a function from world space to world space.</summary>
    public static void MapObjects(this IEditContext context, IReadOnlyCollection<Entity> objects, Func<Double3, Double3> map,
        bool mirrors)
    {
        foreach (var entity in objects)
        {
            var registry = context.Document.Registry;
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
            else if (registry.TryGet<Repeat>(entity, out var repeat))
            {
                var (frame, numbers) = Repeats.Map(pose, repeat, map, mirrors);
                context.Set(entity, frame);
                context.Set(entity, numbers);
            }
            else if (registry.Has<Guide>(entity))
            {
                MapGuide(context, entity, pose, map);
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

    /// <summary>Moves objects as a whole, and what lies on them along with them, also what is otherwise fixed to the world.</summary>
    public static void MoveWithTextures(this IEditContext context, IReadOnlyList<Entity> objects, Func<Pose, Pose> place)
    {
        var document = context.Document;
        foreach (var entity in objects)
        {
            var before = document.PoseOf(entity);
            var now = place(before);
            context.Set(entity, now);

            // While it moved, its texture moved along.
            if (now != before && document.Registry.TryGet<SolidShape>(entity, out var shape))
            {
                context.Set(entity, new SolidShape(shape.Solid.KeepTextures(before, now)));
            }
        }
    }

    // Its line turns with everything else.
    private static void MapGuide(IEditContext context, Entity entity, Pose pose, Func<Double3, Double3> map)
    {
        var middle = map(pose.Position);
        context.Set(entity, new Pose(middle.ToVector3(), Pose.RotationFromAxes(Side(new Double3(0, 1, 0)), Side(new Double3(1, 0, 0)))));

        Double3 Side(Double3 own)
        {
            return map(pose.Position + pose.DirectionToWorld(own)) - middle;
        }
    }
}
