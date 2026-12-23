//
// MaterialColor.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;

namespace Fluint.Levels.Export;

/// <summary>
///     Levels know materials by name only. So that an exported level does not look uniformly grey before the real
///     materials are assigned, every name gets a colour of its own, always the same one.
/// </summary>
internal static class MaterialColor
{
    public static (double R, double G, double B) For(string material)
    {
        if (material.Length == 0)
        {
            return (0.7, 0.7, 0.7);
        }

        // string.GetHashCode differs from run to run; this does not (the FNV-1a hash).
        var hash = 2166136261u;
        foreach (var letter in material)
        {
            hash = (hash ^ letter) * 16777619;
        }

        hash ^= hash >> 15; // Similar names must not get similar colours.
        var hue = hash % 360 / 60.0;
        return (Channel(5), Channel(3), Channel(1));

        // From hue to red, green and blue, with a soft saturation and high brightness.
        double Channel(int shift)
        {
            var k = (shift + hue) % 6;
            return Math.Round(0.8 - 0.8 * 0.45 * Math.Clamp(Math.Min(k, 4 - k), 0, 1), 3);
        }
    }
}
