//
// MainMenu.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Localization;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Ui;

/// <summary>What the menus at the top offer, as data: the window draws them, and the same things can be searched for.</summary>
internal sealed class MainMenu(MapController map, MapFiles files, Dialogs dialogs, IPanelLayout layout, IPanelHost panels, IPanelOverlays? overlays,
    MapMenu selection, PanelKeys keys, LevelWorkspace workspace, Func<IReadOnlyList<string>> entities, Action<Action> attempt, ILocalizationManager? texts)
{
    /// <summary>What the menu inside the menu is called that opens and closes panels.</summary>
    private const string Panels = "Panels";

    /// <summary>The menus from left to right.</summary>
    public IReadOnlyList<(string Title, Func<IReadOnlyList<MapMenuEntry>> Entries)> All =>
    [
        ("File", File), ("Edit", Edit), ("Object", Object), ("View", View)
    ];

    /// <summary>Every single thing that can be done, with the menu it is in. Without what only shows other things: the search itself and the panels.</summary>
    public IEnumerable<(string Menu, MapMenuEntry Entry)> Actions =>
        All.SelectMany(menu => menu.Entries().Select(entry => (menu.Title, entry)))
            .Where(action => action.entry.Submenu != Panels && action.entry.Item.Id != "search");

    private IReadOnlyList<MapMenuEntry> File()
    {
        var all = new List<MapMenuEntry>
        {
            Entry("new", "New", MapKeys.New, files.New),
            Entry("new_prefab", Text("file.new_prefab", "New prefab"), MapKeys.NewPrefab, files.NewPrefab),
            Entry("open", "Open...", MapKeys.Open, dialogs.Open)
        };
        if (workspace.Documents.Count > 1)
        {
            all.AddRange(workspace.Documents.Select((document, index) =>
                Entry($"level.{index}", $"{files.TitleOf(document)}{(document.IsModified ? " *" : "")}", "", () => workspace.Current = document) with
                {
                    Submenu = "Open levels", IsChosen = document == map.Document
                }));
        }

        if (files.Previous is { } previous)
        {
            all.Add(Entry("back", Text("file.back", "Back to {0}", files.TitleOf(previous)), MapKeys.Back, files.GoBack));
        }

        all.AddRange(
        [
            Entry("save", "Save", MapKeys.Save, dialogs.Save, startsGroup: true),
            Entry("save_as", "Save as...", MapKeys.SaveAs, dialogs.SaveAs),
            Entry("save_as_prefab", Text("file.save_as_prefab", "Save as prefab..."), MapKeys.SaveAsPrefab, dialogs.SaveAsPrefab, !map.Document.IsPrefab),
            Entry("export", "Export...", MapKeys.Export, dialogs.Export, files.Formats.Count > 0, true)
        ]);
        return all;
    }

    private IReadOnlyList<MapMenuEntry> Edit()
    {
        var (history, actions) = (map.Session.History, map.Actions);
        var all = new List<MapMenuEntry>
        {
            Entry("undo", history.Undo.Count > 0 ? $"Undo {MapActions.Words(history.Undo[^1].Label)}" : "Undo", MapKeys.Undo, actions.Undo, actions.CanUndo),
            Entry("redo", history.Redo.Count > 0 ? $"Redo {MapActions.Words(history.Redo[^1].Label)}" : "Redo", MapKeys.Redo, actions.Redo, actions.CanRedo)
        };
        if (overlays?.Has(IPanelOverlays.Commander) == true)
        {
            all.Add(Entry("search", Text("menu.search", "Search and run..."), MapKeys.Commander, () => overlays.Toggle(IPanelOverlays.Commander), startsGroup: true));
        }

        all.AddRange(selection.Edit.Select((entry, index) => index == 0 ? entry with { Item = entry.Item with { StartsGroup = true } } : entry));
        all.AddRange(Enum.GetValues<ElementKind>().Select(kind =>
            Entry($"kind.{kind.ToString().ToLowerInvariant()}", texts.NameOf(kind), MapKeys.KindAction(kind), () => map.Edit.Choose(kind), map.Edit.IsOn) with
            {
                IsChosen = map.Edit.IsOn && map.Edit.Kind == kind
            }));
        all.AddRange(map.Follows.All.Select((follow, index) =>
            Entry($"follow.{follow.Key}", follow.Title, follow.Key, follow.Begin, map.Edit.IsOn || (actions.HasSelection && !follow.IsForElements), index == 0)));
        return all;
    }

    private IReadOnlyList<MapMenuEntry> Object()
    {
        return
        [
            .. selection.Object,
            .. entities().Select((name, index) => Entry($"add.{name}", name, "", () => map.Actions.AddEntity(name), !map.Edit.IsOn, index == 0) with
            {
                Submenu = Text("menu.add_entity", "Add entity")
            })
        ];
    }

    private IReadOnlyList<MapMenuEntry> View()
    {
        var all = new List<MapMenuEntry>
        {
            Entry("frame", "Show selection", MapKeys.Frame, map.Actions.Frame),
            Entry("all_views", "All views", MapKeys.Maximise, () => map.State.Maximised = null, map.State.Maximised != null, true)
        };
        all.AddRange(Enum.GetValues<LevelView>().Select(kind =>
            Entry($"only.{kind.ToString().ToLowerInvariant()}", kind == LevelView.Perspective ? "Only 3D" : $"Only {kind.ToString().ToLowerInvariant()}", "",
                () => map.State.Maximised = kind) with
            {
                IsChosen = map.State.Maximised == kind
            }));
        if (map.Looks is { } looks)
        {
            // For the view that the mouse was in last, as with the key.
            var view = map.State.ActiveView;
            var title = Text("menu.look", "Look of {0}", texts.NameOf(view));
            all.AddRange(looks.Items(view).Select((look, index) => Entry($"look.{look.Id}", look.Label, "", () => looks.Choose(view, look.Id), startsGroup: index == 0) with
            {
                Submenu = title, IsChosen = look.IsChosen
            }));
            all.Add(Entry("next_look", Text("menu.next_look", "Next look"), MapKeys.NextLook, () => looks.Next(view)));
        }

        all.AddRange(panels.Panels.Where(panel => !panel.IsOverlay).Select((panel, index) =>
        {
            return Entry($"panel.{panel.Id}", panel.Title, PanelKeys.ActionOf(panel.Id), () => keys.Toggle(panel), startsGroup: index == 0) with
            {
                Submenu = Panels, IsChosen = keys.IsThere(panel)
            };
        }));
        all.Add(Entry("only_views", Text("menu.only_views", "Only the views"), MapKeys.OnlyViews, keys.ToggleOnlyViews) with { IsChosen = layout.Glimpse.OnlyViews });
        all.AddRange(
        [
            Entry("reset_layout", "Reset layout", "", () => attempt(() => layout.Reset(MapWindow.Person))),
            Entry("save_layout", "Save layout as...", "", dialogs.SaveLayout),
            Entry("undo_layout", "Undo layout change", "", () => attempt(() => layout.Undo(MapWindow.Person)), layout.CanUndo)
        ]);
        if (!layout.Workspace.IsBuiltIn)
        {
            all.Add(Entry("delete_workspace", $"Delete the workspace {layout.Workspace.Title}", "",
                () => attempt(() => layout.Delete(layout.Workspace.Id, MapWindow.Person))));
        }

        return all;
    }

    private MapMenuEntry Entry(string id, string label, string action, Action run, bool isEnabled = true, bool startsGroup = false)
    {
        return new MapMenuEntry(new PanelMenuItem(id, label, map.Keys.NameOf(action), isEnabled, startsGroup), run);
    }

    private string Text(string name, string english, params ReadOnlySpan<object> values)
    {
        return texts.Text(name, english, values);
    }
}
