//
// DefaultStyle.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Layer.UI;
using ImGuiNET;

namespace Fluint.Editor.Map.Ui;

/// <summary>Draws something with the defaults of the theme, whatever the theme is now, until it is disposed.</summary>
/// <remarks>
///     For what a person must be able to read. An agent may change the theme, so it could give a warning the colour of what
///     is behind it. Everything a dialog is drawn with is here; <c>ApprovalPromptTests</c> finds what is missing.
/// </remarks>
internal readonly struct DefaultStyle : IDisposable
{
    public static readonly ThemeValues Values = new();

    private static readonly (ImGuiCol Part, ThemeColor Role, float Opacity)[] Colors =
    [
        (ImGuiCol.Text, ThemeColor.Text, 1), (ImGuiCol.TextDisabled, ThemeColor.Muted, 1), (ImGuiCol.TextSelectedBg, ThemeColor.Accent, 0.35f),
        (ImGuiCol.PopupBg, ThemeColor.Raised, 1), (ImGuiCol.ChildBg, ThemeColor.Panel, 1),
        (ImGuiCol.TitleBg, ThemeColor.Raised, 1), (ImGuiCol.TitleBgActive, ThemeColor.Raised, 1),
        (ImGuiCol.Border, ThemeColor.Pressed, 0.7f), (ImGuiCol.BorderShadow, ThemeColor.Backdrop, 0),
        (ImGuiCol.FrameBg, ThemeColor.Backdrop, 1), (ImGuiCol.FrameBgHovered, ThemeColor.Raised, 1), (ImGuiCol.FrameBgActive, ThemeColor.Backdrop, 1),
        (ImGuiCol.Button, ThemeColor.Raised, 1), (ImGuiCol.ButtonHovered, ThemeColor.Hover, 1), (ImGuiCol.ButtonActive, ThemeColor.Pressed, 1),
        (ImGuiCol.ScrollbarBg, ThemeColor.Panel, 0), (ImGuiCol.ScrollbarGrab, ThemeColor.Hover, 1),
        (ImGuiCol.ScrollbarGrabHovered, ThemeColor.Pressed, 1), (ImGuiCol.ScrollbarGrabActive, ThemeColor.Faint, 1),
        (ImGuiCol.NavCursor, ThemeColor.Accent, 0.8f)
    ];

    private static readonly (ImGuiStyleVar Part, ThemeSize Role)[] Sizes =
    [
        (ImGuiStyleVar.WindowRounding, ThemeSize.WindowRounding), (ImGuiStyleVar.WindowBorderSize, ThemeSize.WindowBorderSize),
        (ImGuiStyleVar.ChildRounding, ThemeSize.ChildRounding), (ImGuiStyleVar.PopupRounding, ThemeSize.PopupRounding),
        (ImGuiStyleVar.PopupBorderSize, ThemeSize.PopupBorderSize), (ImGuiStyleVar.FrameRounding, ThemeSize.FrameRounding),
        (ImGuiStyleVar.IndentSpacing, ThemeSize.IndentSpacing), (ImGuiStyleVar.ScrollbarSize, ThemeSize.ScrollbarSize),
        (ImGuiStyleVar.ScrollbarRounding, ThemeSize.ScrollbarRounding), (ImGuiStyleVar.GrabMinSize, ThemeSize.GrabMinSize)
    ];

    // Two numbers instead of one, which ImGui wants to be told apart.
    private static readonly (ImGuiStyleVar Part, ThemeSize Role)[] Pairs =
    [
        (ImGuiStyleVar.WindowPadding, ThemeSize.WindowPadding), (ImGuiStyleVar.FramePadding, ThemeSize.FramePadding),
        (ImGuiStyleVar.ItemSpacing, ThemeSize.ItemSpacing), (ImGuiStyleVar.ItemInnerSpacing, ThemeSize.ItemInnerSpacing)
    ];

    public static DefaultStyle Push()
    {
        foreach (var (part, role, opacity) in Colors)
        {
            ImGui.PushStyleColor(part, Theme.Vector(Values[role], opacity));
        }

        foreach (var (part, role) in Sizes)
        {
            ImGui.PushStyleVar(part, Values[role].X);
        }

        foreach (var (part, role) in Pairs)
        {
            ImGui.PushStyleVar(part, Values[role]);
        }

        return default;
    }

    public void Dispose()
    {
        ImGui.PopStyleVar(Sizes.Length + Pairs.Length);
        ImGui.PopStyleColor(Colors.Length);
    }
}
