//
// SetValue.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text.Json;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Operations;

public sealed record SetValueRequest
{
    [Description("Its name, such as \"Water\". Every script with a variable of the level of this name means it.")]
    public required string Value
    {
        get;
        init;
    }

    [Description("number, whole, truth, text, color or place. In cells only the first three. number when left out.")]
    public string? Type
    {
        get;
        init;
    }

    [Description("The grid whose cells have it, each its own. \"\" for one that the whole level has. See set_grid.")]
    public string? Grid
    {
        get;
        init;
    }

    [Description("What it starts with.")]
    public JsonElement? Default
    {
        get;
        init;
    }

    [Description("For a number: the lowest it can be.")]
    public double? Min
    {
        get;
        init;
    }

    [Description("For a number: the highest it can be.")]
    public double? Max
    {
        get;
        init;
    }

    [Description("What it is, for people who read it.")]
    public string? About
    {
        get;
        init;
    }

    [Description("What to take away: \"default\", \"min\" or \"max\".")]
    public IReadOnlyList<string> Unset
    {
        get;
        init;
    } = [];
}

/// <summary>Makes a value of the level, or changes what it is.</summary>
public sealed class SetValue : LevelOperation<SetValueRequest>
{
    public override string Name => "set_value";

    public override string Description =>
        "Makes a value that belongs to the level and that scripts share by its name, or changes it. The level can have one, or one in every cell of a grid. Scripts also bring values themselves; this is for those that the level should say.";

    protected override void Execute(SetValueRequest request, IEditContext context)
    {
        var name = SharedEdits.NameOf(request.Value, "value");
        var values = context.Document.Values;
        var isKnown = values.All.TryGetValue(name, out var known);
        var before = isKnown ? known.Value : new SharedValue(name, "number");
        var type = ScriptTypes.Find(request.Type ?? before.Type) is { CanBeTyped: true } found ? found
            : throw new LevelEditException("invalid_type", $"There is no type \"{request.Type}\" for a value of the level.", "There are number, whole, truth, text, color and place.");
        var after = before with { Type = type.Name, Grid = request.Grid ?? before.Grid ?? "", About = request.About ?? before.About ?? "" };
        if (after.Grid.Length > 0)
        {
            SharedEdits.Grid(context.Document, after.Grid);
            if (!type.FitsInCell)
            {
                throw new LevelEditException("invalid_type", $"A cell cannot have a {type}.", "It can have a number, a whole or a truth.");
            }
        }

        var isNumber = type == ScriptTypes.Number || type == ScriptTypes.Whole;
        after = after with
        {
            Min = !isNumber || request.Unset.Contains("min") ? null : request.Min ?? before.Min, Max = !isNumber || request.Unset.Contains("max") ? null : request.Max ?? before.Max,
            Default = request.Unset.Contains("default") ? null : request.Default is { } json ? json.GetRawText() : before.Type == after.Type ? before.Default : null
        };
        if (after.Min > after.Max)
        {
            throw new LevelEditException("invalid_limits", $"The lowest, {after.Min}, is more than the highest, {after.Max}.");
        }

        if (after.Default is { } text)
        {
            var start = ScriptTypes.Read(type, text) ?? throw new LevelEditException("invalid_default", $"{text} is no {type}.");
            if (isNumber && LevelValues.NumberOf(text) is var number && (number < after.Min || number > after.Max))
            {
                throw new LevelEditException("invalid_default", $"It cannot start with {text}, because it is outside of its limits.");
            }

            after = after with { Default = ScriptTypes.Write(start) };
        }

        if (isKnown && before.Grid != after.Grid && before.Grid is { Length: > 0 })
        {
            if (after.Grid.Length > 0 && values.Grids.TryGetValue(before.Grid, out var old))
            {
                SharedEdits.Move(context, before, old.Grid.Info, SharedEdits.Grid(context.Document, after.Grid).Grid);
            }
            else
            {
                RemoveValue.Empty(context, name);
            }
        }

        context.Set(isKnown ? known.Entity : context.CreateSetting(), after);
    }
}

public sealed record RemoveValueRequest
{
    [Description("Its name.")]
    public required string Value
    {
        get;
        init;
    }
}

public sealed class RemoveValue : LevelOperation<RemoveValueRequest>
{
    public override string Name => "remove_value";

    public override string Description => "Takes a value out of the level, with everything that is in its cells. Scripts that need it bring their own.";

    protected override void Execute(RemoveValueRequest request, IEditContext context)
    {
        var (document, (entity, value)) = (context.Document, SharedEdits.Value(context.Document, request.Value));
        if (document.Objects().Where(one => document.Registry.TryGet<HeightSurface>(one, out var surface) && surface.Value == value.Name).Select(document.NameOf).FirstOrDefault() is { } user)
        {
            throw new LevelEditException("in_use", $"The surface {user} is as high as \"{value.Name}\" says.", "Delete the surface first.");
        }

        Empty(context, value.Name);
        context.Delete(entity);
    }

    internal static void Empty(IEditContext context, string value)
    {
        var values = context.Document.Values;
        var entries = new[] { false, true }.SelectMany(isByHand => values.TilesWith(value, isByHand).Select(tile => values.EntryOf(value, tile, isByHand)!.Value)).ToList();
        entries.ForEach(context.Delete);
    }
}
