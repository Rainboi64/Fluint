//
// Texts.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Layer.Localization;

namespace Fluint.Commander;

internal static class Texts
{
    /// <param name="texts">Null for English.</param>
    /// <param name="name">Without the <c>commander.</c> in front.</param>
    /// <param name="english">What it says in English.</param>
    /// <param name="values">What stands for {0}, {1} and so on.</param>
    public static string Text(this ILocalizationManager? texts, string name, string english, params ReadOnlySpan<object> values)
    {
        // Not string.Format: a mistake in a translation must not end the panel.
        var text = texts?.Fetch($"commander.{name}", english) ?? english;
        for (var i = 0; i < values.Length; i++)
        {
            text = text.Replace($"{{{i}}}", values[i].ToString());
        }

        return text;
    }

    /// <summary>One short line of something that can be long, such as the output of a command or an answer.</summary>
    public static string Short(this string text, int most)
    {
        var line = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length <= most ? line : $"{line[..(most - 1)].TrimEnd()}…";
    }

    /// <summary>The first sentence of an answer, without the signs that make text bold or a heading.</summary>
    public static string FirstSentence(this string text, int most)
    {
        var start = text.TrimStart('#', '*', '-', '>', ' ', '\n', '\r', '\t');
        var end = 0;
        while (end < start.Length && start[end] is not ('\n' or '\r')
                                  && !(start[end] is '.' or '!' or '?' && (end + 1 == start.Length || char.IsWhiteSpace(start[end + 1]))))
        {
            end++;
        }

        var sentence = start[..Math.Min(end < start.Length && !char.IsWhiteSpace(start[end]) ? end + 1 : end, start.Length)];
        return sentence.Replace("**", "").Replace("`", "").Short(most);
    }
}
