//
// LevelLights.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Lights;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Queries;

public sealed class LevelLights : ILevelLights
{
    private static readonly EntityForm Sun = LevelLighting.Forms.Single(form => form.ClassName == LevelLighting.SunClass);
    private static readonly EntityForm Lamp = LevelLighting.Forms.Single(form => form.ClassName == LevelLighting.LampClass);

    public LevelLighting Of(LevelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        LevelSun? sun = null;
        var lamps = new List<LevelLamp>();
        // A forest is thousands of copies of a few prefabs, and hardly any of those has a light in it.
        var lit = new Dictionary<PrefabContent, LevelPiece[]>(ReferenceEqualityComparer.Instance);
        foreach (var entity in document.Objects())
        {
            var hasRole = document.Registry.TryGet<EntityClass>(entity, out var role) && IsLight(role.ClassName);
            LevelPiece[] inside = [];
            if (document.Repeats.Of(entity) is { } repeated)
            {
                AddRepeated(entity, repeated);
                continue;
            }

            if (document.ContentOf(entity) is { } content && !lit.TryGetValue(content, out inside!))
            {
                lit.Add(content, inside = [.. content.Pieces.Where(piece => piece is { IsHidden: false, Role: { } own } && IsLight(own.ClassName))]);
            }

            if ((!hasRole && inside.Length == 0) || document.IsHidden(entity) || document.Motion.IsCovered(entity))
            {
                continue;
            }

            var pose = document.Motion.PoseOf(entity, document.PoseOf(entity));
            if (hasRole)
            {
                Add(role, pose);
            }

            foreach (var piece in inside)
            {
                Add(piece.Role!.Value, pose.ToWorld(piece.Pose));
            }
        }

        // While the level runs, a script can switch a lamp or carry one around.
        foreach (var thing in document.Motion.Things)
        {
            foreach (var piece in thing.Pieces)
            {
                if (piece is { IsHidden: false, Role: { } own } && IsLight(own.ClassName))
                {
                    Add(own, thing.Pose.ToWorld(piece.Pose));
                }
            }
        }

        return sun == null && lamps.Count == 0 ? LevelLighting.Default : new LevelLighting(sun ?? LevelSun.Default, sun != null, lamps);

        void AddRepeated(Entity entity, RepeatContent repeated)
        {
            foreach (var piece in repeated.Shape)
            {
                if (piece is not { IsHidden: false, Role: { } own } || !IsLight(own.ClassName) || document.IsHidden(entity) || document.Motion.IsCovered(entity))
                {
                    continue;
                }

                foreach (var place in repeated.Places)
                {
                    Add(own, document.Motion.PoseOf(entity, place.ToWorld(piece.Pose)));
                }
            }
        }

        void Add(EntityClass role, Pose pose)
        {
            if (role.ClassName == LevelLighting.SunClass)
            {
                sun ??= SunOf(role.Properties, pose);
            }
            else
            {
                lamps.Add(LampOf(role.Properties, pose));
            }
        }
    }

    public LevelSun SunOf(PropertyMap properties, Pose pose)
    {
        var values = (SunLight)Sun.Read(properties);
        return new LevelSun(pose.DirectionToWorld(new Double3(0, 0, 1)).Normalized().ToVector3(), Amounts(values.Color, values.Intensity));
    }

    public LevelLamp LampOf(PropertyMap properties, Pose pose)
    {
        var values = (LampLight)Lamp.Read(properties);
        return new LevelLamp(pose.Position, Amounts(values.Color, values.Intensity));
    }

    private static bool IsLight(string name)
    {
        return name is LevelLighting.SunClass or LevelLighting.LampClass;
    }

    private static Vector3 Amounts(MaterialColor? color, float strength)
    {
        var (r, g, b) = (color ?? new MaterialColor(255, 255, 255)).ToLinear();
        return new Vector3((float)r, (float)g, (float)b) * strength;
    }
}
