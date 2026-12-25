//
// KeepValues.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Machines;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Operations;

public sealed record KeepValuesRequest
{
    [Description("Names of values. All when left out.")]
    public IReadOnlyList<string>? Values
    {
        get;
        init;
    }
}

/// <summary>Makes what the values of the level are now in a run what they are in the level.</summary>
public sealed class KeepValues(ILevelScripts? scripts = null) : LevelOperation<KeepValuesRequest>
{
    public override string Name => "keep_values";

    public override string Description =>
        "Writes what the values that scripts share are at this moment of a run into the level, with their grids. What was changed by hand stays apart. machine-keep does this too, and ends the run.";

    protected override void Execute(KeepValuesRequest request, IEditContext context)
    {
        var (document, motion) = (context.Document, context.Document.Motion);
        if (motion.State == MotionState.Stopped)
        {
            throw new LevelEditException("not_running", "No value has changed, because the level does not run.", "Use machine-play or machine-run first.");
        }

        var known = ScriptEdits.Need(scripts).ValuesOf(document).ToDictionary(report => report.Value.Name, report => report.Value, StringComparer.Ordinal);
        foreach (var name in request.Values ?? [])
        {
            if (!known.ContainsKey(name))
            {
                throw new LevelEditException("no_value", $"There is no value \"{name}\".", SharedEdits.Names(known.Keys));
            }
        }

        var grids = scripts!.GridsOf(document).ToDictionary(grid => grid.Name, StringComparer.Ordinal);
        foreach (var value in known.Values.Where(value => request.Values?.Contains(value.Name) != false))
        {
            if (value.Grid.Length == 0)
            {
                if (motion.Values.TryGetValue(value.Name, out var now))
                {
                    Define(context, value with { Default = now });
                }

                continue;
            }

            if (!motion.Fields.TryGetValue(value.Name, out var cells))
            {
                continue;
            }

            if (!document.Values.Grids.ContainsKey(value.Grid))
            {
                context.Set(context.CreateSetting(), grids[value.Grid]);
            }

            Define(context, value);
            var start = (float)cells.Default;
            for (var tile = 0; tile < cells.Tiles.Count; tile++)
            {
                var (_, _, width, depth) = cells.RangeOf(tile);
                var hand = document.Values.ByHand(value.Name, tile);
                var numbers = new float[width * depth * cells.Info.Up];
                SharedEdits.Each(cells, tile, (cell, i) => numbers[i] = (float)cells[cell] - (hand?[i] ?? 0));
                SharedEdits.Write(context, value.Name, tile, false, numbers, start);
            }
        }
    }

    private static void Define(IEditContext context, SharedValue value)
    {
        var isKnown = context.Document.Values.All.TryGetValue(value.Name, out var before);
        if (!isKnown || before.Value != value)
        {
            context.Set(isKnown ? before.Entity : context.CreateSetting(), value);
        }
    }
}
