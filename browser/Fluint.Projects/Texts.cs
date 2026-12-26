//
// Texts.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Globalization;
using Fluint.Layer.Localization;

namespace Fluint.Projects;

internal static class Texts
{
    /// <summary>A text of this module. The English is in the code, and is what is shown when nobody has translated it.</summary>
    public static string Text(this ILocalizationManager? texts, string name, string english, params ReadOnlySpan<object> values)
    {
        var text = texts?.Fetch($"projects.{name}", english) ?? english;
        for (var i = 0; i < values.Length; i++)
        {
            text = text.Replace($"{{{i}}}", string.Format(CultureInfo.InvariantCulture, "{0}", values[i]), StringComparison.Ordinal);
        }

        return text;
    }

    /// <summary>"3 MB", and "less than 1 MB" for something small.</summary>
    public static string SizeOf(this ILocalizationManager? texts, long bytes)
    {
        return bytes switch
        {
            < 1_000_000 => texts.Text("size.small", "less than 1 MB"),
            < 1_000_000_000 => texts.Text("size.mb", "{0} MB", bytes / 1_000_000),
            _ => texts.Text("size.gb", "{0} GB", (bytes / 1e9).ToString("0.#", CultureInfo.InvariantCulture))
        };
    }

    /// <summary>How long ago something was.</summary>
    public static string Ago(this ILocalizationManager? texts, DateTime time, DateTime now)
    {
        var passed = now - time;
        return passed.TotalMinutes < 1 ? texts.Text("ago.now", "just now")
            : passed.TotalHours < 1 ? texts.Text("ago.minutes", "{0} min ago", (int)passed.TotalMinutes)
            : passed.TotalDays < 1 ? texts.Text("ago.hours", "{0} h ago", (int)passed.TotalHours)
            : time.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }
}
