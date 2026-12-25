//
// NewNames.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Levels;

namespace Fluint.Levels.Operations;

/// <summary>Names for thousands of things. To ask the context for each would look through all of them every time.</summary>
internal sealed class NewNames(LevelDocument document)
{
    private readonly Dictionary<string, int> _last = new(StringComparer.Ordinal);
    private readonly HashSet<string> _taken = [.. document.Objects().Select(document.NameOf)];

    public string Numbered(string name)
    {
        var number = _last.GetValueOrDefault(name);
        string numbered;
        do
        {
            numbered = string.Create(CultureInfo.InvariantCulture, $"{name}-{++number}");
        } while (!_taken.Add(numbered));

        _last[name] = number;
        return numbered;
    }

    public string Free(string name)
    {
        return _taken.Add(name) ? name : Numbered(name);
    }

    /// <summary>The next one after a name that has a number: after post-1 comes post-2, not post-1-1.</summary>
    public string Next(string name)
    {
        var dash = name.LastIndexOf('-');
        return Numbered(dash > 0 && int.TryParse(name.AsSpan(dash + 1), NumberStyles.None, CultureInfo.InvariantCulture, out _) ? name[..dash] : name);
    }
}
