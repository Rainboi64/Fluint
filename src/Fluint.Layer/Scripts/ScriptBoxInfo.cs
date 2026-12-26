//
// ScriptBoxInfo.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;

namespace Fluint.Layer.Scripts;

/// <summary>A box as whoever draws a script sees it.</summary>
/// <param name="Name">What files call it.</param>
/// <param name="About">What it does.</param>
/// <param name="Inputs">In the order of the pins.</param>
/// <param name="Outputs">In the order of the pins.</param>
/// <param name="Then">The names of the white outputs. The one that needs no name is empty.</param>
/// <param name="OnlyCalculates">Whether it has no white wire.</param>
public sealed record ScriptBoxInfo(string Name, string About, IReadOnlyList<ScriptInput> Inputs, IReadOnlyList<ScriptPin> Outputs, IReadOnlyList<string> Then, bool OnlyCalculates)
{
    /// <summary>The boxes that every script can have, sorted by name.</summary>
    public static IReadOnlyList<ScriptBoxInfo> All
    {
        get;
    } = [.. ScriptOperations.All.Select(operation => new ScriptBoxInfo(operation.Name, operation.About, operation.Inputs, operation.Outputs, operation.Then ?? [], operation.OnlyCalculates))
        .Concat(ScriptSurfaces.Boxes).OrderBy(info => info.Name, StringComparer.Ordinal)];
}

/// <param name="Name">Its name.</param>
/// <param name="Type">A type of <see cref="ScriptTypes" />, or <see cref="Any" />. All that say any have the same one in one box.</param>
/// <param name="About">What it is for.</param>
public sealed record ScriptInput(string Name, string Type, string About)
{
    public const string Any = "any";

    /// <summary>As JSON. Null when it has to be set.</summary>
    public string? Default
    {
        get;
        init;
    }

    /// <summary>Whether the box does not work without it.</summary>
    public bool IsNeeded
    {
        get;
        init;
    }

    public double? Min
    {
        get;
        init;
    }

    public double? Max
    {
        get;
        init;
    }
}
