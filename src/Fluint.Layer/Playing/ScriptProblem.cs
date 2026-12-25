//
// ScriptProblem.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;

namespace Fluint.Layer.Playing;

/// <summary>Something that is wrong in a script.</summary>
/// <param name="Box">Where, or empty for the script itself. In a function: <c>function/box</c>.</param>
/// <param name="Message">What is wrong.</param>
/// <param name="Hint">What would be right.</param>
/// <param name="IsError">False when it can run, but may not do what was meant.</param>
public sealed record ScriptProblem(string Box, string Message, string? Hint = null, bool IsError = true)
{
    /// <summary>What to throw when something with these problems was asked to run.</summary>
    /// <param name="kind">See <see cref="IPlaySource.Kind" />.</param>
    /// <param name="path">Its file.</param>
    /// <param name="problems">At least one error.</param>
    public static LevelEditException ToException(string kind, string path, IReadOnlyList<ScriptProblem> problems)
    {
        var errors = problems.Where(problem => problem.IsError).ToList();
        var first = errors[0];
        return new LevelEditException($"invalid_{kind}",
            $"\"{path}\" cannot run. {(first.Box.Length > 0 ? $"{first.Box}: " : "")}{first.Message}{(errors.Count > 1 ? $" There are {errors.Count - 1} more errors; {kind}-check shows them." : "")}", first.Hint);
    }
}
