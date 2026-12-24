//
// Texts.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Globalization;
using Fluint.Layer.Localization;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Editor;

/// <summary>The texts of this module in the language of the person.</summary>
internal static class Texts
{
    /// <param name="texts">The translations, or null for English.</param>
    /// <param name="name">Without the <c>machine.</c> in front.</param>
    /// <param name="english">What it says in English.</param>
    /// <param name="values">What stands for {0}, {1} and so on.</param>
    public static string Text(this ILocalizationManager? texts, string name, string english, params ReadOnlySpan<object> values)
    {
        // Not string.Format: a mistake in a translation must not end the panel.
        var text = texts?.Fetch($"machine.{name}", english) ?? english;
        for (var i = 0; i < values.Length; i++)
        {
            text = text.Replace($"{{{i}}}", Convert.ToString(values[i], CultureInfo.InvariantCulture));
        }

        return text;
    }

    public static string NameOf(this ILocalizationManager? texts, JointKind kind)
    {
        return kind switch
        {
            JointKind.Hinge => texts.Text("kind.hinge", "Hinge"),
            JointKind.Slider => texts.Text("kind.slider", "Slider"),
            JointKind.Fixed => texts.Text("kind.fixed", "Fixed"),
            JointKind.Gears => texts.Text("kind.gears", "Gears"),
            _ => texts.Text("kind.cable", "Cable")
        };
    }

    /// <summary>Where a joint is now: 12.5° or 0.35 m.</summary>
    public static string ValueOf(JointKind kind, double value)
    {
        return kind == JointKind.Slider ? string.Create(CultureInfo.InvariantCulture, $"{value:0.000} m") : string.Create(CultureInfo.InvariantCulture, $"{value:0.0}°");
    }
}
