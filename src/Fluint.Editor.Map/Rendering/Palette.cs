//
// Palette.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;

namespace Fluint.Editor.Map.Rendering;

/// <summary>The colours of the map editor as numbers, read from the theme of Fluint.</summary>
internal sealed class Palette(ThemeValues theme)
{
    private static readonly Vector3 Light = Vector3.Normalize(new Vector3(0.45f, 1, 0.65f));

    /// <summary>Another number when the theme changed. What was drawn or copied with the old colours has to be made again.</summary>
    public int Version => theme.Version;

    // Red, green and blue, one byte each.
    public uint Backdrop => theme[ThemeColor.Backdrop];

    public uint Pane => theme[ThemeColor.Pane];

    public uint Panel => theme[ThemeColor.Panel];

    public uint Raised => theme[ThemeColor.Raised];

    public uint Hover => theme[ThemeColor.Hover];

    public uint Pressed => theme[ThemeColor.Pressed];

    public uint Border => theme[ThemeColor.Border];

    public uint Text => theme[ThemeColor.Text];

    public uint Muted => theme[ThemeColor.Muted];

    public uint Faint => theme[ThemeColor.Faint];

    public uint Accent => theme[ThemeColor.Accent];

    public uint AccentHover => theme[ThemeColor.AccentHover];

    public uint AccentPressed => theme[ThemeColor.AccentPressed];

    public uint Pending => theme[ThemeColor.Pending];

    public uint Problem => theme[ThemeColor.Problem];

    public uint Other => theme[ThemeColor.Other];

    public uint AxisX => theme[ThemeColor.AxisX];

    public uint AxisY => theme[ThemeColor.AxisY];

    public uint AxisZ => theme[ThemeColor.AxisZ];

    public uint Wire => theme[ThemeColor.Wire];

    public uint Entity => theme[ThemeColor.Entity];

    public uint Hovered => theme[ThemeColor.Hovered];

    public uint Surface => theme[ThemeColor.Surface];

    public uint GridMinor => theme[ThemeColor.GridMinor];

    public uint GridMajor => theme[ThemeColor.GridMajor];

    public uint GridCoarse => theme[ThemeColor.GridCoarse];

    public uint GroundMinor => theme[ThemeColor.GroundMinor];

    public uint GroundMajor => theme[ThemeColor.GroundMajor];

    public uint Of(MapColor color)
    {
        return color switch
        {
            MapColor.Text => Text,
            MapColor.Muted => Muted,
            MapColor.Accent => Accent,
            MapColor.Pending => Pending,
            MapColor.Problem => Problem,
            MapColor.AxisX => AxisX,
            MapColor.AxisY => AxisY,
            _ => AxisZ
        };
    }

    public static Vector3 Rgb(uint color)
    {
        return new Vector3((color >> 16) & 255, (color >> 8) & 255, color & 255) / 255f;
    }

    /// <summary>
    ///     The colour of a face in the 3D view. Until there are textures, every material name gets a quiet colour of its own,
    ///     always the same one; the light only depends on the direction, so that edges can be told apart.
    /// </summary>
    public Vector3 Shade(string material, bool isEntity, Vector3 normal)
    {
        var color = isEntity ? Rgb(Entity) : material.Length == 0 ? Rgb(Surface) : Tint(material);
        var light = 0.5f + 0.36f * Vector3.Dot(normal, Light) + 0.06f * normal.X;
        return color * Math.Clamp(light, 0.16f, 1);
    }

    private static Vector3 Tint(string material)
    {
        // Not GetHashCode: that is a different number in every run of the program.
        var hash = 2166136261u;
        foreach (var letter in material)
        {
            hash = (hash ^ letter) * 16777619;
        }

        hash ^= hash >> 15;
        var hue = hash % 360 / 60f;
        var brightness = 0.58f + (hash >> 12) % 100 / 100f * 0.16f;
        var strength = 0.26f;
        return new Vector3(Channel(0), Channel(4), Channel(2)) * brightness;

        float Channel(int shift)
        {
            var part = Math.Abs((hue + shift) % 6 - 3) - 1;
            return 1 - strength + strength * Math.Clamp(part, 0, 1);
        }
    }
}
