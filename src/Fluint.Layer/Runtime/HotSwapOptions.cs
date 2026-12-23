//
// HotSwapOptions.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Fluint.Layer.Runtime;

/// <summary>
///     The command-line switches about module versions. Building and swapping modules runs new code with all the
///     rights of the user, so it is off unless <c>--hotswap</c> names the one folder it may work in.
/// </summary>
/// <param name="SourceFolder">The folder after <c>--hotswap</c>, or null: hot swapping is off.</param>
/// <param name="SafeMode">
///     <c>--safe-mode</c>: ignore every stored module choice and every swapped module, for when one of them
///     keeps Fluint from starting.
/// </param>
/// <param name="Trial">
///     <c>--trial Name@3,Other@1</c>: this process only exists to try a module. The first entry is the candidate;
///     the others are the swapped versions the asking process runs.
/// </param>
public sealed record HotSwapOptions(
    string? SourceFolder,
    bool SafeMode,
    IReadOnlyList<KeyValuePair<string, int>> Trial)
{
    public const string HotSwapArgument = "--hotswap";
    public const string SafeModeArgument = "--safe-mode";
    public const string TrialArgument = "--trial";

    public static HotSwapOptions Parse(string[]? arguments)
    {
        arguments ??= [];
        var safeMode = IsSafeMode(arguments);
        var trial = (ValueOf(arguments, TrialArgument) ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(entry => entry.Split('@'))
            .Where(parts => parts.Length == 2)
            .Select(parts => KeyValuePair.Create(parts[0], int.Parse(parts[1], CultureInfo.InvariantCulture)))
            .ToArray();

        return new HotSwapOptions(safeMode ? null : ValueOf(arguments, HotSwapArgument), safeMode, trial);
    }

    public static bool IsSafeMode(string[]? arguments)
    {
        return arguments?.Contains(SafeModeArgument, StringComparer.OrdinalIgnoreCase) == true;
    }

    public static bool IsTrial(string[]? arguments)
    {
        return arguments?.Contains(TrialArgument, StringComparer.OrdinalIgnoreCase) == true;
    }

    private static string? ValueOf(string[] arguments, string name)
    {
        for (var index = 0; index < arguments.Length; index++)
        {
            if (arguments[index].StartsWith(name + "=", StringComparison.OrdinalIgnoreCase))
            {
                return arguments[index][(name.Length + 1)..];
            }

            if (string.Equals(arguments[index], name, StringComparison.OrdinalIgnoreCase))
            {
                if (index + 1 < arguments.Length && !arguments[index + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    return arguments[index + 1];
                }

                throw new ArgumentException($"{name} needs a value after it.");
            }
        }

        return null;
    }
}
