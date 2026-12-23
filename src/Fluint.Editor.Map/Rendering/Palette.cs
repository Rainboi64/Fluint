//
// Palette.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Globalization;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;

namespace Fluint.Editor.Map.Rendering;

/// <summary>The colours of the map editor as numbers, read from <see cref="MapColors" /> in the theme settings.</summary>
internal sealed class Palette
{
    private static readonly Vector3 Light = Vector3.Normalize(new Vector3(0.45f, 1, 0.65f));

    public Palette(MapColors? colors = null)
    {
        colors ??= new MapColors();
        var defaults = new MapColors();
        Backdrop = Read(colors.Backdrop, defaults.Backdrop);
        Pane = Read(colors.Pane, defaults.Pane);
        Panel = Read(colors.Panel, defaults.Panel);
        Raised = Read(colors.Raised, defaults.Raised);
        Hover = Read(colors.Hover, defaults.Hover);
        Pressed = Read(colors.Pressed, defaults.Pressed);
        Border = Read(colors.Border, defaults.Border);
        Text = Read(colors.Text, defaults.Text);
        Muted = Read(colors.Muted, defaults.Muted);
        Faint = Read(colors.Faint, defaults.Faint);
        Accent = Read(colors.Accent, defaults.Accent);
        AccentHover = Read(colors.AccentHover, defaults.AccentHover);
        AccentPressed = Read(colors.AccentPressed, defaults.AccentPressed);
        Pending = Read(colors.Pending, defaults.Pending);
        Problem = Read(colors.Problem, defaults.Problem);
        Other = Read(colors.Other, defaults.Other);
        AxisX = Read(colors.AxisX, defaults.AxisX);
        AxisY = Read(colors.AxisY, defaults.AxisY);
        AxisZ = Read(colors.AxisZ, defaults.AxisZ);
        Wire = Read(colors.Wire, defaults.Wire);
        Entity = Read(colors.Entity, defaults.Entity);
        Hovered = Read(colors.Hovered, defaults.Hovered);
        Surface = Read(colors.Surface, defaults.Surface);
        GridMinor = Read(colors.GridMinor, defaults.GridMinor);
        GridMajor = Read(colors.GridMajor, defaults.GridMajor);
        GridCoarse = Read(colors.GridCoarse, defaults.GridCoarse);
        GroundMinor = Read(colors.GroundMinor, defaults.GroundMinor);
        GroundMajor = Read(colors.GroundMajor, defaults.GroundMajor);
    }

    // Red, green and blue, one byte each.
    public readonly uint Backdrop, Pane, Panel, Raised, Hover, Pressed, Border, Text, Muted,
        Faint, Accent, AccentHover, AccentPressed, Pending, Problem, Other, AxisX, AxisY,
        AxisZ, Wire, Entity, Hovered, Surface, GridMinor, GridMajor, GridCoarse, GroundMinor, GroundMajor;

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

    private static uint Read(string? text, string otherwise)
    {
        return TryRead(text, out var color) || TryRead(otherwise, out color) ? color : 0;
    }

    private static bool TryRead(string? text, out uint color)
    {
        text = text?.Trim().TrimStart('#') ?? "";
        color = 0;
        return text.Length == 6 && uint.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out color);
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
