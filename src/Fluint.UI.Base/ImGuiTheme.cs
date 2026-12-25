//
// ImGuiTheme.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Numerics;
using Fluint.Layer.UI;
using ImGuiNET;

namespace Fluint.UI.Base;

/// <summary>Turns the theme into ImGui's style. ImGui wants a colour for each of its parts; this says which role each one has.</summary>
internal static class ImGuiTheme
{
    internal static readonly (ImGuiCol Part, ThemeColor Role, float Opacity)[] Colors =
    [
        (ImGuiCol.Text, ThemeColor.Text, 1), (ImGuiCol.TextDisabled, ThemeColor.Muted, 1),
        (ImGuiCol.TextLink, ThemeColor.Accent, 1), (ImGuiCol.TextSelectedBg, ThemeColor.Accent, 0.35f),
        (ImGuiCol.WindowBg, ThemeColor.Panel, 1), (ImGuiCol.ChildBg, ThemeColor.Panel, 1), (ImGuiCol.PopupBg, ThemeColor.Raised, 1),
        (ImGuiCol.MenuBarBg, ThemeColor.Panel, 1), (ImGuiCol.ModalWindowDimBg, ThemeColor.Backdrop, 0.6f),
        (ImGuiCol.TitleBg, ThemeColor.Panel, 1), (ImGuiCol.TitleBgActive, ThemeColor.Panel, 1), (ImGuiCol.TitleBgCollapsed, ThemeColor.Panel, 1),
        (ImGuiCol.Border, ThemeColor.Pressed, 0.7f), (ImGuiCol.BorderShadow, ThemeColor.Backdrop, 0),
        (ImGuiCol.FrameBg, ThemeColor.Field, 1), (ImGuiCol.FrameBgHovered, ThemeColor.Hover, 1), (ImGuiCol.FrameBgActive, ThemeColor.Field, 1),
        (ImGuiCol.Button, ThemeColor.Raised, 1), (ImGuiCol.ButtonHovered, ThemeColor.Hover, 1), (ImGuiCol.ButtonActive, ThemeColor.Pressed, 1),
        (ImGuiCol.Header, ThemeColor.Raised, 1), (ImGuiCol.HeaderHovered, ThemeColor.Hover, 1), (ImGuiCol.HeaderActive, ThemeColor.Pressed, 1),
        (ImGuiCol.CheckMark, ThemeColor.Accent, 1), (ImGuiCol.SliderGrab, ThemeColor.Accent, 1), (ImGuiCol.SliderGrabActive, ThemeColor.AccentPressed, 1),
        (ImGuiCol.ScrollbarBg, ThemeColor.Panel, 0), (ImGuiCol.ScrollbarGrab, ThemeColor.Hover, 1),
        (ImGuiCol.ScrollbarGrabHovered, ThemeColor.Pressed, 1), (ImGuiCol.ScrollbarGrabActive, ThemeColor.Faint, 1),
        (ImGuiCol.Separator, ThemeColor.Pressed, 0.7f), (ImGuiCol.SeparatorHovered, ThemeColor.Accent, 0.6f), (ImGuiCol.SeparatorActive, ThemeColor.Accent, 1),
        (ImGuiCol.ResizeGrip, ThemeColor.Faint, 0.5f), (ImGuiCol.ResizeGripHovered, ThemeColor.Accent, 0.6f), (ImGuiCol.ResizeGripActive, ThemeColor.Accent, 1),
        (ImGuiCol.Tab, ThemeColor.Panel, 1), (ImGuiCol.TabHovered, ThemeColor.Hover, 1),
        (ImGuiCol.TabSelected, ThemeColor.Raised, 1), (ImGuiCol.TabSelectedOverline, ThemeColor.Accent, 1),
        (ImGuiCol.TabDimmed, ThemeColor.Panel, 1), (ImGuiCol.TabDimmedSelected, ThemeColor.Raised, 1), (ImGuiCol.TabDimmedSelectedOverline, ThemeColor.Faint, 1),
        (ImGuiCol.DockingPreview, ThemeColor.Accent, 0.5f), (ImGuiCol.DockingEmptyBg, ThemeColor.Backdrop, 1),
        (ImGuiCol.PlotLines, ThemeColor.Muted, 1), (ImGuiCol.PlotLinesHovered, ThemeColor.Accent, 1),
        (ImGuiCol.PlotHistogram, ThemeColor.Muted, 1), (ImGuiCol.PlotHistogramHovered, ThemeColor.Accent, 1),
        (ImGuiCol.TableHeaderBg, ThemeColor.Raised, 1), (ImGuiCol.TableBorderStrong, ThemeColor.Border, 1), (ImGuiCol.TableBorderLight, ThemeColor.Border, 0.6f),
        (ImGuiCol.TableRowBg, ThemeColor.Panel, 0), (ImGuiCol.TableRowBgAlt, ThemeColor.Raised, 0.4f),
        (ImGuiCol.DragDropTarget, ThemeColor.Accent, 0.9f), (ImGuiCol.NavCursor, ThemeColor.Accent, 0.8f),
        (ImGuiCol.NavWindowingHighlight, ThemeColor.Accent, 0.7f), (ImGuiCol.NavWindowingDimBg, ThemeColor.Backdrop, 0.6f)
    ];

    public static void Apply(ImGuiStylePtr style, ThemeValues theme)
    {
        foreach (var (part, role, opacity) in Colors)
        {
            style.Colors[(int)part] = ColorOf(theme, role, opacity);
        }

        style.WindowPadding = theme[ThemeSize.WindowPadding];
        style.WindowRounding = theme[ThemeSize.WindowRounding].X;
        style.WindowBorderSize = theme[ThemeSize.WindowBorderSize].X;
        style.DockingSeparatorSize = SeparatorOf(theme);
        style.ChildRounding = theme[ThemeSize.ChildRounding].X;
        style.PopupRounding = theme[ThemeSize.PopupRounding].X;
        style.PopupBorderSize = theme[ThemeSize.PopupBorderSize].X;
        style.FramePadding = theme[ThemeSize.FramePadding];
        style.FrameRounding = theme[ThemeSize.FrameRounding].X;
        style.ItemSpacing = theme[ThemeSize.ItemSpacing];
        style.ItemInnerSpacing = theme[ThemeSize.ItemInnerSpacing];
        style.IndentSpacing = theme[ThemeSize.IndentSpacing].X;
        style.ScrollbarSize = theme[ThemeSize.ScrollbarSize].X;
        style.ScrollbarRounding = theme[ThemeSize.ScrollbarRounding].X;
        style.GrabMinSize = theme[ThemeSize.GrabMinSize].X;
        style.GrabRounding = theme[ThemeSize.GrabRounding].X;
        style.TabRounding = theme[ThemeSize.TabRounding].X;
        style.TabBarOverlineSize = 0; // The tab in front is lighter, and a line does not go with round corners.
        style.WindowMenuButtonPosition = ImGuiDir.None; // It would hide the tab, and there is a menu for that.
    }

    /// <summary>How wide the line between two docked panels is. At least one point, because it is what the mouse takes hold of.</summary>
    public static float SeparatorOf(ThemeValues theme)
    {
        return float.Max(theme[ThemeSize.WindowBorderSize].X, 1);
    }

    /// <summary>The same as the number that a draw list takes. Asked for with every line and letter, so it stays out of native code.</summary>
    public static uint PackedColorOf(uint rgb, float opacity = 1)
    {
        var alpha = (uint)(float.Clamp(opacity, 0, 1) * 255 + 0.5f);
        return (alpha << 24) | ((rgb & 255) << 16) | (rgb & 0xFF00) | ((rgb >> 16) & 255);
    }

    public static Vector4 ColorOf(ThemeValues theme, ThemeColor role, float opacity = 1)
    {
        var color = theme[role];
        return new Vector4((color >> 16) & 255, (color >> 8) & 255, color & 255, opacity * 255) / 255;
    }
}
