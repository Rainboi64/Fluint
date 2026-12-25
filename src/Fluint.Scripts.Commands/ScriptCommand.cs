//
// ScriptCommand.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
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
    protected IScriptRunner Runner => runner ?? throw new LevelEditException("not_loaded", $"This needs {nameof(IScriptRunner)}, which no loaded module provides.");

    protected IFlowPlayer Player => player ?? throw new LevelEditException("not_loaded", $"This needs {nameof(IFlowPlayer)}, which no loaded module provides.");

    protected LevelDocument Level => workspace?.Current ?? throw new LevelEditException("no_level", "No level is open.", "Use level-new or level-open first.");

    /// <summary>The level, when what was started on it is a script.</summary>
    protected LevelDocument Playing => Player.SourceOf(Level) switch
    {
        null => throw new LevelEditException("no_script", "No script was started on this level.", "Use script-start."),
        { Kind: "script" } => Level,
        var other => throw new LevelEditException("no_script", $"What runs on this level is the {other.Kind} \"{other.Path}\".", $"Use the commands that begin with {other.Kind}-.")
    };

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
        var failed = isChange && status.Rejected.Count > 0;
        return new CommandResult(failed ? CommandStatus.Failure : CommandStatus.Success, ToData(new
        {
            Script = status.Flow, status.State, status.StartedBy, status.Time, status.Ticks, status.Seed, status.Speed, status.LastTick, status.Made, status.Changed, status.Removed, status.Problem,
            status.Changes, status.Rejected, status.Notes, status.Fingerprint, Events = status.Boxes, status.Variables
        }), TextOf(status));
    }

    protected static string TextOf(FlowProblem problem)
    {
        return $"{(problem.IsError ? "error" : "warning")}{(problem.Box.Length > 0 ? $" in {problem.Box}" : "")}: {problem.Message}{(problem.Hint == null ? "" : $" {problem.Hint}")}";
    }

    private string TextOf(FlowStatus status)
    {
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"{status.Flow} is {LevelJson.Serialize(status.State).Trim('"')} at {status.Time:0.######} s, after {status.Ticks} moments.");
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

    // As a finished JSON value it reaches every caller the same way, whatever serializer they use.
    private static JsonElement ToData(object data)
    {
        return JsonDocument.Parse(LevelJson.Serialize(data)).RootElement;
    }
}

/// <summary>For commands without parameters.</summary>
public sealed class NoArguments;
