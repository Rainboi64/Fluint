//
// ScriptCommand.cs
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
using Fluint.Layer.Flows;
using Fluint.Layer.Levels;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Commands;

/// <summary>What the script commands share: the level they work on, and how answers and errors look.</summary>
public abstract class ScriptCommand<TArguments>(LevelWorkspace? workspace, IScriptRunner? runner, IFlowPlayer? player) : Command<TArguments> where TArguments : class
{
    protected IScriptRunner Runner => runner ?? throw Missing(nameof(IScriptRunner));

    protected IFlowPlayer Player => player ?? throw Missing(nameof(IFlowPlayer));

    protected static LevelEditException Missing(string contract)
    {
        return new LevelEditException("not_loaded", $"This needs {contract}, which no loaded module provides.");
    }

    protected LevelWorkspace? Workspace => workspace;

    protected LevelDocument Level => workspace?.Current ?? throw new LevelEditException("no_level", "No level is open.", "Use level-new or level-open first.");

    /// <summary>The script that is meant.</summary>
    /// <param name="name">Null for the only one.</param>
    protected FlowTarget Playing(string? name)
    {
        return new FlowTarget(Level, name, "script");
    }

    /// <summary>The caller's own session: what a script did becomes a step in their undo list.</summary>
    protected LevelSession Session => workspace!.SessionFor(Level, Context.Caller);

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

    protected static CommandResult Answer(object data, string message)
    {
        return new CommandResult(CommandStatus.Success, ToData(data), message);
    }

    /// <summary>How a run is doing. A change that was not taken is a failure of the command, but not of the run.</summary>
    protected CommandResult Answer(FlowStatus status, bool isChange = false)
    {
        return new CommandResult(StateOf([status], isChange), ToData(DataOf(status)), TextOf(status));
    }

    /// <summary>Does something with one, or with all in one go.</summary>
    protected CommandResult Answer(string? name, bool all, Func<FlowTarget, FlowStatus> action, bool isChange = false)
    {
        return all ? Answer(Player.All(Playing(name), action), isChange) : Answer(action(Playing(name)), isChange);
    }

    /// <summary>How one is doing, or all of them.</summary>
    protected CommandResult AnswerAll(string? name)
    {
        var all = Player.GetAll(Playing(name));
        return all.Count == 1 ? Answer(all[0]) : all.Count > 1 ? Answer(all, false) : Answer(Player.Wait(Playing(name), TimeSpan.Zero)); // This says what is missing.
    }

    private CommandResult Answer(IReadOnlyList<FlowStatus> all, bool isChange)
    {
        return new CommandResult(StateOf(all, isChange), ToData(new { Scripts = all.Select(DataOf) }), string.Join('\n', [$"{all.Count} scripts.", .. all.Select(TextOf)]));
    }

    private static CommandStatus StateOf(IEnumerable<FlowStatus> all, bool isChange)
    {
        return isChange && all.Any(status => status.Rejected.Count > 0) ? CommandStatus.Failure : CommandStatus.Success;
    }

    private static object DataOf(FlowStatus status)
    {
        return new
        {
            status.Name, Script = status.Flow, status.State, status.StartedBy, status.Time, status.Ticks, status.Seed, status.Speed, status.LastTick, status.Made, status.Changed, status.Removed, status.Problem,
            status.Changes, status.Rejected, status.Notes, status.Fingerprint, Events = status.Boxes, status.Variables
        };
    }

    protected static string TextOf(FlowProblem problem)
    {
        return $"{(problem.IsError ? "error" : "warning")}{(problem.Box.Length > 0 ? $" in {problem.Box}" : "")}: {problem.Message}{(problem.Hint == null ? "" : $" {problem.Hint}")}";
    }

    private string TextOf(FlowStatus status)
    {
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"{TitleOf(status)} is {LevelJson.Serialize(status.State).Trim('"')} at {status.Time:0.######} s, after {status.Ticks} moments.");
        text.Append(CultureInfo.InvariantCulture, $" Objects made {status.Made}, changed {status.Changed}, removed {status.Removed}.");
        if (status.Problem is { } problem)
        {
            text.Append('\n').Append(TextOf(problem));
        }

        if (status.Rejected.Count > 0)
        {
            text.Append("\nThe changed script cannot run, so the last one that could is still used:");
            foreach (var rejected in status.Rejected)
            {
                text.Append("\n  ").Append(TextOf(rejected));
            }
        }

        foreach (var note in status.Notes)
        {
            text.Append('\n').Append(note);
        }

        // An agent reads the numbers in the data.
        if (Context.Caller.Kind != CommandCallerKind.Agent)
        {
            foreach (var variable in status.Variables)
            {
                text.Append($"\n  {variable.Name}: {(variable.IsPerCell ? $"something in {variable.Value} cells" : variable.Value)}");
            }

            foreach (var box in status.Boxes.OrderByDescending(box => box.Milliseconds).Take(5))
            {
                text.Append(CultureInfo.InvariantCulture, $"\n  {box.Box}: {box.Milliseconds:0.#} ms");
            }
        }

        return text.ToString();
    }

    // The name says it all as long as it is that of the file.
    private static string TitleOf(FlowStatus status)
    {
        return status.Flow.EndsWith($"/{status.Name}.script", StringComparison.OrdinalIgnoreCase) ? status.Flow : $"\"{status.Name}\" ({status.Flow})";
    }

    // As a finished JSON value it reaches every caller the same way, whatever serializer they use.
    private static JsonElement ToData(object data)
    {
        return JsonDocument.Parse(LevelJson.Serialize(data)).RootElement;
    }
}
