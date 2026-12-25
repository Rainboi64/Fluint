//
// FlowNodeInfo.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Values;

namespace Fluint.Layer.Playing;

/// <summary>A box as whoever draws a flow sees it, whether it holds C# or other boxes.</summary>
/// <param name="Name">What a flow file calls it.</param>
/// <param name="Description">What it does.</param>
/// <param name="Inputs">In the order they are drawn.</param>
/// <param name="Outputs">In the order they are drawn.</param>
/// <param name="Settings">In the order they are shown.</param>
/// <param name="AllCores">Whether it can work on several cores at once.</param>
/// <param name="ChangesLevel">Whether it changes the level or the grid.</param>
/// <param name="IsFlow">Whether it holds other boxes.</param>
public sealed record FlowNodeInfo(string Name, string Description, IReadOnlyList<FlowPort> Inputs, IReadOnlyList<FlowPort> Outputs,
    IReadOnlyList<ValueInfo> Settings, bool AllCores, bool ChangesLevel, bool IsFlow)
{
    /// <summary>The name of the module whose C# is in the box, or null for a flow. Its source may be known to <see cref="Modularity.IModuleWorkshop" />.</summary>
    public string? Module
    {
        get;
        init;
    }

    /// <summary>Whether it makes pieces of living objects, by itself or in a box inside of it. A flow with such a box does not run on a level.</summary>
    public bool Grows
    {
        get;
        init;
    }
}

/// <summary>A port of a box.</summary>
/// <param name="Name">Unique among the inputs, or the outputs, of the box.</param>
/// <param name="Kind">What goes through it.</param>
/// <param name="Description">What it is for.</param>
/// <param name="Everything">For an input: it gets every block or cell and takes no wire.</param>
/// <param name="When">For an input: it only says when.</param>
/// <param name="Later">For an output: what leaves it arrives later, so a wire from it may lead back.</param>
public sealed record FlowPort(string Name, FlowKind Kind, string Description, bool Everything = false, bool When = false, bool Later = false);

/// <summary>Something that is wrong in a flow.</summary>
/// <param name="Box">Where, or empty for the flow itself. In a flow inside a box: <c>outer/inner</c>.</param>
/// <param name="Message">What is wrong.</param>
/// <param name="Hint">What would be right.</param>
/// <param name="IsError">False when the flow can run, but may not do what was meant.</param>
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
