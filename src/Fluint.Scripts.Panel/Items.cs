//
// Items.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Localization;
using Fluint.Layer.Properties;
using Fluint.Layer.Scripts;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Nodes;
using Fluint.Layer.UI.Panels;

namespace Fluint.Scripts.Panel;

/// <summary>What the script points at in the level or prefab: the list of it, and the menu to point at something else without dragging it.</summary>
internal sealed class Items(Board board, ILocalizationManager? texts)
{
    private readonly Dictionary<string, string?> _names = new(StringComparer.Ordinal);
    private bool _opens;
    private string? _repairs;
    private (LevelDocument? Document, long Revision) _seen;

    /// <summary>What is called differently by now is shown with the name that it has.</summary>
    public NodeGraph Named(NodeGraph graph)
    {
        var script = board.Drawing!.Script;
        return !script.Boxes.Any(box => box.Kind == ScriptKinds.Item && box.In == board.Function && NameOf(box) is { } now && now != PointedItems.NameIn(box)) ? graph
            : graph with { Boxes = [.. graph.Boxes.Select(box => board.BoxOf(box.Id) is { Kind: ScriptKinds.Item } own && NameOf(own) is { } name ? box with { Title = name } : box)] };
    }

    public void Draw(IPanelUi ui)
    {
        if (board.Drawing is not { } drawing || ScriptSurfaces.IsSurface(drawing.Script))
        {
            return;
        }

        ui.Heading(texts.Text("items", "Items"));
        foreach (var box in drawing.Script.Boxes.Where(box => box.Kind == ScriptKinds.Item).DistinctBy(KeyOf).OrderBy(box => NameOf(box) ?? PointedItems.NameIn(box), StringComparer.OrdinalIgnoreCase))
        {
            var name = NameOf(box);
            var label = name ?? PointedItems.NameIn(box);
            var action = ui.Row($"item.{KeyOf(box)}", label, hint: name != null ? texts.Text("item.hint", "Drag it into the drawing to use it once more.") : null,
                look: new RowLook(IsFaded: name == null, Mark: name == null ? new RowMark(ThemeColor.Problem, texts.Text("item.gone", "It is not in the level that is open. It was deleted, or it is in another level.")) : null));
            if (name != null && Find(KeyOf(box)) != null)
            {
                ui.Offer(new PanelDrag(PanelDrag.Item, KeyOf(box), label));
            }

            if (action != RowAction.None && drawing.Script.Boxes.FirstOrDefault(other => other.In == board.Function && other.Kind == ScriptKinds.Item && KeyOf(other) == KeyOf(box)) is { } here)
            {
                board.Select(here.Name);
            }
        }

        using (ui.Disabled(drawing.Damage != null))
        {
            _opens = ui.Link("add_item", texts.Text("item.add", "+ Item"), hint: texts.Text("item.add.hint", "Something of the level that the script gets and sets the properties of. Dragging it here from the list of objects does the same."));
        }
    }

    /// <summary>What a box points at, and how it points at something else.</summary>
    public void DrawDetails(IPanelUi ui, ScriptDrawing drawing, ScriptBox box)
    {
        var label = ScriptReading.LabelOf(box.In, box.Name);
        ui.Heading(NameOf(box) ?? PointedItems.NameIn(box), true, texts.Text("item", "Item"));
        ui.Text(texts.Text("item.about", "Something of the level. Pull a wire from it to get or set what it has. In every copy of a prefab it is that copy's own."), ThemeColor.Muted);
        foreach (var problem in drawing.Problems.Where(problem => problem.Box == label))
        {
            ui.Text($"{problem.Message} {problem.Hint}".TrimEnd(), problem.IsError ? ThemeColor.Problem : ThemeColor.Warning);
        }

        if (NameOf(box) == null)
        {
            ui.Text(texts.Text("item.gone", "It is not in the level that is open. It was deleted, or it is in another level."), ThemeColor.Problem);
        }

        var opens = ui.Link($"item.other.{label}", texts.Text("item.other", "Point at something else"), hint: texts.Text("item.other.hint", "Its wires stay."));
        if (opens)
        {
            _repairs = label;
        }

        if (_repairs == label && ui.Menu($"item.others.{label}", opens, All, texts.Text("item.search", "Find something in the level")) is { } value && Find(value) is { } found)
        {
            _repairs = null;
            board.Do(new SetScriptBox(box.Name, PointedItems.InputsFor(found.Document, found.Entity), In: box.In));
        }
    }

    /// <summary>The list of everything that can be pointed at.</summary>
    /// <returns>What was chosen, as in <see cref="PanelDrag.Item" />.</returns>
    public string? Menu(IPanelUi ui)
    {
        return ui.Menu("item", _opens, All, texts.Text("item.search", "Find something in the level"));
    }

    /// <summary>The document and the object that a dragged item is, or null when it is in none that is open.</summary>
    public (LevelDocument Document, Entity Entity)? Find(string value)
    {
        return board.Workspace.Current is { } document && StableId.TryParse(value, out var id) && document.Registry.TryGetEntity(id, out var entity) && document.Registry.Has<ObjectName>(entity) ? (document, entity) : null;
    }

    // What is selected in the views comes first, because that is what somebody has in mind.
    private IReadOnlyList<PanelMenuItem> All()
    {
        if (board.Workspace.Current is not { } document)
        {
            return [];
        }

        var chosen = board.Workspace.Map.SessionIn(document).Selection.Objects.ToHashSet();
        return
        [
            .. document.Objects().Where(document.Registry.Has<ObjectName>).Select(entity => (Id: document.IdOf(entity), Name: document.NameOf(entity)))
                .OrderBy(item => !chosen.Contains(item.Id)).ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                .Select(item => new PanelMenuItem(item.Id.ToString(), item.Name, chosen.Contains(item.Id) ? texts.Text("item.selected", "selected") : ""))
        ];
    }

    private string? NameOf(ScriptBox box)
    {
        var now = (board.Workspace.Current, board.Workspace.Current?.ContentRevision ?? 0);
        if (_seen != now)
        {
            _seen = now;
            _names.Clear();
        }

        var key = KeyOf(box);
        if (!_names.TryGetValue(key, out var name))
        {
            _names.Add(key, name = PointedItems.Of(board.Workspace, box)?.Name);
        }

        return name;
    }

    private static string KeyOf(ScriptBox box)
    {
        return box.Set["id"] is { } json && ScriptTypes.Read(ScriptTypes.Text, json) is string { Length: > 0 } id ? id : PointedItems.NameIn(box);
    }
}
