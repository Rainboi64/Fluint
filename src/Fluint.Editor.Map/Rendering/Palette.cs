//
// Palette.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Rendering;

/// <summary>Every colour of the map editor, in one place.</summary>
/// <remarks>
///     The surfaces are quiet greys with a little blue, so that colour always means something: amber is the selection and what
///     can be grabbed, mint is not built yet, violet belongs to somebody else, and red, green and blue are the axes and
///     nothing else.
/// </remarks>
internal static class Palette
{
    // Surfaces, from the back to the front.
    public const uint Backdrop = 0x101216, Pane = 0x16191E, Panel = 0x1C1F25, Raised = 0x262A32, Hover = 0x313742, Pressed = 0x3B4250,
        Border = 0x2A2F38;

    public const uint Text = 0xDDE1E8, Muted = 0x8D95A3, Faint = 0x5E6673;
    public const uint Accent = 0xF2B155, Pending = 0x6FD6B4, Problem = 0xF07A72, Other = 0xAE8CFF;
    public const uint AxisX = 0xE5626B, AxisY = 0x7DC25F, AxisZ = 0x5A9CF0;

    // In the views.
    public const uint Wire = 0x8C98AB, Entity = 0x5CC4D6, Hovered = 0xF7F9FC;
    public const uint GridMinor = 0x1D2127, GridMajor = 0x272C34, GridCoarse = 0x343B46;

    private static readonly Vector3 Light = Vector3.Normalize(new Vector3(0.45f, 1, 0.65f));

    public static uint Of(MapColor color)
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
    public static Vector3 Shade(string material, bool isEntity, Vector3 normal)
    {
        var color = isEntity ? Rgb(Entity) : material.Length == 0 ? new Vector3(0.60f, 0.62f, 0.66f) : Tint(material);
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
