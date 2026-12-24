//
// ObjectsPanel.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Editor.Map.Scene;
using Fluint.Editor.Map.Tools;
using Fluint.Editor.Map.Ui;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Localization;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Panels;

/// <summary>Everything in the level by name: layers, groups with their members, and the rest.</summary>
public sealed class ObjectsPanel(ModulePacket packet, ILocalizationManager texts) : MapPanel(packet, texts)
{
    public const string PanelId = "map.objects";

    private readonly HashSet<StableId> _expanded = [];
    private readonly List<(SceneObject Item, int Depth, bool HasMembers)> _rows = [];
    private string _filter = "";

    // Counts the selections that were made somewhere else, because the list scrolls to each of them once.
    private int _reveals;
    private (MapScene?, int, int, string) _rowsOf;
    private LevelSelection? _seen;

    public override string Id => PanelId;

    public override string Title => Text("objects.title", "Objects");

    internal override void Draw(IPanelUi ui, MapWindow window)
    {
        var map = window.Controller;
        ui.TextField("search", ref _filter, "", Text("objects.search", "Search"), true);
        Rebuild(map);
        if (_rows.Count == 0)
        {
            ui.Text(_filter.Length > 0 ? Text("objects.nothing", "Nothing has that in its name.")
                : Text("objects.empty", "The level is empty. Press {0} and drag a rectangle in the top view.",
                    map.Keys.NameOf(MapKeys.ToolAction(BlockTool.ToolId))), ThemeColor.Muted);
        }

        if (map.Edit.IsOn)
        {
            ui.Text(Text("edit.list", "{0} leaves Edit mode, then others can be selected.", map.Keys.NameOf(MapKeys.EditMode)), ThemeColor.Muted);
        }

        ShowSelection(map);
        var others = Others(map);
        var selected = map.Session.Selection.Objects.ToHashSet();
        // The eye is only shown where it says something: on what is hidden, and under the mouse.
        var eyes = (Hide: new RowButton(Icons.Shown, Text("objects.hide", "Hide")), Show: new RowButton(Icons.Hidden, Text("objects.show", "Show"), true));
        var done = RowAction.None;
        var row = -1;
        // While something is dragged in a view, or follows the mouse, the level belongs to that.
        // In Edit mode it is about one block, which nobody should leave by accident.
        using (ui.Disabled(map.IsDragging || map.Edit.IsOn))
        {
            var reveal = map.Session.Selection.Objects is [var first, ..] ? _rows.FindIndex(entry => entry.Item.Id == first) : -1;
            var isFree = ui.List("list", _rows.Count, i =>
            {
                if (DrawRow(ui, map, i, selected, others, item => item.IsMarkedHidden ? eyes.Show : eyes.Hide) is not RowAction.None and var action)
                {
                    (done, row) = (action, i);
                }
            }, (reveal, _reveals.ToString()));
            if (isFree)
            {
                map.Session.Selection = _seen = LevelSelection.Empty;
            }
        }

        // Afterwards, because it can change the list that was just shown.
        if (row >= 0)
        {
            Do(map, done, row);
        }

        using (ui.Disabled(map.IsDragging))
        {
            window.Menu.Show(ui, done == RowAction.Menu);
        }
    }

    private RowAction DrawRow(IPanelUi ui, MapController map, int index, HashSet<StableId> selected, Dictionary<StableId, string> others, Func<SceneObject, RowButton> eye)
    {
        var (item, depth, hasMembers) = _rows[index];
        var icon = item.Kind switch
        {
            LevelObjectKind.Group => Icons.Group,
            LevelObjectKind.Layer => Icons.Layer,
            LevelObjectKind.Copy => Icons.Copy,
            LevelObjectKind.Living => Icons.Living,
            _ => item.Class == null ? Icons.Block : Icons.Entity
        };
        var mark = others.TryGetValue(item.Id, out var user) ? new RowMark(ThemeColor.Other, Text("objects.other", "Selected by {0}", user))
            : ProblemOf(map, item) is { } problem ? new RowMark(ThemeColor.Problem, problem) : null;
        bool? isOpen = hasMembers ? _expanded.Contains(item.Id) || _filter.Length > 0 : null;
        return ui.Row($"object.{item.Id}", item.Name, depth, selected.Contains(item.Id), isOpen,
            look: new RowLook(icon, item.Class == null ? ThemeColor.Muted : ThemeColor.Entity, item.IsHidden, mark, eye(item)));
    }

    // Why a copy is a placeholder.
    private static string? ProblemOf(MapController map, SceneObject item)
    {
        return item.Kind is not (LevelObjectKind.Copy or LevelObjectKind.Living) ? null
            : map.Document.ContentOf(item.Entity)?.Problem ?? (item.Kind == LevelObjectKind.Living ? map.Document.Growths.LostText(item.Entity) : null);
    }

    private void Do(MapController map, RowAction action, int row)
    {
        var item = _rows[row].Item;
        switch (action)
        {
            case RowAction.Activate when item.Kind == LevelObjectKind.Copy:
                map.Session.Selection = _seen = LevelSelection.Of(item.Id);
                map.Actions.OpenPrefab();
                break;
            case RowAction.Menu:
                map.Actions.SelectForMenu(item.Id);
                _seen = map.Session.Selection;
                break;
            case RowAction.Activate:
                map.Actions.Frame();
                break;
            case RowAction.Toggle:
                _ = _expanded.Remove(item.Id) || _expanded.Add(item.Id);
                _rowsOf = default;
                break;
            case RowAction.Button:
                map.Actions.SetHidden([item.Id], !item.IsMarkedHidden);
                break;
            default:
                map.Session.Selection = _seen = Selected(map.Session.Selection.Objects, action, row);
                break;
        }
    }

    private LevelSelection Selected(IReadOnlyList<StableId> now, RowAction action, int row)
    {
        var id = _rows[row].Item.Id;
        if (action == RowAction.Extend && now.Count > 0 && _rows.FindIndex(entry => entry.Item.Id == now[^1]) is >= 0 and var from)
        {
            return LevelSelection.Of(now.Union(_rows.Skip(Math.Min(from, row)).Take(Math.Abs(from - row) + 1).Select(entry => entry.Item.Id)));
        }

        return action != RowAction.Add ? LevelSelection.Of(id)
            : now.Contains(id) ? LevelSelection.Of(now.Where(other => other != id)) : LevelSelection.Of([.. now, id]);
    }

    // Opens and scrolls to what was selected somewhere else, so that the list and the views agree.
    private void ShowSelection(MapController map)
    {
        var selection = map.Session.Selection;
        if (ReferenceEquals(selection, _seen))
        {
            return;
        }

        // Picking a corner is not another selection for this list.
        var isSame = _seen?.Objects == selection.Objects;
        _seen = selection;
        if (isSame || selection.Objects.Length == 0 || map.Scene.Find(selection.Objects[0]) is not { } item)
        {
            return;
        }

        _reveals++;
        for (var (group, depth) = (map.Scene.Find(item.Group), 0); group != null && depth < 64; group = map.Scene.Find(group.Group), depth++)
        {
            if (_expanded.Add(group.Id))
            {
                _rowsOf = default;
            }
        }

        Rebuild(map);
    }

    private void Rebuild(MapController map)
    {
        var scene = map.Scene;
        var key = (scene, scene.Version, _expanded.Count, _filter);
        if (key == _rowsOf)
        {
            return;
        }

        _rowsOf = key;
        _rows.Clear();
        var members = scene.Objects.Where(item => !item.Group.IsNone).ToLookup(item => item.Group);
        var matches = _filter.Length == 0 ? null : new HashSet<StableId>();
        if (matches != null)
        {
            foreach (var item in scene.Objects.Where(item => item.Name.Contains(_filter, StringComparison.OrdinalIgnoreCase)
                                                             || (item.Class?.Contains(_filter, StringComparison.OrdinalIgnoreCase) ?? false)))
            {
                for (var (current, depth) = (item, 0); current != null && depth < 64; current = scene.Find(current.Group), depth++)
                {
                    matches.Add(current.Id);
                }
            }
        }

        foreach (var layer in scene.Objects.Where(item => item.Kind == LevelObjectKind.Layer))
        {
            Add(layer, 0);
        }

        foreach (var item in scene.Objects.Where(item => item.Kind != LevelObjectKind.Layer
                                                         && (item.Group.IsNone || scene.Find(item.Group) == null)))
        {
            Add(item, 0);
        }

        return;

        void Add(SceneObject item, int depth)
        {
            if ((matches != null && !matches.Contains(item.Id)) || depth > 32)
            {
                return;
            }

            var hasMembers = members[item.Id].Any();
            _rows.Add((item, depth, hasMembers));
            if (hasMembers && (matches != null || _expanded.Contains(item.Id)))
            {
                foreach (var member in members[item.Id])
                {
                    Add(member, depth + 1);
                }
            }
        }
    }

    private static Dictionary<StableId, string> Others(MapController map)
    {
        var found = new Dictionary<StableId, string>();
        if (map.Document.Sessions.Count < 2)
        {
            return found;
        }

        var names = MapWindow.NamesOf(map.Document.Sessions);
        foreach (var session in map.Document.Sessions.Where(session => session != map.Session))
        {
            foreach (var id in session.Selection.Objects)
            {
                found.TryAdd(id, names[session]);
            }
        }

        return found;
    }
}
