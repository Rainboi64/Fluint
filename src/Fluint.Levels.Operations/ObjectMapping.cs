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
using Fluint.Layer.Machines;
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
        var ends = new JointEnds(context, objects, map);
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
            else if (registry.TryGet<Repeat>(entity, out var repeat))
            {
                var (frame, numbers) = Repeats.Map(pose, repeat, map, mirrors);
                context.Set(entity, frame);
                context.Set(entity, numbers);
            }
            else if (registry.Has<Joint>(entity) || registry.Has<Guide>(entity))
            {
                MapJoint(context, entity, pose, map, mirrors);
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

        ends.Keep();
    }

    /// <summary>Moves objects as a whole, and what lies on them along with them, also what is otherwise fixed to the world.</summary>
    public static void MoveWithTextures(this IEditContext context, IReadOnlyList<Entity> objects, Func<Double3, Double3> map, Func<Pose, Pose> place)
    {
        var document = context.Document;
        var ends = new JointEnds(context, objects, map);
        foreach (var entity in objects)
        {
            var before = document.PoseOf(entity);
            var now = place(before);
            context.Place(entity, now, objects);

            // While it moved, its texture moved along.
            if (now != before && document.Registry.TryGet<SolidShape>(entity, out var shape))
            {
                context.Set(entity, new SolidShape(shape.Solid.KeepTextures(before, now)));
            }
        }

        ends.Keep();
    }

    // The axis turns with the part, and what is measured across it grows with the part.
    private static void MapJoint(IEditContext context, Entity entity, Pose pose, Func<Double3, Double3> map, bool mirrors)
    {
        var registry = context.Document.Registry;
        var middle = map(pose.Position);
        var (along, across) = (Side(new Double3(0, 1, 0)), Side(new Double3(1, 0, 0)));

        // In a mirror everything turns the other way, and an axis that is turned around says exactly that. What slides goes where the mirror shows it.
        var turns = !registry.TryGet<Joint>(entity, out var joint) || joint.Kind != JointKind.Slider;
        var place = new Pose(middle.ToVector3(), Pose.RotationFromAxes(mirrors && turns ? -along : along, across));
        context.Set(entity, place);
        if (registry.TryGet<GearPair>(entity, out var gears))
        {
            context.Set(entity, gears with { Other = Offset(gears.Other) });
        }

        if (registry.TryGet<Cable>(entity, out var cable))
        {
            var factor = (float)across.Length;
            context.Set(entity, cable with { Other = Offset(cable.Other), Radius = cable.Radius * factor, OnRadius = cable.OnRadius * factor });
        }

        if (!turns)
        {
            var factor = (float)along.Length;
            if (registry.TryGet<JointLimits>(entity, out var limits))
            {
                context.Set(entity, new JointLimits(limits.Least * factor, limits.Most * factor));
            }

            if (registry.TryGet<MotorPlace>(entity, out var goal))
            {
                context.Set(entity, new MotorPlace(goal.To * factor));
            }

            if (registry.TryGet<JointKeys>(entity, out var keys))
            {
                context.Set(entity, new JointKeys([.. keys.Items.Select(key => key.Does == KeyDoes.Place ? key with { Value = key.Value * factor } : key)]));
            }

            if (registry.TryGet<JointSpring>(entity, out var spring))
            {
                context.Set(entity, spring with { Relaxed = spring.Relaxed * factor });
            }
        }

        return;

        Double3 Side(Double3 own)
        {
            return map(pose.Position + pose.DirectionToWorld(own)) - middle;
        }

        Vector3 Offset(Vector3 own)
        {
            return place.DirectionToLocal(map(pose.Position + pose.DirectionToWorld(own)) - middle).ToVector3();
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

        context.Warn($"{name} has grown from a script, so only its place has changed. How large it is, is one of its settings (set_growth).");
    }
}
