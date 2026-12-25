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
            JointKind.Cam => texts.Text("kind.cam", "Cam"),
            _ => texts.Text("kind.cable", "Cable")
        };
    }

    /// <summary>What a motor gives: 39.2 N·m or 240 N.</summary>
    public static string ForceOf(JointReading joint, double force)
    {
        return $"{Short(force)} {joint.ForceUnit}";
    }

    public static string LoadOf(double newtons)
    {
        return $"{Short(newtons)} N";
    }

    /// <summary>How far something has lifted off: 0.42 mm or 12.5 mm.</summary>
    public static string LengthOf(double metres)
    {
        return $"{Short(metres * 1000)} mm";
    }

    // Four digits are what one can read while it changes. No 0.0001 for what is really nothing.
    private static string Short(double value)
    {
        var size = Math.Abs(value);
        return value.ToString(size >= 1000 ? "0" : size >= 100 ? "0.0" : "0.00;-0.00;0.00", CultureInfo.InvariantCulture);
    }

    /// <summary>Where a joint is now: 12.5° or 0.35 m.</summary>
    public static string ValueOf(JointKind kind, double value)
    {
        return kind == JointKind.Slider ? string.Create(CultureInfo.InvariantCulture, $"{value:0.000} m") : string.Create(CultureInfo.InvariantCulture, $"{value:0.0}°");
    }
}
