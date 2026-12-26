//
// MapMenu.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Localization;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map;

/// <summary>One thing that a menu offers.</summary>
/// <param name="Item">How it is shown.</param>
/// <param name="Run">What it does.</param>
public sealed record MapMenuEntry(PanelMenuItem Item, Action Run)
{
    /// <summary>Whether it is on now, or null for something that is just done.</summary>
    public bool? IsChosen
    {
        get;
        init;
    }

    /// <summary>The name of its key binding, or an empty text.</summary>
    public string Action
    {
        get;
        init;
    } = "";

    /// <summary>What else somebody might call it, for the search.</summary>
    public string? OtherWords
    {
        get;
        init;
    }

    /// <summary>What the menu inside the menu is called that it stands in, or null.</summary>
    public string? Submenu
    {
        get;
        init;
    }
}

/// <summary>What can be done with objects. The menus Edit and Object and the one for a right click all show these.</summary>
/// <param name="map">The editor.</param>
/// <param name="texts">Null for English.</param>
/// <param name="makePrefab">Asks for the name of a new prefab.</param>
public sealed class MapMenu(MapController map, ILocalizationManager? texts, Action makePrefab)
{
    /// <summary>For the menu Edit, below undo and redo.</summary>
    public IReadOnlyList<MapMenuEntry> Edit =>
    [
        Entry("cut", "Cut", MapKeys.Cut, map.Actions.CutOut, map.Actions.HasSelection, isPersonOnly: true),
        Entry("copy", "Copy", MapKeys.Copy, map.Actions.Copy, map.Actions.HasSelection, isPersonOnly: true),
        Entry("paste", "Paste", MapKeys.Paste, map.Actions.Paste, !map.Edit.IsOn, isPersonOnly: true),
        Entry("duplicate", "Duplicate", MapKeys.Duplicate, map.Actions.Duplicate, map.Actions.HasSelection) with { OtherWords = texts.Text("menu.duplicate.words", "copy clone") },
        Entry("delete", "Delete", MapKeys.Delete, map.Actions.Delete, map.Actions.HasSelection) with { OtherWords = texts.Text("menu.delete.words", "remove erase") },
        Entry("select_all", "Select all", MapKeys.SelectAll, map.Actions.SelectAll),
        map.Edit.IsOn
            ? Entry("leave_edit_mode", "Leave Edit mode", MapKeys.EditMode, map.Edit.Toggle, true, true)
            : Entry("edit_mode", "Edit mode", MapKeys.EditMode, map.Edit.Toggle, map.Actions.HasSelection, true) with { OtherWords = texts.Text("menu.edit_mode.words", "corners vertex edges faces") }
    ];

    /// <summary>For the menu Object, above the entities that can be added.</summary>
    public IReadOnlyList<MapMenuEntry> Object =>
    [
        Entry("group", "Group", MapKeys.Group, map.Actions.Group, map.Actions.HasSelection),
        Entry("ungroup", "Ungroup", MapKeys.Ungroup, map.Actions.Ungroup, map.Actions.HasSelection),
        // They work with one block too, or none: the tool then asks for the others.
        Combine("join", MapKeys.Join, SolidCombining.Join, true) with { OtherWords = texts.Text("menu.join.words", "union merge combine") },
        Combine("overlap", MapKeys.Overlap, SolidCombining.Overlap) with { OtherWords = texts.Text("menu.overlap.words", "intersect intersection") },
        Combine("subtract", MapKeys.Subtract, SolidCombining.Subtract) with { OtherWords = texts.Text("menu.subtract.words", "difference hole cut") },
        Entry("hide", "Hide", MapKeys.Hide, map.Actions.HideSelection, map.Actions.HasSelection),
        Entry("show_all", "Show all", MapKeys.ShowAll, map.Actions.ShowAll),
        // It writes a file and asks for a name, so it is not for agents. They have the operation make_prefab.
        Entry("make_prefab", "Make prefab...", MapKeys.MakePrefab, makePrefab, map.Actions.HasSelection, true, true),
        Entry("open_prefab", "Open prefab", MapKeys.OpenPrefab, map.Actions.OpenPrefab, map.Actions.SelectedPrefab != null),
        Entry("detach_copy", "Detach copy", MapKeys.DetachCopy, map.Actions.DetachCopy, map.Actions.CanDetach),
        Entry("make_plain", "Make plain blocks", MapKeys.MakePlain, map.Actions.MakePlain, map.Actions.CanMakePlain)
    ];

    /// <summary>Shows the menu of the selection in a panel, and does what was chosen.</summary>
    internal void Show(IPanelUi ui, bool open)
    {
        IReadOnlyList<MapMenuEntry> entries = [];
        if (ui.Menu("menu", open, Items) is { } chosen)
        {
            entries.First(entry => entry.Item.Id == chosen).Run();
        }

        return;

        IReadOnlyList<PanelMenuItem> Items()
        {
            var (first, second) = (Edit, Object);
            entries = [.. first, .. second];
            return [.. first.Select(entry => entry.Item), second[0].Item with { StartsGroup = true }, .. second.Skip(1).Select(entry => entry.Item)];
        }
    }

    private MapMenuEntry Combine(string id, string action, SolidCombining how, bool startsGroup = false)
    {
        return Entry(id, map.Actions.TitleOf(how), action, () => map.Actions.Combine(how), !map.Edit.IsOn, startsGroup);
    }

    private MapMenuEntry Entry(string id, string english, string action, Action run, bool isEnabled = true, bool startsGroup = false, bool isPersonOnly = false)
    {
        return new MapMenuEntry(new PanelMenuItem(id, texts.Text($"menu.{id}", english), map.Keys.NameOf(action), isEnabled, startsGroup, isPersonOnly), run) { Action = action };
    }
}
