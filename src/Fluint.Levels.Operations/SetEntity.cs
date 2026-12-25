//
// SetEntity.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.ComponentModel;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;

namespace Fluint.Levels.Operations;

/// <summary>Changes the game meaning of an object. Works on point entities and on solids.</summary>
public sealed record SetEntityRequest
{
    [Description("Names or ids; \"@selection\" for what is selected.")]
    public required IReadOnlyList<string> Objects
    {
        get;
        init;
    }

    [Description("The new class. \"\" removes the entity data from a solid.")]
    public string? Class
    {
        get;
        init;
    }

    [Description("Properties to add or change; the others stay.")]
    public PropertyMap Set
    {
        get;
        init;
    } = PropertyMap.Empty;

    [Description("Names of properties to remove.")]
    public IReadOnlyList<string> Unset
    {
        get;
        init;
    } = [];
}

public sealed class SetEntity : LevelOperation<SetEntityRequest>
{
    public override string Name => "set_entity";

    public override string Description =>
        "Changes the class and properties of entities, or gives a solid a class, for example to make it a trigger.";

    protected override void Execute(SetEntityRequest request, IEditContext context)
    {
        var registry = context.Document.Registry;
        foreach (var entity in context.FindMembers(request.Objects))
        {
            if (registry.Has<PrefabLink>(entity) || registry.Has<Grown>(entity) || registry.Has<ByHand>(entity))
            {
                throw LevelPrefabs.RefuseInside(context.Document, entity);
            }

            var name = context.Document.NameOf(entity);
            var existing = registry.TryGet<EntityClass>(entity, out var data);
            if (request.Class == "")
            {
                if (!registry.Has<SolidShape>(entity) && !registry.Has<HeightSurface>(entity))
                {
                    throw new LevelEditException("invalid_class", $"{name} is nothing but an entity, so it needs a class.",
                        "Use delete to remove it.");
                }

                context.Remove<EntityClass>(entity);
                continue;
            }

            var className = request.Class ?? (existing
                ? data.ClassName
                : throw new LevelEditException("invalid_class", $"{name} has no class yet.", "Give one, for example \"trigger\"."));
            var properties = existing ? data.Properties : PropertyMap.Empty;
            foreach (var property in request.Unset)
            {
                properties = properties.Without(property);
            }

            foreach (var (property, value) in request.Set)
            {
                properties = properties.With(property, value);
            }

            context.Set(entity, new EntityClass(className, properties));
        }
    }
}
