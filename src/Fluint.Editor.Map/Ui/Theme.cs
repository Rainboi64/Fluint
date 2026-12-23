//
// Theme.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Editor.Map.Rendering;
using Fluint.Layer.UI;
using ImGuiNET;
using Vector2 = System.Numerics.Vector2;
using Vector4 = System.Numerics.Vector4;

namespace Fluint.Editor.Map.Ui;

/// <summary>The theme of Fluint as the panels of this editor use it, and small helpers for drawing.</summary>
/// <remarks>ImGui's own style is set from the same theme for the whole program, so only what is drawn by hand is here.</remarks>
internal sealed class Theme(ThemeValues values)
{
    public const float Small = 13;

    private ThemeValues _values = values;

    public Palette Palette
    {
        get;
        private set;
    } = new(values);

    /// <summary>Between two things next to each other.</summary>
    public float Space => _values[ThemeSize.ItemSpacing].X;

    /// <summary>Between the edge of a panel and what is in it.</summary>
    public float Padding => _values[ThemeSize.WindowPadding].X;

    /// <summary>The space inside a panel that wants a little more or less of it than the theme says.</summary>
    public Vector2 Inside(float x, float y)
    {
        var padding = _values[ThemeSize.WindowPadding];
        return Vector2.Max(new Vector2(padding.X + x, padding.Y + y), Vector2.Zero);
    }

    /// <summary>Takes over a changed theme. Call it at the start of a frame.</summary>
    public void Update(ThemeValues values)
    {
        if (values.Version != _values.Version)
        {
            (_values, Palette) = (values, new Palette(values));
        }
    }

    public static uint Color(uint rgb, float opacity = 1)
    {
        // ImGui wants the bytes the other way round, and the opacity in front.
        var alpha = (uint)(Math.Clamp(opacity, 0, 1) * 255 + 0.5f);
        return (alpha << 24) | ((rgb & 0xFF) << 16) | (rgb & 0xFF00) | ((rgb >> 16) & 0xFF);
    }

    public static Vector4 Vector(uint rgb, float opacity = 1)
    {
        return new Vector4(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, opacity);
    }

    public static float Width(string text, float size)
    {
        return ImGui.CalcTextSize(text).X * size / ImGui.GetFontSize();
    }

    public static void Text(ImDrawListPtr list, Vector2 position, string text, uint color, float size = Small)
    {
        list.AddText(ImGui.GetFont(), size, new Vector2(MathF.Round(position.X), MathF.Round(position.Y)), color, text);
    }

    /// <summary>A small grey heading above a group of fields.</summary>
    public void Heading(string text)
    {
        ImGui.Dummy(new Vector2(0, 2));
        var at = ImGui.GetCursorScreenPos();
        Text(ImGui.GetWindowDrawList(), at, text, Color(Palette.Muted));
        ImGui.Dummy(new Vector2(0, Small + 2));
    }

    public static void Tooltip(string text)
    {
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.DelayNormal | ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(10, 6));
            ImGui.BeginTooltip();
            ImGui.PushTextWrapPos(320);
            ImGui.TextUnformatted(text);
            ImGui.PopTextWrapPos();
            ImGui.EndTooltip();
            ImGui.PopStyleVar();
        }
    }
}
