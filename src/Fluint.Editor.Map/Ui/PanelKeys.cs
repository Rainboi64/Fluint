//
// PanelKeys.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Linq;
using Fluint.Editor.Map.Panels;
using Fluint.Layer.Input;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Ui;

/// <summary>
///     Panels on keys. A tap opens a panel and keeps it, or closes it. While its keys are held, a panel that was away is there, and it
///     goes again with them.
/// </summary>
internal sealed class PanelKeys(MapKeys keys, IPanelLayout layout, IPanelHost panels, Action<Action> attempt)
{
    // Longer than this, and the keys were held to look at something.
    private const float Tap = 0.35f;

    private static readonly (string Action, string Panel)[] All =
    [
        (MapKeys.Objects, ObjectsPanel.PanelId), (MapKeys.Details, DetailsPanel.PanelId), (MapKeys.Files, FilesPanel.PanelId), (MapKeys.Script, MapWorkspace.ScriptPanelId), (MapKeys.Chat, MapWorkspace.ChatPanelId)
    ];

    private (string Action, string Panel, bool WasInFront, float Time)? _down;

    /// <summary>The action that opens a panel, or nothing when it has none.</summary>
    public static string ActionOf(string panel)
    {
        return All.FirstOrDefault(known => known.Panel == panel).Action ?? "";
    }

    /// <summary>Whether the person sees a panel as open.</summary>
    public bool IsThere(PanelInfo panel)
    {
        return layout.IsOpen(panel.Id) && (panel.IsView || !layout.Glimpse.OnlyViews);
    }

    public void Toggle(PanelInfo panel)
    {
        attempt(() => _ = IsThere(panel) ? layout.Close(panel.Id, MapWindow.Person) : layout.Open(panel.Id, MapWindow.Person));
    }

    public void ToggleOnlyViews()
    {
        layout.Glimpse = layout.Glimpse with { OnlyViews = !layout.Glimpse.OnlyViews };
    }

    /// <summary>The next arrangement of the panels, and after the last the first.</summary>
    public void NextWorkspace()
    {
        var all = layout.Workspaces;
        var current = layout.Workspace.Id;
        var next = all.SkipWhile(workspace => workspace.Id != current).Skip(1).FirstOrDefault() ?? all[0];
        attempt(() => layout.Switch(next.Id, MapWindow.Person));
    }

    /// <param name="input">The keyboard.</param>
    /// <param name="seconds">How long the last frame took.</param>
    /// <param name="isFree">False while something else has the keyboard and the mouse, such as a question or a tool in use.</param>
    /// <param name="isTyping">Whether the keyboard writes text.</param>
    public void Update(IInputManager input, float seconds, bool isFree, bool isTyping)
    {
        if (_down is { } down)
        {
            Follow(input, down with { Time = down.Time + seconds }, isFree);
        }
        else if (isFree)
        {
            Begin(input, isTyping);
        }
    }

    private void Begin(IInputManager input, bool isTyping)
    {
        if (IsPressed(MapKeys.OnlyViews))
        {
            ToggleOnlyViews();
            return;
        }

        if (IsPressed(MapKeys.NextWorkspace))
        {
            NextWorkspace();
            return;
        }

        foreach (var (action, panel) in All)
        {
            if (IsPressed(action) && panels.Panels.Any(known => known.Id == panel))
            {
                var isInFront = layout.IsInFront(panel);
                _down = (action, panel, isInFront, 0);
                Show(isInFront ? null : panel);
                return;
            }
        }

        return;

        bool IsPressed(string action)
        {
            return keys.IsPressed(input, action) && (!isTyping || keys.WorksInText(action));
        }
    }

    private void Follow(IInputManager input, (string Action, string Panel, bool WasInFront, float Time) down, bool isFree)
    {
        if (isFree && keys.IsHeld(input, down.Action))
        {
            _down = down;
            return;
        }

        _down = null;
        Show(null);
        if (isFree && down.Time < Tap)
        {
            attempt(() => _ = down.WasInFront ? layout.Close(down.Panel, MapWindow.Person) : layout.Open(down.Panel, MapWindow.Person));
        }
    }

    private void Show(string? panel)
    {
        layout.Glimpse = layout.Glimpse with { Panel = panel };
    }
}
