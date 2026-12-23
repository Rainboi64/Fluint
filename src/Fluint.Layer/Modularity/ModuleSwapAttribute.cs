//
// ModuleSwapAttribute.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;

namespace Fluint.Layer.Modularity;

/// <summary>
///     States, for a whole module DLL, how it may be replaced:
///     <c>[assembly: ModuleSwap(SwapLevel.Live)]</c>.
/// </summary>
/// <remarks>
///     It is read from the file before the DLL is loaded, because it decides which load context the DLL goes
///     into. A module without it counts as <see cref="SwapLevel.RestartRequired" />: being unloadable is a
///     promise the author makes (see the rules in <c>docs/articles/module-hot-swap.md</c>), not something the
///     loader can assume.
/// </remarks>
[AttributeUsage(AttributeTargets.Assembly)]
public sealed class ModuleSwapAttribute : Attribute
{
    public ModuleSwapAttribute(SwapLevel level, string? reason = null)
    {
        Level = level;
        Reason = reason;
    }

    public SwapLevel Level
    {
        get;
    }

    /// <summary>Why it is not live, in words a user understands.</summary>
    public string? Reason
    {
        get;
    }
}
