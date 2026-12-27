//
// MainMenu.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Editor.Map.Tools;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.UI.Panels;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Editor.Map.Ui;

/// <summary>What the menus at the top offer, as data: the window draws them, and the same things can be searched for.</summary>
internal sealed class MainMenu(MapController map, MapFiles files, Dialogs dialogs, IPanelLayout layout, IPanelHost panels, IPanelOverlays? overlays,
    MapMenu selection, PanelKeys keys, LevelWorkspace workspace, Func<IReadOnlyList<string>> entities, Action<Action> attempt, ILocalizationManager? texts)
{
    /// <summary>What the menu inside the menu is called that opens and closes panels.</summary>
    private const string Panels = "Panels";

    // What the ids of the tools begin with.
    internal const string Tool = "tool.", Panel = "panel.";

    private readonly OpeningChoice _opening = new(map);

    /// <summary>The menus from left to right.</summary>
    public IReadOnlyList<(string Title, Func<IReadOnlyList<MapMenuEntry>> Entries)> All =>
    [
        ("File", File), ("Edit", Edit), ("Object", Object), (Text("menu.tools", "Tools"), Tools), ("View", View)
    ];

    private IReadOnlyList<MapMenuEntry> File()
    {
        var all = new List<MapMenuEntry>
        {
            Entry("new", "New", MapKeys.New, files.New),
            Entry("new_prefab", Text("file.new_prefab", "New prefab"), MapKeys.NewPrefab, files.NewPrefab),
            Entry("open", "Open...", MapKeys.Open, dialogs.Open),
            Entry("start", Text("file.start", "Start screen"), "", () => workspace.Start.Show(workspace.Current))
        };
        if (files.Shelf != null && panels.Panels.FirstOrDefault(panel => panel.Id == IProjectShelf.Panel) is { } projects)
        {
            all.Add(Entry("projects", Text("file.projects", "Projects..."), "", () => attempt(() => layout.Open(projects.Id, MapWindow.Person)), startsGroup: true));
        }

        if (files.Outside is { } outside)
        {
            all.Add(Entry("open_outside", Text("file.open_outside", "Open from this computer..."), "", outside.AskForFile));
            all.AddRange(outside.Samples.Select(sample => Entry($"sample.{sample.Id}", sample.Title, "", () => outside.AskForSample(sample.Id)) with
            {
                Submenu = Text("file.samples", "Samples")
            }));
        }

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
        if (files.Outside != null)
        {
            all.Add(Entry("download", Text("file.download", "Download"), MapKeys.Download, files.Download));
        }

        if (files.Shelf is { } shelf)
        {
            all.Add(Entry("download_project", Text("file.download_project", "Download the project"), "", shelf.Give));
        }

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

        if (map.ShowKeys is { } show)
        {
            all.Add(Entry("keys", Text("menu.keys", "What every key does"), MapKeys.KeyMap, show) with { OtherWords = Text("menu.keys.words", "shortcuts keyboard hotkeys cheat sheet key map bindings") });
        }

        all.AddRange(selection.Edit.Select((entry, index) => index == 0 ? entry with { Item = entry.Item with { StartsGroup = true } } : entry));
        all.AddRange(Enum.GetValues<ElementKind>().Select(kind =>
            Entry($"kind.{kind.ToString().ToLowerInvariant()}", texts.NameOf(kind), MapKeys.KindAction(kind), () => map.Edit.Choose(kind), map.Edit.IsOn) with
            {
                IsChosen = map.Edit.IsOn && map.Edit.Kind == kind
            }));
        all.AddRange(map.Follows.All.Select((follow, index) =>
            Entry($"follow.{follow.Key}", follow.Title, follow.Key, follow.Begin, map.Edit.IsOn || (actions.HasSelection && !follow.IsForElements), index == 0) with { OtherWords = follow.OtherWords }));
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

    private IReadOnlyList<MapMenuEntry> Tools()
    {
        var grid = map.Session.Grid;
        return
        [
            .. map.Tools.Select(tool => Entry($"{Tool}{tool.Id}", tool.Title, MapKeys.ToolAction(tool.Id), () => map.Choose(tool)) with { IsChosen = map.ActiveTool == tool, OtherWords = tool.OtherWords }),
            .. Enum.GetValues<MapGizmo>().Select((gizmo, index) =>
                Entry($"arrows.{gizmo.ToString().ToLowerInvariant()}", texts.ArrowsOf(gizmo), MapKeys.ArrowsAction(gizmo), () => map.Actions.SetArrows(gizmo), !map.Edit.IsOn, index == 0) with
                {
                    IsChosen = !map.Edit.IsOn && map.State.Gizmo == gizmo
                }),
            Entry("snap", Text("menu.snap", "Snap to the grid"), MapKeys.Snap, map.Actions.ToggleSnap, startsGroup: true) with { IsChosen = grid.Snap },
            Entry("snap_objects", Text("menu.snap_objects", "Snap to objects"), MapKeys.SnapObjects, map.Actions.ToggleCatching) with { IsChosen = map.State.CatchesObjects },
            Entry("grid_smaller", Text("menu.grid_smaller", "Smaller grid"), MapKeys.GridSmaller, () => map.Actions.SetGrid(grid.Size / 2)),
            Entry("grid_larger", Text("menu.grid_larger", "Larger grid"), MapKeys.GridLarger, () => map.Actions.SetGrid(grid.Size * 2)),
            .. MapActions.GridSizes.Select(size => Entry($"grid.{size}", Text("menu.grid", "Grid {0}", Snapping.Metres(size)), "", () => map.Actions.SetGrid(size)) with
            {
                Submenu = Text("menu.grid_size", "Grid size"), IsChosen = size == grid.Size
            })
        ];
    }

    private IReadOnlyList<MapMenuEntry> View()
    {
        var all = new List<MapMenuEntry>
        {
            Entry("frame", "Show selection", MapKeys.Frame, map.Actions.Frame),
            Entry("walk", Text("menu.walk", "Walk through the 3D view"), MapKeys.Walk, map.Walk.Toggle) with { IsChosen = map.Walk.IsOnNow },
            Entry("walk_on_foot", Text("menu.walk_on_foot", "Walk on foot"), "", map.Walk.ToggleFeet) with { IsChosen = map.Walk.IsOnFootNow },
            Entry("fill", layout.Alone == null ? Text("view.fill", "Only the last used view") : Text("view.all", "All views"), MapKeys.Maximise, () => map.Fill?.Invoke(), startsGroup: true),
            Entry("reset_views", Text("view.reset", "Back to four views"), ViewSwitch.ResetAction, () => attempt(() => layout.ResetViews(MapWindow.Person)))
        };
        if (map.Looks is { } looks)
        {
            // For the view that the mouse was in last, as with the key.
            var view = map.State.ActiveView;
            var title = Text("menu.look", "Look of {0}", texts.NameOf(map.State.DirectionOf(view)));
            all.AddRange(looks.Items(view).Select((look, index) => Entry($"look.{look.Id}", look.Label, ViewSwitch.ActionOf(look.Id), () => looks.Choose(view, look.Id), startsGroup: index == 0) with
            {
                Submenu = title, IsChosen = look.IsChosen
            }));
            all.Add(Entry("next_look", Text("menu.next_look", "Next look"), MapKeys.NextLook, () => looks.Next(view)));
            if (map.Section is { } section)
            {
                var cuts = Text("menu.section", "Cut open {0}", texts.NameOf(map.State.DirectionOf(view)));
                all.AddRange(section.Items(view).Select(item => Entry(item.Id, item.Label, item.Id == "section" ? MapKeys.Section : "", () => section.Choose(view, item.Id), item.IsEnabled) with
                {
                    Submenu = item.Id == "hidden_lines" ? null : cuts, IsChosen = item.IsChosen
                }));
            }

            var quality = Text("menu.quality", "Quality of {0}", texts.NameOf(map.State.DirectionOf(view)));
            all.AddRange(looks.Qualities(view).Select(item => Entry(item.Id, item.Label, "", () => looks.ChooseQuality(view, item.Id)) with { Submenu = quality, IsChosen = item.IsChosen }));
        }

        all.Add(Entry("opening_view", Text("menu.opening_view", "The level opens with this view"), "", _opening.Toggle, _opening.IsPossible) with { IsChosen = _opening.IsThis });
        if (map.Actions.HasGuides)
        {
            all.AddRange(
            [
                Entry("guides", Text("menu.guides", "Guides"), MapKeys.Guides, map.Actions.ToggleGuides, startsGroup: true) with { IsChosen = map.State.ShowsGuides },
                Entry("dimensions", Text("menu.dimensions", "Dimensions"), MapKeys.Dimensions, map.Actions.ToggleDimensions) with { IsChosen = map.State.ShowsDimensions },
                Entry("delete_guides", Text("menu.delete_guides", "Delete all guides"), MapKeys.DeleteGuides, map.Actions.DeleteGuides)
            ]);
        }

        all.Add(Entry("problems", Text("menu.problems", "Notes on problems"), MapKeys.Problems, map.Actions.ToggleProblems, startsGroup: !map.Actions.HasGuides) with
        {
            IsChosen = map.State.ShowsProblems, OtherWords = Text("menu.problems.words", "check errors warnings repair")
        });
        all.AddRange(panels.Panels.Where(panel => panel is { IsOverlay: false, IsView: false }).Select((panel, index) =>
        {
            return Entry($"{Panel}{panel.Id}", panel.Title, PanelKeys.ActionOf(panel.Id), () => keys.Toggle(panel), startsGroup: index == 0) with
            {
                Submenu = Panels, IsChosen = keys.IsThere(panel)
            };
        }));
        all.Add(Entry("only_views", Text("menu.only_views", "Only the views"), MapKeys.OnlyViews, keys.ToggleOnlyViews) with { IsChosen = layout.Glimpse.OnlyViews });
        var current = layout.Workspace.Id;
        all.AddRange(layout.Workspaces.Select((workspace, index) =>
            Entry($"workspace.{workspace.Id}", workspace.Title, "", () => attempt(() => layout.Switch(workspace.Id, MapWindow.Person)), startsGroup: index == 0) with
            {
                Submenu = Text("menu.workspace", "Workspace"), IsChosen = workspace.Id == current
            }));
        all.Add(Entry("next_workspace", Text("menu.next_workspace", "Next workspace"), MapKeys.NextWorkspace, keys.NextWorkspace, layout.Workspaces.Count > 1));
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
        return new MapMenuEntry(new PanelMenuItem(id, label, map.Keys.NameOf(action), isEnabled, startsGroup), run) { Action = action };
    }

    private string Text(string name, string english, params ReadOnlySpan<object> values)
    {
        return texts.Text(name, english, values);
    }
}
