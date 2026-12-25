//
// Texts.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Globalization;
using Fluint.Layer.Localization;
using Fluint.Layer.Measuring;

namespace Fluint.Measuring.Editor;

/// <summary>The texts of this module in the language of the person.</summary>
internal static class Texts
{
    /// <param name="texts">The translations, or null for English.</param>
    /// <param name="name">Without the <c>measuring.</c> in front.</param>
    /// <param name="english">What it says in English.</param>
    /// <param name="values">What stands for {0}, {1} and so on.</param>
    public static string Text(this ILocalizationManager? texts, string name, string english, params ReadOnlySpan<object> values)
    {
        // Not string.Format: a mistake in a translation must not end the editor.
        var text = texts?.Fetch($"measuring.{name}", english) ?? english;
        for (var i = 0; i < values.Length; i++)
        {
            text = text.Replace($"{{{i}}}", Convert.ToString(values[i], CultureInfo.InvariantCulture));
        }

        return text;
    }

    /// <summary>As it stands in the drawing: metres without the unit, because all of them are.</summary>
    public static string NumberOf(DimensionReading reading)
    {
        if (reading.Value is not { } value)
        {
            return "?";
        }

        var number = Math.Round(value, reading.Kind == DimensionKind.Angle ? 1 : 2).ToString("0.##", CultureInfo.InvariantCulture);
        return reading.Kind switch
        {
            DimensionKind.Angle => $"{number}°",
            DimensionKind.Circle => reading.IsRadius ? $"R {number}" : $"Ø {number}",
            _ => number
        };
    }

    public static string NameOf(this ILocalizationManager? texts, DimensionWay way)
    {
        return way switch
        {
            DimensionWay.X => texts.Text("way.x", "Only along x"),
            DimensionWay.Y => texts.Text("way.y", "Only up and down"),
            DimensionWay.Z => texts.Text("way.z", "Only along z"),
            DimensionWay.Top => texts.Text("way.top", "As seen from above"),
            DimensionWay.Front => texts.Text("way.front", "As seen from the front"),
            DimensionWay.Side => texts.Text("way.side", "As seen from the side"),
            _ => texts.Text("way.straight", "Straight")
        };
    }
}
