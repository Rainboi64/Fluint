//
// MaterialPalette.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Materials;

namespace Fluint.Levels.Queries;

/// <summary>Guesses colours from words such as "grass" and "dark" in the names of materials.</summary>
/// <remarks>
///     Names are free text, so this looks for words in them: what it is made of (<c>brick</c>), which part of a
///     building it is when that is all there is (<c>roof</c>), a colour (<c>red</c>) and <c>dark</c> or <c>light</c>. The
///     last word that fits wins, because English puts what something is at the end: a "wood stone" is a stone. Anything
///     else gets one of many quiet colours, chosen by a <i>hash</i>: a number calculated from the letters.
/// </remarks>
/// <param name="materials">The files of materials. Null when no loaded module reads them.</param>
/// <param name="scripts">The materials that a script calculates. Null when no loaded module compiles them.</param>
public sealed class MaterialPalette(IMaterials? materials = null, IMaterialScripts? scripts = null) : IMaterialPalette
{
    private static readonly MaterialColor Unnamed = new(0xd2, 0xd2, 0xd0);
    private static readonly MaterialColor White = new(255, 255, 255);
    private static readonly MaterialColor Missing = new(0xe0, 0x21, 0x8a); // Nothing in a level looks like this by accident.

    public MaterialColor ColorOf(LevelDocument document, string material)
    {
        ArgumentNullException.ThrowIfNull(document);
        return Chosen(document, material) ?? Guess(material);
    }

    public MaterialColor TintOf(LevelDocument document, string material)
    {
        ArgumentNullException.ThrowIfNull(document);
        return document.ColorSetFor(material) ?? (scripts?.Find(material) != null ? null : materials?.Find(material)?.Surface.Color) ?? White;
    }

    private MaterialColor? Chosen(LevelDocument document, string material)
    {
        return document.ColorSetFor(material) ?? scripts?.Find(material)?.Average.Color ?? materials?.Find(material)?.Surface.Color;
    }

    public MaterialColor Guess(string material)
    {
        ArgumentNullException.ThrowIfNull(material);
        if (material.Length == 0)
        {
            return Unnamed;
        }

        if (material == PrefabContent.PlaceholderMaterial)
        {
            return Missing;
        }

        var words = Words(material);
        var substance = Last(words, Substance);
        var part = substance == null ? Last(words, Part) ?? Last(words, word => word == "tile" ? 0xd5dcddu : null) : null;
        var tint = Last(words, Tint);
        var hash = Hash(material);
        var (r, g, b) = (substance ?? part, tint) switch
        {
            // "white wood" is mostly white, but not as white as paint.
            ({ } made, { } painted) => Mix(Rgb(made), Rgb(painted), 0.65),
            ({ } made, null) => Rgb(made),
            (null, { } painted) => Rgb(painted),
            _ => Quiet(hash)
        };

        // Oak wood and pine wood are both wood, but should not look the same. "wood" itself is exactly the table's.
        var light = words.Count > 1 && tint == null ? 0.93 + hash % 15 / 100.0 : 1;
        light *= words.Contains("dark") ? 0.62 : words.Contains("light") || words.Contains("bright") || words.Contains("pale") ? 1.25 : 1;
        return new MaterialColor(Channel(r * light), Channel(g * light), Channel(b * light));
    }

    private static uint? Substance(string word)
    {
        return word switch
        {
            "grass" or "lawn" or "turf" or "moss" => 0x6f9b4b,
            "leaf" or "leave" or "foliage" or "hedge" or "bush" or "plant" => 0x4f7f3d,
            "dirt" or "earth" or "soil" or "mud" => 0x7a5c40,
            "sand" or "beach" => 0xdbc48e,
            "gravel" or "pebble" => 0xa39c90,
            "snow" => 0xf2f5f7,
            "ice" => 0xbfe0ec,
            "wood" or "timber" or "plank" or "oak" or "pine" or "log" or "parquet" => 0xa9774a,
            "walnut" or "mahogany" => 0x6b4329,
            "bark" => 0x5d4735,
            "brick" => 0xa9553f,
            "terracotta" or "clay" => 0xc0694a,
            "stone" or "rock" or "cobble" or "granite" => 0x8f8d88,
            "slate" => 0x5f6872,
            "marble" => 0xe6e4df,
            "concrete" or "cement" => 0xa6a6a2,
            "asphalt" or "tarmac" or "road" => 0x4b4c4e,
            "plaster" or "stucco" or "gypsum" or "drywall" => 0xe8e0d0,
            "paint" or "wallpaper" => 0xe3dccb,
            "glass" or "window" => 0xa9d3e2,
            "water" or "pool" or "sea" or "river" => 0x4a90b8,
            "lava" => 0xe2571e,
            "metal" or "steel" or "aluminium" or "aluminum" or "tin" or "zinc" => 0xa3abb3,
            "iron" => 0x6d7278,
            "rust" => 0x9a5b34,
            "copper" => 0xb87348,
            "brass" or "bronze" or "gold" => 0xc9a24b,
            "fabric" or "cloth" or "linen" or "cotton" or "bed" => 0xc8c0d2,
            "carpet" or "rug" => 0x9a5560,
            "leather" => 0x8a5a3c,
            "ceramic" or "porcelain" => 0xe9edee,
            "plastic" => 0xd4d7da,
            "rubber" => 0x3c3d3f,
            "paper" => 0xf0ebdd,
            "thatch" or "straw" or "hay" => 0xc9a95c,
            _ => null
        };
    }

    // Words for a place rather than a stuff, so "brick wall" is brick.
    private static uint? Part(string word)
    {
        return word switch
        {
            "wall" => 0xe3dccb,
            "ceiling" => 0xefece4,
            "floor" => 0xb09a7c,
            "roof" => 0x99523f,
            "bathroom" or "kitchen" => 0xd5dcdd,
            "door" => 0x8c5e3a,
            "ground" or "terrain" => 0x85784f,
            "path" or "pavement" or "sidewalk" => 0xb3aca0,
            "trim" or "frame" or "sill" => 0xeeebe3,
            "stair" or "step" => 0xa08f78,
            _ => null
        };
    }

    private static uint? Tint(string word)
    {
        return word switch
        {
            "red" => 0xb8403a,
            "orange" => 0xdc8238,
            "yellow" => 0xe2c04a,
            "green" => 0x5a9a50,
            "teal" or "turquoise" => 0x3f9c98,
            "blue" => 0x4672b4,
            "purple" or "violet" => 0x7f5aa8,
            "pink" => 0xdf94ac,
            "brown" => 0x80563a,
            "beige" or "cream" or "ivory" => 0xe8dcc0,
            "white" => 0xf4f3f0,
            "black" => 0x2f3033,
            "grey" or "gray" or "silver" => 0x9a9c9f,
            _ => null
        };
    }

    // "stoneFloor_2", "Stone floor" and "stone-floors" are all stone, floor.
    private static List<string> Words(string name)
    {
        var words = new List<string>();
        var start = 0;
        for (var i = 0; i <= name.Length; i++)
        {
            var ends = i == name.Length || !char.IsLetter(name[i]);
            if (ends || (i > start && char.IsUpper(name[i]) && char.IsLower(name[i - 1])))
            {
                if (i > start)
                {
                    words.Add(name[start..i].ToLowerInvariant());
                }

                start = ends ? i + 1 : i;
            }
        }

        return words;
    }

    private static uint? Last(List<string> words, Func<string, uint?> find)
    {
        return Enumerable.Reverse(words).Select(Whole).FirstOrDefault(color => color != null)
               ?? Enumerable.Reverse(words).Select(AtAnEnd).FirstOrDefault(color => color != null);

        uint? Whole(string word)
        {
            return find(word) ?? (word.EndsWith('s') ? find(word[..^1]) : null);
        }

        // "sandstone", "wooden", "grassy": the beginning or end is a word of four letters or more. The end first.
        uint? AtAnEnd(string word)
        {
            for (var length = word.Length - 1; length >= 4; length--)
            {
                if ((find(word[^length..]) ?? find(word[..length])) is { } color)
                {
                    return color;
                }
            }

            return null;
        }
    }

    // FNV-1a. Not GetHashCode, which gives different numbers every time the program starts.
    private static uint Hash(string name)
    {
        var hash = 2166136261u;
        foreach (var letter in name)
        {
            hash = (hash ^ letter) * 16777619;
        }

        return hash ^ (hash >> 15); // Similar names must not get similar colours.
    }

    private static (double, double, double) Quiet(uint hash)
    {
        var hue = hash % 360 / 60.0;
        var bright = 0.68 + (hash >> 9) % 5 * 0.04;
        return (Channel(5), Channel(3), Channel(1));

        // From hue to red, green and blue, with little saturation, so that it does not shout next to real materials.
        double Channel(int shift)
        {
            var k = (shift + hue) % 6;
            return 255 * bright * (1 - 0.32 * Math.Clamp(Math.Min(k, 4 - k), 0, 1));
        }
    }

    private static (double R, double G, double B) Rgb(uint color)
    {
        return ((color >> 16) & 255, (color >> 8) & 255, color & 255);
    }

    private static (double, double, double) Mix((double R, double G, double B) a, (double R, double G, double B) b, double share)
    {
        return (a.R + (b.R - a.R) * share, a.G + (b.G - a.G) * share, a.B + (b.B - a.B) * share);
    }

    private static byte Channel(double value)
    {
        return (byte)Math.Round(Math.Clamp(value, 0, 255));
    }
}
