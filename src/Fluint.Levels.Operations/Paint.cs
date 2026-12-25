//
// Paint.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.ComponentModel;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;

namespace Fluint.Levels.Operations;

/// <summary>One stroke with the brush.</summary>
public sealed record PaintRequest
{
    [Description("The script that grows what is painted: \"tree\" is scripts/tree.script.")]
    public required string Script
    {
        get;
        init;
    }

    [Description("The stroke, as points in the world. One for a single thing, otherwise a line from the first to the last, or the corners of an area.")]
    public required IReadOnlyList<Vector3> Points
    {
        get;
        init;
    }

    [Description("What the stroke is for the script. For point, many things are put along it, each with a seed of its own; the others make one thing of the whole stroke. Left out: the first that the script takes.")]
    public StrokeKind? Kind
    {
        get;
        init;
    }

    [Description("Names or ids of what to paint on; every point goes to the nearest place there. An empty list paints on nothing. Left out: whatever the points touch, other than what the same script has grown.")]
    public IReadOnlyList<string>? On
    {
        get;
        init;
    }

    [Description("For volume: how high it may become, in metres.")]
    public float Height
    {
        get;
        init;
    }

    [Description("For point: how far apart things are, in metres.")]
    public float Spacing
    {
        get;
        init;
    } = 2;

    [Description("For point: how wide the stroke is, in metres. 0 puts everything exactly on it.")]
    public float Width
    {
        get;
        init;
    }

    [Description("For point: 0 puts things in straight rows, 1 anywhere.")]
    public float Chance
    {
        get;
        init;
    }

    [Description("Everything stands straight up. Otherwise it leans the way the surface does, also on walls and ceilings.")]
    public bool Upright
    {
        get;
        init;
    }

    [Description("Of the first thing; the next ones count up. Chosen automatically when left out.")]
    public int? Seed
    {
        get;
        init;
    }

    [Description("Settings of the script, for example {\"height\": 8}; the others keep their defaults.")]
    public PropertyMap Settings
    {
        get;
        init;
    } = PropertyMap.Empty;

    [Description("Name or id of the group to put everything in. Created when there is none with that name.")]
    public string? Group
    {
        get;
        init;
    }
}

public sealed class Paint(IGrowthCalculator? calculator = null, IStrokes? strokes = null) : LevelOperation<PaintRequest>
{
    public override string Name => "paint";

    public override string Description =>
        "Paints with a script, the same way as the brush of the editor: many things along a stroke, or one thing from a line or an area. " +
        "Each is a living object like those of grow, and it grows on what it was painted on. grow is better for one thing at an exact place.";

    protected override void Execute(PaintRequest request, IEditContext context)
    {
        var path = ScriptFiles.PathFor(request.Script);
        var settings = calculator.Need().With(path, PropertyMap.Empty, request.Settings);
        if (strokes == null)
        {
            throw new LevelEditException("nothing_grows", "Nothing can be painted, because the module that plans strokes is not loaded.");
        }

        // Not on the grid: a stroke is on a surface, and that is seldom there.
        var brush = new Brush(path, request.Kind ?? calculator.Need().TakesOf(path)[0], request.Spacing, request.Width, request.Chance, request.Upright);
        var stroke = new Stroke(brush, [.. request.Points]) { Height = request.Height, On = request.On == null ? null : context.FindOn(request.On).Things, Seed = request.Seed };
        foreach (var (pose, from, on, seed) in strokes.Plan(context.Document, stroke))
        {
            var entity = context.Create(null, ScriptFiles.TitleOf(path));
            context.Set(entity, pose);
            context.Set(entity, new Grown(path, seed, settings));
            context.Set(entity, from);
            context.SetOn(entity, on);
            context.PutInGroup(entity, request.Group);
        }
    }
}
