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
            if (registry.Has<ByHand>(entity) && !context.Materialise(entity) && !registry.Has<Pose>(entity))
            {
                continue; // It has no form and no place that could change.
            }

            var pose = context.Document.PoseOf(entity);
            if (registry.TryGet<Grown>(entity, out _))
            {
                MapLiving(context, entity, pose, map);
                continue;
            }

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

                context.Place(entity, place, objects);
                context.Set(entity, link.WithFactor(factor));
            }
            else if (context.Document.TryGetSolid(entity, out var solid))
            {
                var (shape, moved) = solid.Map(pose, map, mirrors);
                context.Place(entity, moved, objects);
                context.Set(entity, new SolidShape(shape));
            }
            else
            {
                context.Place(entity, pose with { Position = map(pose.Position).ToVector3() }, objects);
            }
        }
    }

    // Its pieces follow from the recipe, so only what it grows from can become larger.
    private static void MapLiving(IEditContext context, Entity entity, Pose pose, Func<Double3, Double3> map)
    {
        var name = context.Document.NameOf(entity);
        if (!CopyMapping.TryMap(pose, Vector3.One, map, out var place, out var factor))
        {
            throw new LevelEditException("cannot_skew", $"{name} has grown and is turned, so stretching it this way would make it crooked.",
                "Use the same factor for all axes, turn it back first, or use make_plain to turn it into normal objects.");
        }

        context.Set(entity, place);
        if ((factor - Vector3.One).Length() < 1e-5f)
        {
            return;
        }

        context.Document.Registry.TryGet<GrownFrom>(entity, out var stroke);
        if (stroke.Points.Length > 1)
        {
            context.Set(entity, stroke with { Points = [.. stroke.Points.Select(point => point * factor)], Height = stroke.Height * Math.Abs(factor.Y) });
            return;
        }

        context.Warn($"{name} has grown from a flow, so only its place has changed. How large it is, is one of its settings (set_growth).");
    }
}
