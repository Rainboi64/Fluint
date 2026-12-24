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

/// <summary>What the name in the corner of every place opens: what the place shows, and how to divide and close it. And the button that lets it fill the space.</summary>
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
    private string? _asked;
    private bool _hadPopup;
    private (string Panel, Vector2 At)? _pressed;
    private Action? _todo;

    /// <summary>Before the panels of a frame.</summary>
    public void Begin()
    {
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
            _asked = panel;
        }
    }

    /// <summary>In the window of a panel, after what is in it.</summary>
    public void Draw(string panel, bool isVisible, bool isHeld)
    {
        if (_asked == panel)
        {
            _asked = null;
            if (isVisible && !isHeld)
            {
                ImGui.OpenPopup(Popup);
            }
        }

        if (!isVisible || !_tabs.TryGetValue(panel, out var tab))
        {
            return;
        }

        ImGui.SetNextWindowPos(new Vector2(tab.Min.X, tab.Max.Y + 2));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(8, 8));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(12, 8));
        if (ImGui.BeginPopup(Popup, ImGuiWindowFlags.NoMove))
        {
            Items(panel);
            if (ImGui.IsKeyPressed(ImGuiKey.Escape, false))
            {
                ImGui.CloseCurrentPopup();
            }

            ImGui.EndPopup();
        }

        ImGui.PopStyleVar(2);
        if (!isHeld)
        {
            Fill(panel, tab);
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

    private void Items(string panel)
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

        foreach (var one in all.Where(one => one.Variants.Count == 0).OrderBy(one => one.Title, StringComparer.CurrentCultureIgnoreCase))
        {
            Item($"{one.Title}###{one.Id}", () => layout.Show(panel, one.Id, PanelLayout.Person), one.Id == id);
        }

        ImGui.Separator();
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
        var isHot = ImGui.IsMouseHoveringRect(min, max, false);
        var values = theme.Current;
        var list = ImGui.GetForegroundDrawList();
        if (isHot)
        {
            list.AddRectFilled(min, max, ImGuiTheme.PackedColorOf(values[ThemeColor.Hover]), values[ThemeSize.FrameRounding].X);
            ImGui.SetTooltip(isAlone ? Text("panel.place.back", "Bring everything back") : Text("panel.place.alone", "Fill the space of the views"));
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
