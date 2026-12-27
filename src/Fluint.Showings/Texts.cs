//
// Texts.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Layer.Localization;

namespace Fluint.Showings;

internal static class Texts
{
    /// <param name="texts">Null for English.</param>
    /// <param name="name">Without the <c>showings.</c> in front.</param>
    /// <param name="english">What it says in English.</param>
    /// <param name="values">What stands for {0}, {1} and so on.</param>
    public static string Text(this ILocalizationManager? texts, string name, string english, params ReadOnlySpan<object> values)
    {
        var text = texts?.Fetch($"showings.{name}", english) ?? english;
        for (var i = 0; i < values.Length; i++)
        {
            text = text.Replace($"{{{i}}}", values[i].ToString());
        }

        return text;
    }
}
