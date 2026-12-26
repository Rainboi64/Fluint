//
// ItemWriter.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Properties;

namespace Fluint.Levels.Operations;

/// <summary>Writes into a level what setting a property does.</summary>
internal static class ItemWriter
{
    public static void Write(IEditContext context, Entity entity, ItemChange change)
    {
        var (document, registry) = (context.Document, context.Document.Registry);
        switch (change)
        {
            case ItemChange.Put { Place: var place }:
                if (!registry.Has<Pose>(entity))
                {
                    throw new LevelEditException("no_place", $"{document.NameOf(entity)} has no place of its own.", "Use translate and rotate, which move everything in it.");
                }

                var before = new LevelItem(document, entity).Place;
                context.MoveWithTextures([entity], point => place.ToWorld(before.ToLocal(point)), pose => place.ToWorld(before.ToLocal(pose)));
                break;
            case ItemChange.Grow { Size: var size }:
                var now = new LevelItem(document, entity).Size;
                Grow(context, entity, new Vector3(Ratio(size.X, now.X), Ratio(size.Y, now.Y), Ratio(size.Z, now.Z)));
                break;
            case ItemChange.Paint { Material: var material }:
                if (!registry.TryGet<SolidShape>(entity, out var shape))
                {
                    throw LevelPrefabs.RefuseInside(document, entity);
                }

                context.Set(entity, new SolidShape(shape.Solid.WithFaces(face => face with { Material = material })));
                break;
            case ItemChange.Hide { IsHidden: var isHidden }:
                context.SetPart(entity, typeof(HiddenMarker), isHidden ? new HiddenMarker() : null);
                break;
            case ItemChange.Act { Class: var name, Properties: var properties }:
                if (registry.Has<PrefabLink>(entity) || registry.Has<Grown>(entity) || registry.Has<ByHand>(entity))
                {
                    throw LevelPrefabs.RefuseInside(document, entity);
                }

                if (name.Length > 0)
                {
                    context.Set(entity, new EntityClass(name, properties));
                    break;
                }

                if (!registry.Has<SolidShape>(entity) && !registry.Has<HeightSurface>(entity))
                {
                    throw new LevelEditException("invalid_class", $"{document.NameOf(entity)} is nothing but an entity, so it needs a class.", "Use delete to remove it.");
                }

                context.Remove<EntityClass>(entity);
                break;
            case ItemChange.Have { Type: var type, Value: var value }:
                context.SetPart(entity, type, value);
                break;
        }

        static float Ratio(float wanted, float now)
        {
            return now == 0 || wanted == now ? 1 : wanted / now;
        }
    }

    /// <summary>Makes an object larger or smaller along its own axes. Its middle stays, or its origin when it is a copy of a prefab.</summary>
    public static void Grow(IEditContext context, Entity entity, Vector3 factor)
    {
        var frame = new LevelItem(context.Document, entity).Place;
        context.MapObjects([entity], point =>
        {
            var inside = frame.ToLocal(point);
            return frame.ToWorld(new Double3(inside.X * factor.X, inside.Y * factor.Y, inside.Z * factor.Z));
        }, false);
    }
}
