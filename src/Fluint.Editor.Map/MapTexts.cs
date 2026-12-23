//
// MapTexts.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Layer.Localization;

namespace Fluint.Editor.Map;

/// <summary>The words of the map editor, in the language the person chose.</summary>
internal static class MapTexts
{
    /// <param name="texts">Null when no loaded module translates; then it is English.</param>
    /// <param name="name">Without the <c>map.</c> in front.</param>
    /// <param name="english">What it says in English.</param>
    /// <param name="values">What stands for {0}, {1} and so on.</param>
    public static string Of(ILocalizationManager? texts, string name, string english, params ReadOnlySpan<object> values)
    {
        // Not string.Format: a mistake in a translation must not end the editor.
        var text = texts?.Fetch($"map.{name}", english) ?? english;
        for (var i = 0; i < values.Length; i++)
        {
            text = text.Replace($"{{{i}}}", values[i].ToString());
        }

        return text;
    }
}
