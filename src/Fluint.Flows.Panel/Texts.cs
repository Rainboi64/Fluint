//
// Texts.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Globalization;
using Fluint.Layer.Localization;
using Fluint.Layer.Playing;

namespace Fluint.Flows.Panel;

/// <summary>The texts of the panel in the language of the person.</summary>
internal static class Texts
{
    /// <param name="texts">The translations, or null for English.</param>
    /// <param name="name">Without the <c>flow.</c> in front.</param>
    /// <param name="english">What it says in English.</param>
    /// <param name="values">What stands for {0}, {1} and so on.</param>
    public static string Text(this ILocalizationManager? texts, string name, string english, params ReadOnlySpan<object> values)
    {
        // Not string.Format: a mistake in a translation must not end the panel.
        var text = texts?.Fetch($"flow.{name}", english) ?? english;
        for (var i = 0; i < values.Length; i++)
        {
            text = text.Replace($"{{{i}}}", Convert.ToString(values[i], CultureInfo.InvariantCulture));
        }

        return text;
    }

    public static string NameOf(this ILocalizationManager? texts, FlowKind kind)
    {
        return kind switch
        {
            FlowKind.Any => texts.Text("kind.any", "anything"),
            FlowKind.Number => texts.Text("kind.number", "numbers"),
            FlowKind.Place => texts.Text("kind.place", "places"),
            FlowKind.Block => texts.Text("kind.block", "blocks"),
            FlowKind.Cell => texts.Text("kind.cell", "cells"),
            _ => texts.Text("kind.space", "spaces")
        };
    }

    /// <summary>A number as short as it can be read at a glance: 950, 12.4k, 3.1M.</summary>
    public static string Short(double number)
    {
        var size = Math.Abs(number);
        var (part, sign) = size >= 1e9 ? (number / 1e9, "G") : size >= 1e6 ? (number / 1e6, "M") : size >= 1e4 ? (number / 1e3, "k") : (number, "");
        return part.ToString(Math.Abs(part) >= 100 ? "0" : Math.Abs(part) >= 10 || sign.Length > 0 ? "0.#" : "0.##", CultureInfo.InvariantCulture) + sign;
    }
}
