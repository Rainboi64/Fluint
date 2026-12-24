//
// Theme.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Editor.Map.Panels;
using Fluint.Editor.Map.Rendering;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using ImGuiNET;
using Vector2 = System.Numerics.Vector2;
using Vector4 = System.Numerics.Vector4;

namespace Fluint.Editor.Map.Ui;

/// <summary>The theme of Fluint, and small helpers, for the parts that still draw with ImGui: menu, tool bar, status bar and dialogs.</summary>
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

    /// <summary>For colours that say themselves what they are in the theme.</summary>
    public ThemeValues Values => _values;

    /// <summary>Between two things next to each other.</summary>
    public float Space => _values[ThemeSize.ItemSpacing].X;

    /// <summary>Between the edge of a panel and what is in it.</summary>
    public float Padding => _values[ThemeSize.WindowPadding].X;

    /// <summary>The corners of everything that is pressed: a button, a row in a list.</summary>
    public float Rounding => _values[ThemeSize.FrameRounding].X;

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

    /// <summary>The one button of a dialog that most people want.</summary>
    public bool Primary(string text, float width)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, Vector(Palette.AccentFill));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Vector(Palette.AccentPressed));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, Vector(Palette.AccentFill));
        ImGui.PushStyleColor(ImGuiCol.Text, Vector(Palette.OnAccentFill));
        var pressed = ImGui.Button(text, new Vector2(width, 30));
        ImGui.PopStyleColor(4);
        return pressed;
    }

    /// <summary>A field with a list, which looks like that of a panel. It ends with <see cref="ImGui.EndCombo" /> when it is open.</summary>
    public bool BeginCombo(string id, string shown)
    {
        var (at, width, height) = (ImGui.GetCursorScreenPos(), ImGui.CalcItemWidth(), ImGui.GetFrameHeight());
        var isOpen = ImGui.BeginCombo(id, shown, ImGuiComboFlags.NoArrowButton);
        if (!isOpen)
        {
            Icon(ImGui.GetWindowDrawList(), Icons.Open, at + new Vector2(width - height / 2, height / 2), Color(Palette.Muted), 16);
        }

        return isOpen;
    }

    /// <summary>What <see cref="IPanelUi" /> does with an icon, for the buttons of the tool bar.</summary>
    public static void Icon(ImDrawListPtr list, PanelIcon icon, Vector2 center, uint color, float size = 18)
    {
        foreach (var line in icon.Lines)
        {
            Path(line);
            list.PathStroke(color, line.Count > 2 && line[0] == line[^1] ? ImDrawFlags.Closed : ImDrawFlags.None, icon.LineWidth ?? Math.Max(size / 12, 1.3f));
        }

        foreach (var area in icon.Areas)
        {
            Path(area);
            list.PathFillConvex(color);
        }

        return;

        void Path(IReadOnlyList<Layer.Mathematics.Vector2> points)
        {
            list.PathClear();
            foreach (var point in points.Count > 2 && points[0] == points[^1] ? points.Skip(1) : points)
            {
                list.PathLineTo(center + new Vector2(point.X - 0.5f, point.Y - 0.5f) * size);
            }
        }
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
