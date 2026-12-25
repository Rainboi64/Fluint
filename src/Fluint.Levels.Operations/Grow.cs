//
// Grow.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;

namespace Fluint.Levels.Operations;

/// <summary>Puts something into the level that a flow grows.</summary>
public sealed record GrowRequest
{
    [Description("The flow: \"tree\" is flows/tree.flow. A path with a folder also works, and \"tree.script\" is scripts/tree.script.")]
    public required string Flow
    {
        get;
        init;
    }

    [Description("Where it grows from, in metres. A tree stands on this point.")]
    public required Vector3 Position
    {
        get;
        init;
    }

    [Description("Degrees about the X, Y and Z axis. [0, 90, 0] turns it a quarter counter-clockwise, seen from above.")]
    public Vector3 Rotation
    {
        get;
        init;
    }

    [Description("Any whole number. The same one grows the same thing. Chosen automatically when left out, a different one for each object with this flow.")]
    public int? Seed
    {
        get;
        init;
    }

    [Description("Settings of the flow, for example {\"height\": 8}; the others keep their defaults.")]
    public PropertyMap Settings
    {
        get;
        init;
    } = PropertyMap.Empty;

    [Description("Corner points relative to position, for a flow that fills an area. Leave it out for something that grows from a single point.")]
    public IReadOnlyList<Vector3>? Outline
    {
        get;
        init;
    }

    [Description("The points of outline are a line from the first to the last and not the corners of an area.")]
    public bool IsLine
    {
        get;
        init;
    }

    [Description("How high it may become, in metres, for a flow that asks for it.")]
    public float Height
    {
        get;
        init;
    }

    [Description("Names or ids of what it grows on: blocks, copies, groups or other living objects. When one of them changes its form, it grows again; when one is moved, it goes along. Leave it out for something that stands by itself.")]
    public IReadOnlyList<string>? On
    {
        get;
        init;
    }

    [Description("The object's name, unique in the level. Chosen automatically when left out.")]
    public string? Name
    {
        get;
        init;
    }

    [Description("Name or id of the group to put it in. Created when there is none with that name.")]
    public string? Group
    {
        get;
        init;
    }
}

public sealed class Grow(IGrowthCalculator? flows = null) : LevelOperation<GrowRequest>
{
    public override string Name => "grow";

    public override string Description =>
        "Grows a living object from a flow, for example a tree. The level only keeps the flow, the seed and the settings, so it grows again when one of them changes (set_growth). " +
        "Move, turn, duplicate and name it like any object. It takes a moment in the background; level-describe says how far it is.";

    protected override void Execute(GrowRequest request, IEditContext context)
    {
        if (string.IsNullOrWhiteSpace(request.Flow))
        {
            throw new LevelEditException("unknown_flow", "The name of the flow is empty.", "For example \"tree\".");
        }

        var path = FlowFiles.GrowPathFor(request.Flow);
        var settings = flows.Need().With(path, PropertyMap.Empty, request.Settings);
        var seed = request.Seed ?? context.Document.Growths.NextSeed(path);
        var entity = context.Create(request.Name, FlowFiles.NameOf(path));
        context.Set(entity, new Pose(context.Snap(request.Position), Pose.RotationFromDegrees(request.Rotation)));
        context.Set(entity, new Grown(path, seed, settings));
        context.Set(entity, Living.From(request.Outline, request.Height, request.IsLine));
        context.SetOn(entity, context.FindOn(request.On ?? []));
        context.PutInGroup(entity, request.Group);
    }
}

/// <summary>Changes what living objects grow from. Whatever is left out stays.</summary>
public sealed record SetGrowthRequest
{
    [Description("Names or ids of living objects; \"@selection\" for what is selected.")]
    public required IReadOnlyList<string> Objects
    {
        get;
        init;
    }

    [Description("Any whole number. The same one grows the same thing.")]
    public int? Seed
    {
        get;
        init;
    }

    [Description("Grows each of them differently, with a seed they did not have.")]
    public bool NewSeed
    {
        get;
        init;
    }

    [Description("Settings of the flow to change, for example {\"height\": 8}; the others stay.")]
    public PropertyMap Settings
    {
        get;
        init;
    } = PropertyMap.Empty;

    [Description("Names of settings that go back to the default of the flow.")]
    public IReadOnlyList<string> Unset
    {
        get;
        init;
    } = [];

    [Description("Another flow. Settings that it does not have are dropped.")]
    public string? Flow
    {
        get;
        init;
    }

    [Description("Names or ids of what they grow on from now on. An empty list lets them stand by themselves.")]
    public IReadOnlyList<string>? On
    {
        get;
        init;
    }

    [Description("Other corner points, relative to the position of the object.")]
    public IReadOnlyList<Vector3>? Outline
    {
        get;
        init;
    }

    [Description("Whether the points are a line and not the corners of an area.")]
    public bool? IsLine
    {
        get;
        init;
    }

    [Description("How high it may become, in metres.")]
    public float? Height
    {
        get;
        init;
    }
}

public sealed class SetGrowth(IGrowthCalculator? flows = null) : LevelOperation<SetGrowthRequest>
{
    public override string Name => "set_growth";

    public override string Description =>
        "Changes the seed, the settings or the flow of living objects, or what they grow on, which then grow again. Pieces that were changed by hand stay changed.";

    protected override void Execute(SetGrowthRequest request, IEditContext context)
    {
        var registry = context.Document.Registry;
        foreach (var entity in context.FindAllLiving(request.Objects))
        {
            registry.TryGet<Grown>(entity, out var grown);
            registry.TryGet<GrownFrom>(entity, out var from);
            var path = request.Flow == null ? grown.Flow : FlowFiles.GrowPathFor(request.Flow);
            var settings = request.Unset.Aggregate(grown.Settings, (map, name) => map.Without(name));
            if (path != grown.Flow)
            {
                var known = flows.Need().SettingsOf(path);
                settings = settings.Where(one => known[one.Key] == null).Aggregate(settings, (map, one) => map.Without(one.Key));
            }

            if (request.Settings.Count > 0)
            {
                settings = flows.Need().With(path, settings, request.Settings);
            }

            if (request.On != null)
            {
                context.SetOn(entity, context.FindOn(request.On));
            }

            var seed = request.Seed ?? (request.NewSeed ? unchecked(grown.Seed * 31 + 17) & 0xFFFFFF : grown.Seed);
            context.Set(entity, new Grown(path, seed, settings));
            if (request.Outline != null || request.Height != null || request.IsLine != null)
            {
                context.Set(entity, Living.From(request.Outline ?? from.Points, request.Height ?? from.Height, request.IsLine ?? from.IsLine));
            }
        }
    }
}
