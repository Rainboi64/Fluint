//
// ModuleOverrideSet.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;

namespace Fluint.Layer.Storage;

/// <summary>
///     A read-only copy of the module overrides, taken at one moment.
/// </summary>
/// <param name="DisabledAssemblies">Normalised assembly names. The set ignores case.</param>
/// <param name="PreferredImplementations">Interface full name to implementation full name.</param>
public sealed record ModuleOverrideSet(
    IReadOnlySet<string> DisabledAssemblies,
    IReadOnlyDictionary<string, string> PreferredImplementations)
{
    /// <summary>
    ///     No overrides: every assembly loads and no implementation is preferred.
    /// </summary>
    public static ModuleOverrideSet Empty
    {
        get;
    } = new(new HashSet<string>(StringComparer.OrdinalIgnoreCase), new Dictionary<string, string>());

    /// <summary>Full names of module classes that are switched off one by one.</summary>
    public IReadOnlySet<string> DisabledImplementations
    {
        get;
        init;
    } = new HashSet<string>();

    /// <summary>
    ///     True when the assembly was disabled. Accepts any spelling
    ///     <see cref="NormalizeAssemblyName" /> accepts, so a <c>ModulePair.AssemblyPath</c> can be passed as is.
    /// </summary>
    public bool IsAssemblyDisabled(string assemblyName)
    {
        return DisabledAssemblies.Contains(NormalizeAssemblyName(assemblyName));
    }

    /// <summary>
    ///     Reduces the different ways an assembly is named to its simple name, so they all compare equal:
    ///     <c>/app/base/Fluint.Input.Base.dll</c>, <c>Fluint.Input.Base.dll</c>,
    ///     <c>Fluint.Input.Base, Version=1.0.0.0, Culture=neutral</c> and <c>Fluint.Input.Base</c>
    ///     all become <c>Fluint.Input.Base</c>.
    /// </summary>
    public static string NormalizeAssemblyName(string assemblyName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(assemblyName);

        var name = assemblyName.Trim();

        // "Name, Version=..., Culture=..." is a full assembly name; the simple name is the first part.
        var comma = name.IndexOf(',');
        if (comma >= 0)
        {
            name = name[..comma].TrimEnd();
        }

        // Both separators are cut by hand so that a Windows path is understood on macOS and the reverse.
        var separator = name.LastIndexOfAny(['/', '\\']);
        if (separator >= 0)
        {
            name = name[(separator + 1)..];
        }

        // Not Path.GetFileNameWithoutExtension: assembly names contain dots, and that would cut "Base"
        // off "Fluint.Input.Base".
        if (name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^4];
        }

        return name;
    }
}
