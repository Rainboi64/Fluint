//
// ObjectsPanel.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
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
/// <param name="packet">Has the open map editor.</param>
/// <param name="texts">The translations.</param>
/// <param name="palette">The colours of the materials, for the small squares.</param>
public sealed class ObjectsPanel(ModulePacket packet, ILocalizationManager texts, IMaterialPalette? palette = null) : MapPanel(packet, texts)
{
    public const string PanelId = "map.objects";

    private readonly MaterialColors _colors = new(palette);
    private readonly HashSet<StableId> _expanded = [];
    private readonly List<StableId> _found = [];
    private readonly List<(SceneObject Item, int Depth, int Members)> _rows = [];
    private ObjectFilter _filter = new("");

    // Counts the selections that were made somewhere else, because the list scrolls to each of them once.
    private int _reveals;
    private (MapScene?, int, int, ObjectFilter?) _rowsOf;
    private string _search = "";
    private LevelSelection? _seen;

    public override string Id => PanelId;

    public override string Title => Text("objects.title", "Objects");

    internal override void Draw(IPanelUi ui, MapWindow window)
    {
        var map = window.Controller;
        var key = ui.Search("search", ref _search, Text("objects.search", "brick, w>2"), small: true);
        if (_filter.Text != _search)
        {
            _filter = new ObjectFilter(_search);
        }

        Rebuild(map);
        if (!_filter.IsEmpty && _found.Count > 0)
        {
            using (ui.Disabled(map.IsDragging || map.Edit.IsOn))
            {
                if (ui.Link("found", _found.Count == 1 ? Text("objects.found.one", "Select the one found") : Text("objects.found", "Select all {0} found", _found.Count), hint: Text("objects.found.hint", "Enter in the field does the same."))
                    || (key is SearchKey.Enter or SearchKey.ShiftEnter && !map.IsDragging && !map.Edit.IsOn))
                {
                    map.Session.Selection = _seen = LevelSelection.Of(_found);
                }
            }
        }

        if (_rows.Count == 0)
        {
            ui.Text(!_filter.IsEmpty ? Text("objects.nothing", "Nothing is like that. A word is a part of a name, a class or a material; w, h and d are sizes, as in w>2.")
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
        var (item, depth, members) = _rows[index];
        var mark = others.TryGetValue(item.Id, out var user) ? new RowMark(ThemeColor.Other, Text("objects.other", "Selected by {0}", user))
            : ProblemOf(map, item) is { } problem ? new RowMark(ThemeColor.Problem, problem) : null;
        bool? isOpen = members > 0 ? _expanded.Contains(item.Id) || !_filter.IsEmpty : null;
        var action = ui.Row($"object.{item.Id}", item.Name, depth, selected.Contains(item.Id), isOpen,
            look: new RowLook(Icons.Of(item.Kind, item.Class), item.Class == null ? ThemeColor.Muted : ThemeColor.Entity, item.IsHidden, mark, eye(item))
            {
                End = members > 0 ? members.ToString(CultureInfo.InvariantCulture) : null,
                Swatch = item is { HasGeometry: true, Class: null, Materials: [{ Length: > 0 } material, ..] } ? _colors.Of(map, material) : null
            });
        ui.Offer(new PanelDrag(PanelDrag.Item, item.Id.ToString(), item.Name));
        return action;
    }

    // Why a copy is a placeholder.
    private static string? ProblemOf(MapController map, SceneObject item)
    {
        return item.Kind == LevelObjectKind.Repeat ? map.Document.Repeats.Of(item.Entity)?.Problem
            : item.Kind is not (LevelObjectKind.Copy or LevelObjectKind.Living) ? null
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
        _found.Clear();
        var members = scene.Objects.Where(item => !item.Group.IsNone).ToLookup(item => item.Group);
        var matches = _filter.IsEmpty ? null : new HashSet<StableId>();
        if (matches != null)
        {
            foreach (var item in scene.Objects.Where(_filter.Matches))
            {
                _found.Add(item.Id);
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

            var count = members[item.Id].Count();
            _rows.Add((item, depth, count));
            if (count > 0 && (matches != null || _expanded.Contains(item.Id)))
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
        foreach (var other in map.Others.All)
        {
            foreach (var id in other.Selected)
            {
                found.TryAdd(id, other.Name);
            }
        }

        return found;
    }
}
