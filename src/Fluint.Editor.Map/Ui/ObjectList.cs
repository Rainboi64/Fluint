//
// ObjectList.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Editor.Map.Rendering;
using Fluint.Editor.Map.Scene;
using Fluint.Editor.Map.Tools;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using ImGuiNET;
using Vector2 = System.Numerics.Vector2;

namespace Fluint.Editor.Map.Ui;

/// <summary>The panel on the left: everything in the level by name, groups with their members, and layers.</summary>
internal sealed class ObjectList(MapController map, Theme theme)
{
    private const float RowHeight = 24;

    private readonly HashSet<StableId> _expanded = [];
    private readonly List<(SceneObject Item, int Depth, bool HasMembers)> _rows = [];
    private string _filter = "";
    private LevelSelection? _seen;
    private (int, int, string) _rowsOf = (-1, 0, "");

    private Theme Theme => theme;

    private Palette Palette => theme.Palette;

    public void Draw()
    {
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##filter", "Search", ref _filter, 64);
        ImGui.Dummy(new Vector2(0, 2));
        Rebuild();

        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.BeginChild("rows", ImGui.GetContentRegionAvail(), ImGuiChildFlags.None);
        ImGui.PopStyleVar();
        if (_rows.Count == 0)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Vector(Palette.Muted));
            ImGui.PushTextWrapPos();
            ImGui.TextUnformatted(_filter.Length > 0 ? "Nothing has that in its name."
                : $"The level is empty. Press {map.Keys.NameOf(MapKeys.ToolAction(BlockTool.ToolId))} and drag a rectangle in the top view.");
            ImGui.PopTextWrapPos();
            ImGui.PopStyleColor();
        }

        ShowSelection();

        // Only the rows that can be seen are drawn; with 2,000 objects the others would cost more than the level itself.
        var top = ImGui.GetCursorPosY();
        var first = Math.Max((int)(ImGui.GetScrollY() / RowHeight), 0);
        var last = Math.Min(first + (int)(ImGui.GetWindowHeight() / RowHeight) + 2, _rows.Count);
        var others = Others();
        var selected = map.Session.Selection.Objects.ToHashSet();
        for (var i = first; i < last; i++)
        {
            ImGui.SetCursorPos(new Vector2(0, top + i * RowHeight)); // Both: the eye of the row before may have moved it.
            Row(i, selected, others);
        }

        ImGui.SetCursorPos(new Vector2(0, top + _rows.Count * RowHeight));
        ImGui.Dummy(new Vector2(1, 1));
        if (ImGui.IsWindowHovered() && !ImGui.IsAnyItemHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            map.Session.Selection = LevelSelection.Empty;
        }

        ImGui.EndChild();
    }

    private void Row(int index, HashSet<StableId> selected, Dictionary<StableId, string> others)
    {
        var (item, depth, hasMembers) = _rows[index];
        var list = ImGui.GetWindowDrawList();
        var at = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        ImGui.PushID(item.Id.ToString());
        ImGui.SetNextItemAllowOverlap();
        var clicked = ImGui.InvisibleButton("row", new Vector2(width, RowHeight));
        var isHovered = ImGui.IsItemHovered();
        if (isHovered && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
        {
            map.Actions.Frame();
        }

        var isSelected = selected.Contains(item.Id);
        if (isSelected || isHovered)
        {
            list.AddRectFilled(at, at + new Vector2(width, RowHeight - 1),
                isSelected ? Theme.Color(Palette.Accent, isHovered ? 0.24f : 0.18f) : Theme.Color(Palette.Raised), 4);
        }

        var x = at.X + 4 + depth * 14;
        var middle = at.Y + RowHeight / 2;
        var faded = item.IsHidden;
        var isOpen = hasMembers && (_expanded.Contains(item.Id) || _filter.Length > 0);
        if (hasMembers)
        {
            var color = Theme.Color(Palette.Muted);
            var arrow = new Vector2(x + 5, middle);
            if (isOpen)
            {
                list.AddTriangleFilled(arrow + new Vector2(-4, -2), arrow + new Vector2(4, -2), arrow + new Vector2(0, 3), color);
            }
            else
            {
                list.AddTriangleFilled(arrow + new Vector2(-2, -4), arrow + new Vector2(3, 0), arrow + new Vector2(-2, 4), color);
            }

            if (clicked && ImGui.GetMousePos().X < x + 14)
            {
                _ = _expanded.Remove(item.Id) || _expanded.Add(item.Id);
                _rowsOf.Item1 = -1;
                clicked = false;
            }
        }

        var icon = item.Kind switch
        {
            LevelObjectKind.Group => Icon.Group,
            LevelObjectKind.Layer => Icon.Layer,
            _ => item.Class == null ? Icon.Solid : Icon.Entity
        };
        var tone = isSelected ? Palette.Accent : item is { Class: not null } ? Palette.Entity : Palette.Muted;
        Icons.Draw(list, icon, new Vector2(x + 22, middle), Theme.Color(tone, faded ? 0.45f : 1), 14);
        list.PushClipRect(at, at + new Vector2(width - 28, RowHeight), true);
        Theme.Text(list, new Vector2(x + 34, at.Y + 4), item.Name, Theme.Color(isSelected ? Palette.Accent : Palette.Text, faded ? 0.45f : 1), 15);
        list.PopClipRect();
        if (others.TryGetValue(item.Id, out var user))
        {
            list.AddCircleFilled(new Vector2(at.X + width - 34, middle), 3.5f, Theme.Color(Palette.Other));
            if (isHovered)
            {
                ImGui.SetTooltip($"Selected by {user}");
            }
        }

        // The eye is only shown where it says something: on what is hidden, and under the mouse.
        ImGui.SameLine(0, 0);
        ImGui.SetCursorScreenPos(new Vector2(at.X + width - 26, at.Y));
        if (isHovered || item.IsMarkedHidden)
        {
            if (ImGui.InvisibleButton("eye", new Vector2(24, RowHeight)))
            {
                map.Actions.SetHidden([item.Id], !item.IsMarkedHidden);
                clicked = false;
            }

            Icons.Draw(list, item.IsMarkedHidden ? Icon.Hidden : Icon.Open, new Vector2(at.X + width - 14, middle),
                Theme.Color(ImGui.IsItemHovered() ? Palette.Text : Palette.Muted), 15);
            Theme.Tooltip(item.IsMarkedHidden ? "Show" : "Hide");
        }

        ImGui.PopID();
        if (clicked)
        {
            Select(index);
        }
    }

    private void Select(int index)
    {
        var io = ImGui.GetIO();
        var id = _rows[index].Item.Id;
        var now = map.Session.Selection.Objects;
        if (io.KeyShift && now.Length > 0 && _rows.FindIndex(row => row.Item.Id == now[^1]) is >= 0 and var from)
        {
            var range = _rows.Skip(Math.Min(from, index)).Take(Math.Abs(from - index) + 1).Select(row => row.Item.Id);
            _seen = LevelSelection.Of(now.Union(range));
        }
        else if (io.KeyCtrl || io.KeySuper)
        {
            _seen = now.Contains(id) ? LevelSelection.Of(now.Where(other => other != id)) : LevelSelection.Of([.. now, id]);
        }
        else
        {
            _seen = LevelSelection.Of(id);
        }

        map.Session.Selection = _seen;
    }

    // Opens and scrolls to what was selected somewhere else, so that the list and the views agree.
    private void ShowSelection()
    {
        var selection = map.Session.Selection;
        if (ReferenceEquals(selection, _seen))
        {
            return;
        }

        _seen = selection;
        if (selection.Objects.Length == 0 || map.Scene.Find(selection.Objects[0]) is not { } item)
        {
            return;
        }

        for (var (group, depth) = (map.Scene.Find(item.Group), 0); group != null && depth < 64; group = map.Scene.Find(group.Group), depth++)
        {
            if (_expanded.Add(group.Id))
            {
                _rowsOf.Item1 = -1;
            }
        }

        Rebuild();
        var row = _rows.FindIndex(entry => entry.Item == item);
        var top = row * RowHeight;
        if (row >= 0 && (top < ImGui.GetScrollY() || top + RowHeight > ImGui.GetScrollY() + ImGui.GetWindowHeight()))
        {
            ImGui.SetScrollY(top - ImGui.GetWindowHeight() / 2);
        }
    }

    private void Rebuild()
    {
        var key = (map.Scene.Version, _expanded.Count, _filter);
        if (key == _rowsOf)
        {
            return;
        }

        _rowsOf = key;
        _rows.Clear();
        var members = map.Scene.Objects.Where(item => !item.Group.IsNone).ToLookup(item => item.Group);
        var matches = _filter.Length == 0 ? null : new HashSet<StableId>();
        if (matches != null)
        {
            foreach (var item in map.Scene.Objects.Where(item => item.Name.Contains(_filter, StringComparison.OrdinalIgnoreCase)
                                                                || (item.Class?.Contains(_filter, StringComparison.OrdinalIgnoreCase) ?? false)))
            {
                for (var (current, depth) = (item, 0); current != null && depth < 64; current = map.Scene.Find(current.Group), depth++)
                {
                    matches.Add(current.Id);
                }
            }
        }

        foreach (var layer in map.Scene.Objects.Where(item => item.Kind == LevelObjectKind.Layer))
        {
            Add(layer, 0);
        }

        foreach (var item in map.Scene.Objects.Where(item => item.Kind != LevelObjectKind.Layer
                                                             && (item.Group.IsNone || map.Scene.Find(item.Group) == null)))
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

    private Dictionary<StableId, string> Others()
    {
        var names = MapWindow.NamesOf(map.Document.Sessions);
        var found = new Dictionary<StableId, string>();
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
