//
// MachineCommand.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using Fluint.Layer.Commands;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Commands;

/// <summary>What the machine commands share: the level they work on, and how answers and errors look.</summary>
/// <remarks>The parameters are optional because all commands are built in one go, and one that cannot be built would take the others down.</remarks>
public abstract class MachineCommand<TArguments>(LevelWorkspace? workspace, IMachines? machines) : Command<TArguments> where TArguments : class
{
    protected IMachines Machines => machines ?? throw new LevelEditException("not_loaded", $"This needs {nameof(IMachines)}, which no loaded module provides.");

    protected LevelDocument Level => workspace?.Current ?? throw new LevelEditException("no_level", "No level is open.", "Use level-new or level-open first.");

    public sealed override CommandResult Run(TArguments arguments)
    {
        try
        {
            return Execute(arguments);
        }
        catch (LevelEditException exception)
        {
            var error = LevelError.From(exception);
            return new CommandResult(CommandStatus.Failure, ToData(new { error }), error.Hint == null ? error.Message : $"{error.Message} {error.Hint}");
        }
    }

    protected abstract CommandResult Execute(TArguments arguments);

    protected static CommandResult Answer(object data, string message, bool isFailure = false)
    {
        return new CommandResult(isFailure ? CommandStatus.Failure : CommandStatus.Success, ToData(data), message);
    }

    /// <summary>How all machines are doing now.</summary>
    protected CommandResult Answer(string? first = null)
    {
        // Between two pictures, and where there is no window at all, nobody else keeps the time.
        Machines.Follow(Level);
        var report = Machines.Inspect(Level);
        return Answer(report, first == null ? TextOf(report) : $"{first} {TextOf(report)}");
    }

    protected StableId Joint(string reference)
    {
        var named = Level.FindByName(reference);
        return named.Count == 1 ? Level.IdOf(named[0])
            : named.Count == 0 && StableId.TryParse(reference, out var id) ? id
            : throw new LevelEditException("not_a_joint", named.Count > 1 ? $"{named.Count} objects are called \"{reference}\"." : $"There is no joint \"{reference}\".",
                $"The joints are {string.Join(", ", Machines.Inspect(Level).Joints.Select(joint => joint.Name).DefaultIfEmpty("none"))}.");
    }

    protected static string TextOf(MachineReport report)
    {
        var text = new StringBuilder(string.Create(CultureInfo.InvariantCulture,
            $"{(report.State == MotionState.Stopped ? "Stopped" : report.State == MotionState.Playing ? "Playing" : "Paused")} at {report.Time:0.###} s. {report.Parts} moving parts, {report.Joints.Count} joints"));
        text.Append(report.Freedom < 0 ? "." : $", {report.Freedom} independent {(report.Freedom == 1 ? "movement" : "movements")}.");
        if (report.Message is { } message)
        {
            text.Append($" {message}");
        }

        foreach (var joint in report.Joints)
        {
            text.Append($"\n  {TextOf(joint)}");
        }

        foreach (var problem in report.Problems)
        {
            text.Append($"\nproblem: {problem.Message}");
        }

        return text.ToString();
    }

    protected static string TextOf(JointReading joint)
    {
        var (unit, speed) = joint.Kind == JointKind.Slider ? (" m", "m/s") : ("°", "turns/min");
        var text = $"{joint.Name}: {joint.Kind.ToString().ToLowerInvariant()}, {joint.Part} on {joint.On ?? "the level"}";
        text += joint.Value is { } value ? string.Create(CultureInfo.InvariantCulture, $", at {value:0.######}{unit}, {joint.Speed:0.####} {speed}") : "";
        return text + (joint.Motor is { } motor ? string.Create(CultureInfo.InvariantCulture, $", motor {motor:0.####} {speed}") : "");
    }

    protected static string TextOf(IReadOnlyList<PartOverlap> overlaps)
    {
        return overlaps.Count == 0 ? "No part is inside another one."
            : string.Join('\n', overlaps.Take(20).Select(one => string.Create(CultureInfo.InvariantCulture,
                $"{one.First} and {one.Second} are inside each other: {one.Volume * 1e6:0.#} cm³ at [{one.At.X:0.##}, {one.At.Y:0.##}, {one.At.Z:0.##}]."))) + (overlaps.Count > 20 ? $"\nand {overlaps.Count - 20} more" : "");
    }

    private static JsonElement ToData(object value)
    {
        return JsonDocument.Parse(LevelJson.Serialize(value)).RootElement;
    }
}
