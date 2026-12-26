//
// PlaceMenu.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Fluint.Layer.Localization;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using ImGuiNET;

namespace Fluint.UI.Base.Panels;

/// <summary>
///     The one menu of every place: what it shows, and how to divide and close it. It opens on a tab, on the handle of a panel without one, and
///     on the name that a view has in its corner. And the button at the end of the tabs that lets it fill the space.
/// </summary>
internal sealed class PlaceMenu(PanelLayout layout, IPanelHost host, ITheme theme, ILocalizationManager? texts)
{
    private const string Popup = "##place";

    // More is the beginning of a drag, which moves the panel.
    private const float ClickReach = 4;

    private static readonly PanelIcon Larger = new("larger", [[new(0.6f, 0.1f), new(0.9f, 0.1f), new(0.9f, 0.4f)], [new(0.9f, 0.1f), new(0.58f, 0.42f)],
        [new(0.4f, 0.9f), new(0.1f, 0.9f), new(0.1f, 0.6f)], [new(0.1f, 0.9f), new(0.42f, 0.58f)]]);

    private static readonly PanelIcon Smaller = new("smaller", [[new(0.58f, 0.12f), new(0.58f, 0.42f), new(0.88f, 0.42f)], [new(0.58f, 0.42f), new(0.92f, 0.08f)],
        [new(0.42f, 0.88f), new(0.42f, 0.58f), new(0.12f, 0.58f)], [new(0.42f, 0.58f), new(0.08f, 0.92f)]]);

    private readonly Dictionary<string, (Vector2 Min, Vector2 Max)> _tabs = [];
    private (string Panel, Vector2 At)? _asked;
    private Vector2 _at;
    private bool _hadPopup;
    private bool _isOnButton;
    private bool _isOnButtonNow;
    private (string Panel, Vector2 At)? _pressed;
    private Action? _todo;

    /// <summary>The panel whose tab the mouse holds.</summary>
    public string? Pressed => _pressed?.Panel;

    /// <summary>Whether the mouse was on the button in the last frame, which may lie on a panel.</summary>
    public bool IsTaken => _isOnButton;

    /// <summary>Before the panels of a frame.</summary>
    public void Begin()
    {
        _isOnButton = _isOnButtonNow;
        _isOnButtonNow = false;
        _tabs.Clear();
        _hadPopup = ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopup);
        if (!IsDown && !IsUp)
        {
            _pressed = null;
        }
    }

    /// <summary>Right after the window of a panel has begun, when ImGui knows its tab best.</summary>
    /// <param name="panel">The panel.</param>
    /// <param name="isFront">Whether it can be seen. A click on another tab only brings that to the front.</param>
    public void Watch(string panel, bool isFront)
    {
        var tab = (Min: ImGui.GetItemRectMin(), Max: ImGui.GetItemRectMax());
        if (!isFront)
        {
            return;
        }

        _tabs[panel] = tab;
        if (!ImGui.IsItemHovered() || !ImGui.IsMouseHoveringRect(tab.Min, tab.Max, false))
        {
            return;
        }

        if (IsPressed && !_hadPopup)
        {
            _pressed = (panel, ImGui.GetMousePos());
        }
        else if (IsUp && _pressed is { } pressed && pressed.Panel == panel && Vector2.Distance(pressed.At, ImGui.GetMousePos()) < ClickReach)
        {
            Ask(panel, new Vector2(tab.Min.X, tab.Max.Y + 2));
        }
    }

    /// <summary>Opens it as soon as the panel is drawn.</summary>
    /// <param name="panel">The panel.</param>
    /// <param name="at">The upper left corner of the menu.</param>
    public void Ask(string panel, Vector2 at)
    {
        _asked = (panel, at);
    }

    /// <summary>In the window of a panel, after what is in it.</summary>
    public void Draw(string panel, bool isVisible, bool isHeld)
    {
        var memory = (host as PanelHost)?.MemoryOf(panel);
        var lines = memory?.Place;
        if (memory != null)
        {
            // Said again on every frame, because it is code of a module that may be gone on the next one.
            memory.Place = null;
        }

        if (lines?.Opens == true)
        {
            Ask(panel, ImGui.GetMousePos() + new Vector2(-8, 12));
        }

        if (_asked is { } asked && asked.Panel == panel)
        {
            _asked = null;
            if (isVisible && !isHeld)
            {
                _at = asked.At;
                ImGui.OpenPopup(Popup);
            }
        }

        if (!isVisible)
        {
            return;
        }

        ImGui.SetNextWindowPos(_at, ImGuiCond.Appearing);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(8, 8));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(12, 8));
        if (ImGui.BeginPopup(Popup, ImGuiWindowFlags.NoMove))
        {
            Items(panel, lines, memory);
            if (ImGui.IsKeyPressed(ImGuiKey.Escape, false))
            {
                ImGui.CloseCurrentPopup();
            }

            ImGui.EndPopup();
        }

        ImGui.PopStyleVar(2);
        if (!isHeld && _tabs.TryGetValue(panel, out var tab))
        {
            Fill(panel, tab);
        }
        else if (!isHeld && layout.Alone == panel)
        {
            // It has no tab now. The button is where it was, so that a second click brings everything back.
            var at = ImGui.GetWindowPos();
            Fill(panel, (at, at + new Vector2(0, ImGui.GetFrameHeight())));
        }
    }

    /// <summary>After the panels of a frame. What was chosen is done now, when no window is open that it could take away.</summary>
    public void End()
    {
        var todo = _todo;
        _todo = null;
        try
        {
            todo?.Invoke();
        }
        catch (PanelException exception)
        {
            layout.Refuse(exception.Message);
        }
    }

    private static bool IsPressed => ImGui.IsMouseClicked(ImGuiMouseButton.Left) || ImGui.IsMouseClicked(ImGuiMouseButton.Right);

    private static bool IsDown => ImGui.IsMouseDown(ImGuiMouseButton.Left) || ImGui.IsMouseDown(ImGuiMouseButton.Right);

    private static bool IsUp => ImGui.IsMouseReleased(ImGuiMouseButton.Left) || ImGui.IsMouseReleased(ImGuiMouseButton.Right);

    private void Items(string panel, PlaceLines? lines, PanelMemory? memory)
    {
        var id = PanelId.PanelOf(panel);
        var state = layout.StateOf(panel);
        var all = host.Panels.Where(one => !one.IsOverlay).ToList();

        // First whatever a view can show, because that is what people change most.
        foreach (var view in all.Where(one => one.Variants.Count > 0))
        {
            foreach (var variant in view.Variants)
            {
                var name = new PanelId(view.Id, 0, variant.Id).ToString();
                Item($"{variant.Title}###{name}", () => layout.Show(panel, name, PanelLayout.Person), view.Id == id && variant.IsIn(state));
            }

            ImGui.Separator();
        }

        if (lines != null && ImGui.BeginMenu($"{lines.Title}###lines"))
        {
            foreach (var line in lines.Items())
            {
                if (line.StartsGroup)
                {
                    ImGui.Separator();
                }

                Item($"{line.Label}###{line.Id}", () => memory!.PlaceChoice = line.Id, line.IsChosen, line.IsEnabled);
                if (line.Hint != null && ImGui.IsItemHovered(ImGuiHoveredFlags.DelayNormal | ImGuiHoveredFlags.AllowWhenDisabled))
                {
                    PanelDrawing.Tooltip(line.Hint);
                }
            }

            ImGui.EndMenu();
        }

        // Behind one line, because there are many and people seldom change that.
        if (ImGui.BeginMenu($"{Text("panel.place.panels", "Another panel")}###panels"))
        {
            foreach (var one in all.Where(one => one.Variants.Count == 0).OrderBy(one => one.Title, StringComparer.CurrentCultureIgnoreCase))
            {
                Item($"{one.Title}###{one.Id}", () => layout.Show(panel, one.Id, PanelLayout.Person), one.Id == id);
            }

            ImGui.EndMenu();
        }

        ImGui.Separator();
        var isAlone = layout.Alone == panel;
        Item(isAlone ? Text("panel.place.back", "Bring everything back") : Text("panel.place.alone", "Fill the space of the views"), () => layout.ShowAlone(isAlone ? null : panel));
        Item(Text("panel.place.split_right", "Split right"), () => layout.Split(panel, PanelSide.Right, null, PanelLayout.Person));
        Item(Text("panel.place.split_below", "Split below"), () => layout.Split(panel, PanelSide.Below, null, PanelLayout.Person));
        Item(Text("panel.place.close", "Close"), () => layout.Close(panel, PanelLayout.Person), false, !layout.IsOnly(panel));
        if (layout.ViewsAtHomeCount is > 0 and var count)
        {
            Item(count switch
            {
                1 => Text("panel.place.one_view", "Back to one view"),
                4 => Text("panel.place.four_views", "Back to four views"),
                _ => Text("panel.place.views", "Back to {0} views").Replace("{0}", count.ToString())
            }, () => layout.ResetViews(PanelLayout.Person));
        }
    }

    private void Item(string text, Action action, bool isChosen = false, bool isEnabled = true)
    {
        // The window may have switched the fading of disabled things off, so the colour has to show it.
        ImGui.PushStyleColor(ImGuiCol.Text, ImGuiTheme.PackedColorOf(theme.Current[isEnabled ? ThemeColor.Text : ThemeColor.Muted]));
        if (ImGui.MenuItem(text, "", isChosen, isEnabled))
        {
            _todo = action;
        }

        ImGui.PopStyleColor();
    }

    // At the right end of the tabs, and only while the mouse is on the panel, so that it is no noise.
    private void Fill(string panel, (Vector2 Min, Vector2 Max) tab)
    {
        var (at, size, side) = (ImGui.GetWindowPos(), ImGui.GetWindowSize(), tab.Max.Y - tab.Min.Y);
        // At the very end is the cross of ImGui. The button stays where it is when there is none, so that a second click brings everything back.
        var right = at.X + size.X - side - 6;
        var (min, max) = (new Vector2(right - side, tab.Min.Y), new Vector2(right, tab.Max.Y));
        if (min.X < tab.Max.X || ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopup) || _hadPopup || IsDragging
            || !ImGui.IsMouseHoveringRect(at with { Y = tab.Min.Y }, at + size, false)
            || !ImGui.IsWindowHovered(ImGuiHoveredFlags.RootAndChildWindows | ImGuiHoveredFlags.DockHierarchy | ImGuiHoveredFlags.AllowWhenBlockedByActiveItem))
        {
            return;
        }

        var isAlone = layout.Alone == panel;
        var isHot = _isOnButtonNow = ImGui.IsMouseHoveringRect(min, max, false);
        var values = theme.Current;
        var list = ImGui.GetForegroundDrawList();
        if (isHot)
        {
            list.AddRectFilled(min, max, ImGuiTheme.PackedColorOf(values[ThemeColor.Hover]), values[ThemeSize.FrameRounding].X);
            PanelDrawing.Tooltip(isAlone ? Text("panel.place.back", "Bring everything back") : Text("panel.place.alone", "Fill the space of the views"));
        }

        PanelDrawing.Icon(list, isAlone ? Smaller : Larger, (min + max) / 2, ImGuiTheme.PackedColorOf(values[isHot ? ThemeColor.Text : ThemeColor.Muted]), side * 0.5f);
        if (isHot && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            _todo = () => layout.ShowAlone(isAlone ? null : panel);
        }
    }

    private static bool IsDragging => ImGui.IsMouseDragging(ImGuiMouseButton.Left) || ImGui.IsMouseDragging(ImGuiMouseButton.Right);

    private string Text(string name, string english)
    {
        return texts?.Fetch(name, english) ?? english;
    }
}
