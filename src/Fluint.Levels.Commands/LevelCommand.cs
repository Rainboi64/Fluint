//
// LevelCommand.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Text.Json;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Commands;

/// <summary>
///     What the level commands share: the level they work on, the caller's session in it, and how answers and
///     errors look.
/// </summary>
/// <remarks>
///     The modules a command needs are optional constructor parameters, because all commands are built in one go
///     and one that cannot be built would take the others down. A missing one is reported when it is needed.
/// </remarks>
/// <param name="workspace">The open levels. Registered by the host, so it outlives every module.</param>
public abstract class LevelCommand<TArguments>(LevelWorkspace? workspace) : Command<TArguments> where TArguments : class
{
    protected LevelWorkspace Workspace => Need(workspace);

    protected LevelDocument Level => Workspace.Current ?? throw new LevelEditException("no_level", "No level is open.",
        "Use level-new or level-open first.");

    /// <summary>The caller's own session: their grid, selection and undo history. Nobody can undo somebody else's work.</summary>
    protected LevelSession Session => SessionIn(Level);

    public sealed override CommandResult Run(TArguments arguments)
    {
        try
        {
            return Execute(arguments);
        }
        catch (LevelEditException exception)
        {
            return Failed(LevelError.From(exception));
        }
    }

    protected abstract CommandResult Execute(TArguments arguments);

    protected LevelSession SessionIn(LevelDocument level)
    {
        var caller = Context.Caller;
        return LevelWorkspace.SessionFor(level, caller.ToString(),
            caller.Kind == CommandCallerKind.Agent ? LevelUserKind.Agent : LevelUserKind.Console);
    }

    protected static T Need<T>(T? module) where T : class
    {
        return module ?? throw new LevelEditException("not_loaded", $"This needs {typeof(T).Name}, which no loaded module provides.");
    }

    protected static CommandResult Answer(object data, string message, CommandImage? image = null)
    {
        return new CommandResult(CommandStatus.Success, ToData(data), message) { Image = image };
    }

    /// <summary>
    ///     The text of an answer. A person on the console sees only this. An agent reads the data as well, so it gets
    ///     a headline instead of the same thing twice.
    /// </summary>
    protected string TextFor(string headline, Func<string> everything)
    {
        return Context.Caller.Kind == CommandCallerKind.Agent ? headline : everything();
    }

    protected static CommandResult Failed(LevelError error, object? data = null, string prefix = "")
    {
        var message = error.Hint == null ? error.Message : $"{error.Message} {error.Hint}";
        return new CommandResult(CommandStatus.Failure, ToData(data ?? new { error }), prefix + message);
    }

    // The levels have their own way of writing vectors, ids and names as JSON. As a finished JSON value it reaches
    // every caller that way, whatever serializer they use.
    private static JsonElement ToData(object data)
    {
        return JsonDocument.Parse(LevelJson.Serialize(data)).RootElement;
    }

    /// <summary>Three numbers as a vector, or null when none were given.</summary>
    protected static Vector3? Vector(string name, float[]? numbers)
    {
        return numbers switch
        {
            null or [] => null,
            [var x, var y, var z] => new Vector3(x, y, z),
            _ => throw new LevelEditException("invalid_vector", $"{name} has {numbers.Length} numbers.",
                "Give three: x (east), y (up), z (south), in metres.")
        };
    }

    protected static Vector3 RequiredVector(string name, float[] numbers)
    {
        return Vector(name, numbers) ?? throw new LevelEditException("invalid_vector", $"{name} is empty.",
            "Give three numbers: x (east), y (up), z (south), in metres.");
    }
}
