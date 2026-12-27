//
// ScriptCommand.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Text.Json;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Commands;

/// <summary>What the script commands share: how answers and errors look.</summary>
public abstract class ScriptCommand<TArguments> : Command<TArguments> where TArguments : class
{
    protected static LevelEditException Missing(string contract)
    {
        return new LevelEditException("not_loaded", $"This needs {contract}, which no loaded module provides.");
    }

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

    protected static string TextOf(ScriptProblem problem)
    {
        return $"{(problem.IsError ? "error" : "warning")}{(problem.Box.Length > 0 ? $" in {problem.Box}" : "")}: {problem.Message}{(problem.Hint == null ? "" : $" {problem.Hint}")}";
    }

    // As a finished JSON value it reaches every caller the same way, whatever serializer they use.
    private static JsonElement ToData(object data)
    {
        return JsonDocument.Parse(LevelJson.Serialize(data)).RootElement;
    }
}
