//
// Theme.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Editor.Map.Rendering;
using ImGuiNET;
using Vector2 = System.Numerics.Vector2;
using Vector4 = System.Numerics.Vector4;

namespace Fluint.Editor.Map.Ui;

/// <summary>The look of the panels, and the few numbers that keep their spacing the same everywhere.</summary>
/// <remarks>
///     ImGui keeps styles and fonts for the whole program. This editor puts its own on at the start of a frame and takes them
///     off at the end, so the old editor's look is not touched and nothing stays behind when the module is replaced.
/// </remarks>
internal static class Theme
{
    public const float Space = 8, Padding = 12, Row = 26, Small = 13;

    private const int Vars = 13;

    private static readonly (ImGuiCol Slot, uint Color, float Opacity)[] Colors =
    [
        (ImGuiCol.Text, Palette.Text, 1), (ImGuiCol.TextDisabled, Palette.Muted, 1),
        (ImGuiCol.WindowBg, Palette.Panel, 1), (ImGuiCol.ChildBg, Palette.Panel, 1), (ImGuiCol.PopupBg, Palette.Raised, 1),
        (ImGuiCol.MenuBarBg, Palette.Panel, 1), (ImGuiCol.Border, Palette.Pressed, 0.7f), (ImGuiCol.BorderShadow, 0, 0),
        (ImGuiCol.FrameBg, Palette.Backdrop, 1), (ImGuiCol.FrameBgHovered, Palette.Raised, 1), (ImGuiCol.FrameBgActive, Palette.Backdrop, 1),
        (ImGuiCol.Button, Palette.Raised, 1), (ImGuiCol.ButtonHovered, Palette.Hover, 1), (ImGuiCol.ButtonActive, Palette.Pressed, 1),
        (ImGuiCol.Header, Palette.Raised, 1), (ImGuiCol.HeaderHovered, Palette.Hover, 1), (ImGuiCol.HeaderActive, Palette.Pressed, 1),
        (ImGuiCol.CheckMark, Palette.Accent, 1), (ImGuiCol.TextSelectedBg, Palette.Accent, 0.35f),
        (ImGuiCol.Separator, Palette.Border, 1), (ImGuiCol.TitleBg, Palette.Raised, 1), (ImGuiCol.TitleBgActive, Palette.Raised, 1),
        (ImGuiCol.ModalWindowDimBg, Palette.Backdrop, 0.6f), (ImGuiCol.ScrollbarBg, Palette.Panel, 0),
        (ImGuiCol.ScrollbarGrab, Palette.Hover, 1), (ImGuiCol.ScrollbarGrabHovered, Palette.Pressed, 1),
        (ImGuiCol.ScrollbarGrabActive, Palette.Faint, 1), (ImGuiCol.NavCursor, Palette.Accent, 0.8f)
    ];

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

    public static void Push()
    {
        foreach (var (slot, color, opacity) in Colors)
        {
            ImGui.PushStyleColor(slot, Vector(color, opacity));
        }

        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(Padding, Padding));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 6);
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, 0);
        ImGui.PushStyleVar(ImGuiStyleVar.PopupRounding, 6);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 4);
        ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarRounding, 6);
        ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarSize, 10);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(8, 4));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(Space, 6));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemInnerSpacing, new Vector2(6, 4));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0);
        ImGui.PushStyleVar(ImGuiStyleVar.PopupBorderSize, 1);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowTitleAlign, new Vector2(0, 0.5f));
    }

    public static void Pop()
    {
        ImGui.PopStyleVar(Vars);
        ImGui.PopStyleColor(Colors.Length);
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
    public static void Heading(string text)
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
