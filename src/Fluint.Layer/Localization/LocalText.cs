//
// LocalText.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;

namespace Fluint.Layer.Localization;

/// <summary>A sentence that is made in one place and read in another, by somebody whose language only the reader knows.</summary>
/// <param name="Name">The name of its record, see <see cref="ILocalizationManager.Fetch(string, string)" />.</param>
/// <param name="English">What it says in English.</param>
/// <param name="Values">What stands for {0}, {1} and so on.</param>
public sealed record LocalText(string Name, string English, params IReadOnlyList<string> Values)
{
    /// <summary>The name of an object as a value: in quotes, because any name has to read well in the middle of a sentence.</summary>
    public static string Called(string name)
    {
        return $"\"{name}\"";
    }

    /// <summary>The sentence in the language of the person, or in English without a manager.</summary>
    public string In(ILocalizationManager? texts)
    {
        // Not string.Format: a mistake in a translation must not end whoever shows it.
        var text = texts?.Fetch(Name, English) ?? English;
        for (var i = 0; i < Values.Count; i++)
        {
            text = text.Replace($"{{{i}}}", Values[i]);
        }

        return text;
    }

    public override string ToString()
    {
        return In(null);
    }
}
