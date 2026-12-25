//
// LevelMeasure.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Fluint.Layer.Commands;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Measuring;

namespace Fluint.Measuring;

[Command("level-measure", "Measures between two places of the current level without keeping anything: corners, edges, faces or points. Without places it lists the dimensions that are in the level, with what they show now and which of them have lost what they held on to. " +
                          "create_dimension in level-edit puts one into the level.", Access = CommandAccess.Read)]
public sealed class LevelMeasure(LevelWorkspace? workspace = null, IDimensions? dimensions = null, ILevelEditor? editor = null) : Command<LevelMeasure.Arguments>
{
    public override CommandResult Run(Arguments arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        try
        {
            return Execute(arguments);
        }
        catch (LevelEditException exception)
        {
            var error = LevelError.From(exception);
            return new CommandResult(CommandStatus.Failure, Data(new { error }), error.Hint == null ? error.Message : $"{error.Message} {error.Hint}");
        }
    }

    private CommandResult Execute(Arguments arguments)
    {
        var level = workspace?.Current ?? throw new LevelEditException("no_level", "No level is open.", "Use level-new or level-open first.");
        var measuring = MeasuredParts.Need(dimensions);
        if (arguments.From == null)
        {
            var all = level.Objects().Where(level.Registry.Has<Dimension>).Select(entity => Row(measuring, level, entity)).ToList();
            var lost = all.Count(row => row.Value == null);
            var text = all.Count == 0 ? "There are no dimensions in this level."
                : string.Join('\n', all.Select(row => $"{row.Name}: {row.Text}"));
            return new CommandResult(CommandStatus.Success, Data(new { Dimensions = all, Lost = lost }), text);
        }

        if (editor == null)
        {
            throw new LevelEditException("not_loaded", $"This needs {nameof(ILevelEditor)}, which no loaded module provides.");
        }

        var session = workspace.SessionFor(level, Context.Caller);
        var dimension = measuring.Make(level, name => editor.Find(session, name)[0], Read(arguments.From, "from"), arguments.To == null ? null : Read(arguments.To, "to"), arguments.Way, null);
        var reading = measuring.Read(level, dimension);
        return new CommandResult(CommandStatus.Success, Data(new { reading.Kind, reading.Value, reading.IsRadius, From = reading.From.ToVector3(), To = reading.To.ToVector3() }), TextOf(reading));
    }

    private sealed record Measured(string Name, DimensionKind Kind, double? Value, string Text, string? From, string? To);

    private static Measured Row(IDimensions measuring, LevelDocument level, Entity entity)
    {
        level.Registry.TryGet<Dimension>(entity, out var dimension);
        var reading = measuring.Read(level, dimension);
        var (from, to) = (NameOf(dimension.From), NameOf(dimension.To));
        var text = TextOf(reading) + (from == null && to == null ? "" : from == to || (dimension.To.Thing.IsNone && !IsGone(dimension.To)) ? $", {from}" : $", {from ?? WithoutName(dimension.From)} to {to ?? WithoutName(dimension.To)}");
        return new Measured(level.NameOf(entity), reading.Kind, reading.Value, text, from, to);

        static string WithoutName(in DimensionEnd end)
        {
            return IsGone(end) ? "something that is gone" : "a place";
        }

        static bool IsGone(in DimensionEnd end)
        {
            return end.Spot == MeasuredSpot.Lost || !end.Thing.IsNone;
        }

        string? NameOf(in DimensionEnd end)
        {
            return !end.Thing.IsNone && level.Registry.TryGetEntity(end.Thing, out var thing) ? level.NameOf(thing) : null;
        }
    }

    private static string TextOf(DimensionReading reading)
    {
        if (reading.Value is not { } value)
        {
            return "lost";
        }

        var number = value.ToString("0.#####", CultureInfo.InvariantCulture);
        return reading.Kind switch
        {
            DimensionKind.Angle => $"{value.ToString("0.####", CultureInfo.InvariantCulture)}°",
            DimensionKind.Circle => $"{(reading.IsRadius ? "radius" : "diameter")} {number} m",
            _ => $"{number} m"
        };
    }

    private static MeasuredPlace Read(string json, string parameter)
    {
        try
        {
            return LevelJson.Deserialize<MeasuredPlace>(json);
        }
        catch (JsonException exception)
        {
            throw new LevelEditException("invalid_json", $"{parameter} cannot be read: {exception.Message}", "For example {\"object\": \"wall-1\", \"corner\": 3} or {\"at\": [0, 0, 0]}.");
        }
    }

    private static JsonElement Data(object data)
    {
        return JsonSerializer.SerializeToElement(data, data.GetType(), LevelJson.OptionsFor(data.GetType()));
    }

    public sealed class Arguments
    {
        [Parameter("Where to begin, as JSON: {\"object\": \"wall-1\", \"corner\": 3}, with edge \"0-1\", face 4 or at [x, y, z] instead of corner. An edge alone gives its length, or the diameter of something round.")]
        public string? From
        {
            get;
            init;
        }

        [Parameter("Where to end, in the same way.")]
        public string? To
        {
            get;
            init;
        }

        [Parameter("straight, or only along x, y or z, or as seen from the top, front or side.")]
        public DimensionWay Way
        {
            get;
            init;
        }
    }
}
