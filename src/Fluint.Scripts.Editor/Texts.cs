//
// Texts.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Globalization;
using Fluint.Layer.Localization;

namespace Fluint.Scripts.Editor;

/// <summary>The texts of this module in the language of the person.</summary>
internal static class Texts
{
    /// <param name="texts">The translations, or null for English.</param>
    /// <param name="name">Without the <c>script.</c> in front.</param>
    /// <param name="english">What it says in English.</param>
    /// <param name="values">What stands for {0}, {1} and so on.</param>
    public static string Text(this ILocalizationManager? texts, string name, string english, params ReadOnlySpan<object> values)
    {
        // Not string.Format: a mistake in a translation must not end the panel.
        var text = texts?.Fetch($"script.{name}", english) ?? english;
        for (var i = 0; i < values.Length; i++)
        {
            text = text.Replace($"{{{i}}}", Convert.ToString(values[i], CultureInfo.InvariantCulture));
        }

        return text;
    }
}
