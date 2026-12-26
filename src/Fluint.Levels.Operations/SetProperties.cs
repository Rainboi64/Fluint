//
// SetProperties.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Properties;

namespace Fluint.Levels.Operations;

/// <summary>Sets any property that an object has, whatever it belongs to.</summary>
public sealed record SetPropertiesRequest
{
    [Description("Names or ids of objects, joints or groups; \"@selection\" for what is selected.")]
    public required IReadOnlyList<string> Objects
    {
        get;
        init;
    }

    [Description("The properties by name with their new values, for example {\"motor.speed\": 30, \"visible\": false}. The command item-properties lists those of an object.")]
    public required PropertyMap Set
    {
        get;
        init;
    }
}

public sealed class SetProperties(IItemProperties? properties = null) : LevelOperation<SetPropertiesRequest>
{
    public override string Name => "set_properties";

    public override string Description =>
        "Sets any properties of objects: place, size, material, the values of a light, a motor, a spring or whatever else they have. The names are the same as in scripts, and item-properties lists them with their units and ranges. A part such as motor is true or false itself: whether the object has it.";

    protected override void Execute(SetPropertiesRequest request, IEditContext context)
    {
        var known = properties ?? throw new LevelEditException("missing_module", $"This needs {nameof(IItemProperties)}, which no loaded module provides.");
        if (request.Set.Count == 0)
        {
            throw new LevelEditException("missing_parameter", "set is empty.", "For example {\"visible\": false}.");
        }

        foreach (var entity in context.FindAll(request.Objects))
        {
            // A part comes before its values, so that "motor" and "motor.speed" can be said in any order.
            foreach (var (name, json) in request.Set.OrderBy(pair => pair.Key.Count(letter => letter == '.')).ThenBy(pair => pair.Key, StringComparer.Ordinal))
            {
                Set(context, known, entity, name, json);
            }
        }
    }

    private static void Set(IEditContext context, IItemProperties known, Entity entity, string name, string json)
    {
        var item = new LevelItem(context.Document, entity);
        // What it has itself says more than the name alone: which of its scripts have a setting.
        if ((known.Of(item).FirstOrDefault(own => own.Name == name) ?? known.Find(name)) is not { } property)
        {
            throw new LevelEditException("unknown_property", $"There is no property \"{name}\".", $"{item.Name} has {Names(known, item)}.");
        }

        if (property.IsMeasured)
        {
            throw new LevelEditException("only_measured", $"\"{name}\" cannot be set. {property.WhyFixed}");
        }

        if (property.Parse(json) is not { } value)
        {
            throw new LevelEditException("invalid_value", $"\"{name}\" cannot be {json}. It has to be {property.Value.Expected}.");
        }

        if (property.Problem(value) is { } problem)
        {
            throw new LevelEditException("invalid_value", problem);
        }

        // A script gets the nearest value, but whoever types a number wants to know.
        if (property.Within(value) != value)
        {
            throw new LevelEditException("out_of_range", $"\"{name}\" cannot be {json}. It has to be {property.Value.Expected}.");
        }

        if (!property.Fits(item) || property.Change(item, value) is not { } change)
        {
            throw new LevelEditException("wrong_kind", $"{item.Name} has no \"{name}\".", $"It has {Names(known, item)}.");
        }

        ItemWriter.Write(context, entity, change);
    }

    private static string Names(IItemProperties known, IItem item)
    {
        return string.Join(", ", known.Of(item).Where(property => !property.IsMeasured).Select(property => property.Name));
    }
}
