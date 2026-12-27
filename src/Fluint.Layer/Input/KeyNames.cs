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

    // Every letter and sign that a keyboard of another country has somewhere else. The digits stay where they are, also where Shift is needed for them.
    private static readonly Key[] Moving =
    [
        .. Enumerable.Range((int)Key.A, 26).Select(key => (Key)key), Key.Apostrophe, Key.Comma, Key.Minus, Key.Period, Key.Slash, Key.Semicolon, Key.Equal, Key.LeftBracket, Key.Backslash, Key.RightBracket, Key.GraveAccent
    ];

    private static Dictionary<Key, string> _printed = [];

    /// <summary>
    ///     What a person reads on a key of their own keyboard: a <see cref="Key" /> is a place, and where an American keyboard has Q, a French one has A.
    ///     For everything that is shown to them. What is written into files and sent to commands has the names of <see cref="Of" />.
    /// </summary>
    public static string OnKeyboard(Key key)
    {
        return _printed.TryGetValue(key, out var name) ? name : Of(key);
    }

    /// <summary>Learns what is on the keyboard. The window calls it at the start and when that may have changed, on the main thread.</summary>
    /// <param name="labelOf">
    ///     What the system writes with a key alone, or null when it does not say. Letters that are not Latin are left out: such keyboards have the Latin ones on them as well.
    /// </param>
    public static void Learn(Func<Key, string?> labelOf)
    {
        ArgumentNullException.ThrowIfNull(labelOf);
        var printed = new Dictionary<Key, string>();
        foreach (var key in Moving)
        {
            if (labelOf(key)?.Trim() is [> ' ' and < '\u0100' and not '\u007f' and var sign] && char.ToUpperInvariant(sign).ToString() is var name && name != Of(key))
            {
                printed[key] = name;
            }
        }

        _printed = printed;
    }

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
            Key.Apostrophe => "'",
            Key.Backslash => "\\",
            Key.Escape => "Esc",
            Key.PageUp => "Page Up",
            Key.PageDown => "Page Down",
            >= Key.D0 and <= Key.D9 => ((char)key).ToString(),
            _ => key.ToString()
        };
    }
}
