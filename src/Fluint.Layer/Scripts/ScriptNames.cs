//
// ScriptNames.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Linq;

namespace Fluint.Layer.Scripts;

/// <summary>Names for boxes that nobody has given one.</summary>
public static class ScriptNames
{
    /// <summary>What a new box is called: <c>any-of</c> is "any of", and <c>set:Fire</c> is "Fire". When there is one already, it gets a number.</summary>
    public static string For(ScriptDocument script, string function, string kind)
    {
        ArgumentNullException.ThrowIfNull(kind);
        var name = kind[(kind.LastIndexOf(':') + 1)..];
        var plain = new string([.. name.Replace('-', ' ').Replace('.', ' ').Replace('_', ' ').Where(letter => char.IsLetterOrDigit(letter) || letter is ' ' or '_')]).Trim();
        return Free(script, function, plain.Length == 0 ? "box" : plain);
    }

    /// <summary>The wanted name, with a number when it is taken.</summary>
    public static string Free(ScriptDocument script, string function, string wanted)
    {
        return Free(wanted, name => IsTaken(script, function, name));
    }

    public static string Free(string wanted, Func<string, bool> isTaken)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        ArgumentNullException.ThrowIfNull(isTaken);
        // "count 2" becomes "count 3" and not "count 2 2".
        var end = wanted.LastIndexOf(' ');
        var word = end > 0 && int.TryParse(wanted.AsSpan(end + 1), out _) ? wanted[..end] : wanted;
        var name = wanted;
        for (var number = 2; isTaken(name); number++)
        {
            name = $"{word} {number}";
        }

        return name;
    }

    /// <summary>Whether a box or a comment has this name.</summary>
    public static bool IsTaken(ScriptDocument script, string function, string name)
    {
        ArgumentNullException.ThrowIfNull(script);
        return script.Boxes.Any(box => box.In == function && box.Name == name) || script.Notes.Any(note => note.In == function && note.Name == name);
    }
}
