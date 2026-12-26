//
// KeyNames.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;

namespace Fluint.Layer.Input;

/// <summary>What keys are called where a person or an agent reads and writes them: "W", "Space", "1", "[".</summary>
public static class KeyNames
{
    private static readonly Dictionary<Key, string> Names = Enum.GetValues<Key>().Where(key => key != Key.Unknown).Distinct().ToDictionary(key => key, NameOf);

    private static readonly Dictionary<string, Key> Keys = Known();

    public static string Of(Key key)
    {
        return Names.TryGetValue(key, out var name) ? name : key.ToString();
    }

    /// <summary>The key of a name, in capitals or not. The name of the <see cref="Key" /> itself counts too, such as LeftBracket.</summary>
    public static bool TryParse(string? name, out Key key)
    {
        key = Key.Unknown;
        return name != null && Keys.TryGetValue(name.Trim(), out key);
    }

    private static Dictionary<string, Key> Known()
    {
        var known = new Dictionary<string, Key>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, name) in Names)
        {
            known.TryAdd(name, key);
            known.TryAdd(key.ToString(), key);
        }

        known.TryAdd("Shift", Key.LeftShift);
        known.TryAdd("Alt", Key.LeftAlt);
        return known;
    }

    private static string NameOf(Key key)
    {
        return key switch
        {
            Key.LeftBracket => "[",
            Key.RightBracket => "]",
            Key.Comma => ",",
            Key.Period => ".",
            Key.Minus => "-",
            Key.Equal => "=",
            Key.Slash => "/",
            Key.Semicolon => ";",
            Key.GraveAccent => "`",
            Key.Escape => "Esc",
            Key.PageUp => "Page Up",
            Key.PageDown => "Page Down",
            >= Key.D0 and <= Key.D9 => ((char)key).ToString(),
            _ => key.ToString()
        };
    }
}
