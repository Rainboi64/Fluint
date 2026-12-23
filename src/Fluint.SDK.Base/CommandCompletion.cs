//
// CommandCompletion.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;

namespace Fluint.SDK.Base;

/// <summary>
///     Works out what the Tab key offers. Kept apart from the key handling so it can be tested without a
///     terminal.
/// </summary>
public static class CommandCompletion
{
    /// <summary>
    ///     The names that start with <paramref name="typed" />, in alphabetical order. Nothing is offered once
    ///     the line has a space in it: by then the command name is finished and the arguments follow.
    /// </summary>
    public static string[] Complete(string typed, IEnumerable<string> names)
    {
        typed ??= "";

        if (typed.Contains(' '))
        {
            return [];
        }

        return names
            .Where(name => name.StartsWith(typed, StringComparison.OrdinalIgnoreCase))
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
    }
}
