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
    private static readonly EntityForm Sky = LevelLighting.Forms.Single(form => form.ClassName == LevelLighting.SkyClass);
    private static readonly EntityForm Mist = LevelLighting.Forms.Single(form => form.ClassName == LevelLighting.MistClass);
    private static readonly EntityForm Lamp = LevelLighting.Forms.Single(form => form.ClassName == LevelLighting.LampClass);

    public LevelLighting Of(LevelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        LevelSun? sun = null;
        SkyLight? sky = null;
        LevelMist? mist = null;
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

            if ((!hasRole && inside.Length == 0) || document.IsHidden(entity))
            {
                continue;
            }

            var pose = document.PoseOf(entity);
            if (hasRole)
            {
                Add(role, pose);
            }

            foreach (var piece in inside)
            {
                Add(piece.Role!.Value, pose.ToWorld(piece.Pose));
            }
        }

        return sun == null && sky == null && mist == null && lamps.Count == 0 ? LevelLighting.Default : new LevelLighting(sun ?? LevelSun.Default, sun != null, lamps, sky, mist);

        void AddRepeated(Entity entity, RepeatContent repeated)
        {
            foreach (var piece in repeated.Shape)
            {
                if (piece is not { IsHidden: false, Role: { } own } || !IsLight(own.ClassName) || document.IsHidden(entity))
                {
                    continue;
                }

                foreach (var place in repeated.Places)
                {
                    Add(own, place.ToWorld(piece.Pose));
                }
            }
        }

        void Add(EntityClass role, Pose pose)
        {
            if (role.ClassName == LevelLighting.SunClass)
            {
                sun ??= SunOf(role.Properties, pose);
            }
            else if (role.ClassName == LevelLighting.SkyClass)
            {
                sky ??= (SkyLight)Sky.Read(role.Properties);
            }
            else if (role.ClassName == LevelLighting.MistClass)
            {
                // Somebody sees a fiftieth of what is as far away as they can see, as weather stations count it.
                var values = (MistAir)Mist.Read(role.Properties);
                mist ??= new LevelMist(3.912f / Math.Max(values.Distance, 0.01f), (float)pose.Position.Y, Math.Max(values.Height, 0.01f), Amounts(values.Color, 1));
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
        return new LevelSun(pose.DirectionToWorld(new Double3(0, 0, 1)).Normalized().ToVector3(), Amounts(values.Color, values.Intensity), values.Size);
    }

    public LevelLamp LampOf(PropertyMap properties, Pose pose)
    {
        var values = (LampLight)Lamp.Read(properties);
        return new LevelLamp(pose.Position, Amounts(values.Color, values.Intensity));
    }

    private static bool IsLight(string name)
    {
        return name is LevelLighting.SunClass or LevelLighting.LampClass or LevelLighting.SkyClass or LevelLighting.MistClass;
    }

    private static Vector3 Amounts(MaterialColor? color, float strength)
    {
        var (r, g, b) = (color ?? new MaterialColor(255, 255, 255)).ToLinear();
        return new Vector3((float)r, (float)g, (float)b) * strength;
    }
}
