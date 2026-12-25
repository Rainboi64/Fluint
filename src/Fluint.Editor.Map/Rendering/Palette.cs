//
// Palette.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;

namespace Fluint.Editor.Map.Rendering;

/// <summary>The colours of the map editor as numbers, read from the theme of Fluint.</summary>
internal sealed class Palette(ThemeValues theme)
{
    /// <summary>Direction, and the light that is everywhere.</summary>
    public static readonly Vector4 Light = new(Vector3.Normalize(new Vector3(0.45f, 1, 0.65f)), 0.5f);

    /// <summary>How much the direction counts, how much brighter the east is than the west, and the darkest there is.</summary>
    public static readonly Vector4 Shades = new(0.36f, 0.06f, 0.16f, 0);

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

    public uint AccentFill => theme[ThemeColor.AccentFill];

    /// <summary>What is written on it.</summary>
    public uint OnAccentFill => theme[theme.TextOn(ThemeColor.AccentFill)];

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

    public static Vector3 Rgb(uint color)
    {
        return new Vector3((color >> 16) & 255, (color >> 8) & 255, color & 255) / 255f;
    }

    /// <summary>The opposite of <see cref="Rgb" />.</summary>
    public static uint Packed(Vector3 color)
    {
        return ((uint)MathF.Round(Math.Clamp(color.X, 0, 1) * 255) << 16) | ((uint)MathF.Round(Math.Clamp(color.Y, 0, 1) * 255) << 8) | (uint)MathF.Round(Math.Clamp(color.Z, 0, 1) * 255);
    }

    /// <summary>Any colour of the theme.</summary>
    public uint Of(ThemeColor color)
    {
        return theme[color];
    }

    /// <summary>Halfway between two colours.</summary>
    public static uint Between(uint a, uint b)
    {
        return (((a ^ b) & 0xFEFEFE) >> 1) + (a & b);
    }

    /// <summary>A colour in the light of the 3D view, which only depends on the direction, so that edges can be told apart.</summary>
    public static Vector3 Shade(Vector3 color, Vector3 normal)
    {
        var light = Light.W + Shades.X * Vector3.Dot(normal, new Vector3(Light.X, Light.Y, Light.Z)) + Shades.Y * normal.X;
        return color * Math.Clamp(light, Shades.Z, 1);
    }
}
