//
// Strip.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Fluint.Layer.Localization;
using Fluint.Layer.Playing;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using Fluint.Layer.Values;

namespace Fluint.Flows.Panel;

/// <summary>Beside the drawing: everything about the selected box, or about the whole flow. An agent finds here what it cannot see on the drawing.</summary>
internal sealed class Strip(Board board, Hand hand, Player player, ILocalizationManager? texts)
{
    private static readonly string[] Types = ["small", "whole", "number"];

    private string _layer = "";
    private string _setting = "";

    public void Draw(IPanelUi ui)
    {
        if (board.Drawing is not { } drawing)
        {
            return;
        }

        using (ui.Disabled(drawing.Damage != null))
        {
            if (board.Wire is { } wire)
            {
                DrawWire(ui, wire);
            }
            else if (board.Chosen is { } box)
            {
                DrawBox(ui, box);
            }
            else if (board.View.Selected.Count > 1)
            {
                DrawSeveral(ui);
            }
            else
            {
                DrawFlow(ui, drawing);
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // One box
    // ---------------------------------------------------------------------------------------------------------

    private void DrawBox(IPanelUi ui, FlowBox box)
    {
        var shape = board.Shapes[box.Name];
        ui.Heading(box.Name, true);
        if (shape.Info?.Description is not "")
        {
            ui.Text(shape.Info?.Description ?? texts.Text("missing", "Nobody knows this box now. Its module or its file is missing."), shape.Info == null ? ThemeColor.Problem : ThemeColor.Muted);
        }

        foreach (var problem in board.Drawing!.Problems.Where(problem => problem.Box.Split('/')[0] == box.Name))
        {
            ui.Text($"{problem.Message} {problem.Hint}".TrimEnd(), problem.IsError ? ThemeColor.Problem : ThemeColor.Warning);
        }

        var name = box.Name;
        if (ui.TextField("box.rename", ref name, texts.Text("name", "Name")) && name.Trim() is { Length: > 0 } to && to != box.Name && board.Do(new RenameFlowBox(box.Name, to)))
        {
            board.Select([to]);
            return;
        }

        foreach (var setting in shape.Info?.Settings ?? [])
        {
            DrawSetting(ui, $"set.{setting.Name}", box.Name, setting with { Choices = hand.ChoicesOf(setting) });
        }

        using (ui.Line())
        {
            if (box.IsFlow)
            {
                if (ui.Button("box.inside", texts.Text("inside", "Go inside"), hint: "Tab"))
                {
                    hand.GoInto(box.Name);
                    return;
                }
            }
            else
            {
                // It starts another program.
                using (ui.PersonOnly())
                {
                    if (ui.Button("box.code", texts.Text("code", "Open its code"), hint: "Tab"))
                    {
                        hand.GoInto(box.Name);
                    }
                }
            }

            if (ui.Button("box.delete", texts.Text("delete", "Delete")))
            {
                board.Remove();
                return;
            }
        }

        DrawWires(ui, box);
    }

    private void DrawSetting(IPanelUi ui, string id, string? box, ValueInfo setting)
    {
        var json = board.ValueOf(box, setting.Name);
        if (box != null && json?.StartsWith("\"$", StringComparison.Ordinal) == true)
        {
            // It is no number or colour of its own, so no slider for it.
            using (ui.Columns(3, 1))
            {
                ui.Text(texts.Text("from_flow", "{0}: \"{1}\" of the flow", setting.Title, PanelValues.TextOf(json)[1..]), ThemeColor.Information);
                if (ui.Button($"{id}.own", texts.Text("own", "Own"), hint: texts.Text("own.hint", "Gives this box a value of its own.")))
                {
                    var flow = board.Drawing!.Flow.Settings[PanelValues.TextOf(json)[1..]];
                    board.Set(box, setting.Name, flow, false);
                }
            }

            return;
        }

        if (ui.Value(id, setting, ref json))
        {
            board.Set(box, setting.Name, json, ui.IsContinuing);
        }
    }

    private void DrawWires(IPanelUi ui, FlowBox box)
    {
        var shape = board.Shapes[box.Name];
        foreach (var port in shape.Inputs)
        {
            ui.Text($"{texts.Text("in", "In")}: {port.Name} ({texts.NameOf(port.Kind)})", ThemeColor.Muted);
            Rows(board.Strands.Where(strand => strand.Ends.To == $"{box.Name}.{port.Name}"), strand => strand.Ends.From);
        }

        foreach (var port in shape.Outputs)
        {
            ui.Text($"{texts.Text("out", "Out")}: {port.Name} ({texts.NameOf(port.Kind)})", ThemeColor.Muted);
            Rows(board.Strands.Where(strand => strand.Ends.From == $"{box.Name}.{port.Name}"), strand => strand.Ends.To);
        }

        void Rows(IEnumerable<Strand> strands, Func<Strand, string> other)
        {
            foreach (var strand in strands)
            {
                if (ui.Row($"wire.{strand.Ends.From}>{strand.Ends.To}", other(strand), 1, hint: texts.Text("wire", "A wire")) == RowAction.Select)
                {
                    board.Select([]);
                    board.Wire = strand.Ends;
                }
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // A wire, and several boxes
    // ---------------------------------------------------------------------------------------------------------

    private void DrawWire(IPanelUi ui, (string From, string To) wire)
    {
        ui.Heading(texts.Text("wire", "A wire"), true);
        ui.Text($"{wire.From} > {wire.To}");
        if (board.Strands.FirstOrDefault(strand => strand.Ends == wire) is { } strand)
        {
            ui.Text(texts.NameOf(strand.Kind), ThemeColor.Muted);
            if (player.StatusOf(strand) is { } status)
            {
                ui.Text(texts.Text("wire.live", "{0} in the last tick, {1} in all", status.Last, status.Total), ThemeColor.Muted);
            }
        }

        if (ui.Button("wire.cut", texts.Text("cut", "Cut the wire")))
        {
            board.Remove();
        }
    }

    private void DrawSeveral(IPanelUi ui)
    {
        ui.Heading(texts.Text("several", "{0} boxes", board.View.Selected.Count), true);
        ui.Text(texts.Text("gather.hint", "Together they can be one box, which other flows can use too. Its wires stay, and Tab goes inside."), ThemeColor.Muted);
        var name = "";
        if (ui.TextField("gather.name", ref name, texts.Text("gather", "Make a box of these"), texts.Text("gather.name", "Its name, then Enter")) && name.Trim().Length > 0)
        {
            board.Gather(name);
            return;
        }

        using (ui.Line())
        {
            if (ui.Button("several.duplicate", texts.Text("duplicate", "Duplicate")))
            {
                hand.Duplicate();
            }

            if (ui.Button("several.delete", texts.Text("delete", "Delete")))
            {
                board.Remove();
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // The whole flow
    // ---------------------------------------------------------------------------------------------------------

    private void DrawFlow(IPanelUi ui, FlowDrawing drawing)
    {
        var flow = drawing.Flow;
        ui.Heading(FlowFiles.NameOf(drawing.Path), true);
        foreach (var problem in drawing.Problems.Where(problem => problem.Box.Length == 0))
        {
            ui.Text($"{problem.Message} {problem.Hint}".TrimEnd(), problem.IsError ? ThemeColor.Problem : ThemeColor.Warning);
        }

        var about = flow.About;
        if (ui.TextField("flow.about", ref about, texts.Text("about", "What it does")))
        {
            board.Do(new SetFlow(About: about));
        }

        DrawSettings(ui, drawing);
        var beat = flow.Beat;
        if (ui.Number("flow.beat", ref beat, 0.001, 3600, texts.Text("beat", "Beat"), texts.Text("beat.hint", "The time between two beats of the clocks in the flow."), unit: "s"))
        {
            board.Do(new SetFlow(Beat: beat));
        }

        DrawGrid(ui, flow);
        ui.Heading(texts.Text("boxes", "Boxes"));
        foreach (var box in flow.Boxes)
        {
            var wrong = board.Wrong.GetValueOrDefault(box.Name);
            switch (ui.Row($"box.{box.Name}", box.Name, hint: box.Node,
                        look: wrong == null ? null : new RowLook(Mark: new RowMark(wrong.IsError ? ThemeColor.Problem : ThemeColor.Warning, wrong.Message))))
            {
                case RowAction.Select or RowAction.Add or RowAction.Extend:
                    board.Select([box.Name]);
                    return;
                case RowAction.Activate when box.IsFlow:
                    hand.GoInto(box.Name);
                    return;
            }
        }
    }

    private void DrawSettings(IPanelUi ui, FlowDrawing drawing)
    {
        // As a box this flow already says what its settings are.
        var known = board.Editor.Nodes.GetValueOrDefault(drawing.Path)?.Settings ?? [];
        ui.Heading(texts.Text("settings", "Settings of the flow"));
        foreach (var (name, _) in drawing.Flow.Settings.OrderBy(setting => setting.Key, StringComparer.Ordinal))
        {
            using (ui.Columns(6, 1))
            {
                DrawSetting(ui, $"flow.set.{name}", null, known.FirstOrDefault(setting => setting.Name == name) ?? new ValueInfo(name, ValueInfo.InWords(name), "", ValueKind.Text, null));
                if (ui.Button($"flow.set.{name}.remove", "x", hint: texts.Text("setting.remove", "Removes this setting.")))
                {
                    board.Do(new SetFlow(Unset: [name]));
                }
            }
        }

        if (ui.TextField("flow.set.new", ref _setting, placeholder: texts.Text("setting.new", "New: name = value"),
                hint: texts.Text("setting.new.hint", "Whoever uses the flow can set it. Right click on a setting of a box to use it there.")) && _setting.Trim().Length > 0)
        {
            var parts = _setting.Split('=', 2, StringSplitOptions.TrimEntries);
            var value = parts.Length < 2 || parts[1].Length == 0 ? "1" : IsPlain(parts[1]) ? parts[1] : JsonSerializer.Serialize(parts[1]);
            if (board.Do(new SetFlow(Settings: Layer.Levels.PropertyMap.Empty.With(parts[0], value))))
            {
                _setting = "";
            }
        }

        static bool IsPlain(string text)
        {
            try
            {
                using var json = JsonDocument.Parse(text);
                return json.RootElement.ValueKind is JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False;
            }
            catch (JsonException)
            {
                return false;
            }
        }
    }

    private void DrawGrid(IPanelUi ui, FlowDocument flow)
    {
        var hasGrid = flow.Grid != null;
        if (ui.Checkbox("flow.grid", ref hasGrid, texts.Text("grid", "A grid of cells"), texts.Text("grid.hint", "For rules about neighbours, such as the Game of Life.")))
        {
            Set(hasGrid ? new CellGridInfo(32, 1, 32, new Layer.Mathematics.Vector3(-16, 0, -16), 1, false, [new GridLayerInfo("alive", GridLayerType.Small)]) : null);
            return;
        }

        if (flow.Grid is not { } grid)
        {
            return;
        }

        var (east, up, south, cell, wraps) = (grid.East, grid.Up, grid.South, grid.CellSize, grid.Wraps);
        using (ui.Columns(3))
        {
            var hint = texts.Text("grid.size", "How many cells there are to the east, up and to the south.");
            if (ui.Number("flow.grid.east", ref east, 1, 100_000, texts.Text("east", "East"), hint) | ui.Number("flow.grid.up", ref up, 1, 100_000, texts.Text("up", "Up"), hint)
                                                                                             | ui.Number("flow.grid.south", ref south, 1, 100_000, texts.Text("south", "South"), hint))
            {
                Set(grid with { East = east, Up = up, South = south });
                return;
            }
        }

        var at = grid.At;
        if (ui.Vector("flow.grid.at", ref at, texts.Text("grid.at", "Corner in the level"), unit: "m") && !ui.IsContinuing)
        {
            Set(grid with { At = at });
            return;
        }

        if (ui.Number("flow.grid.cell", ref cell, 0.001f, 1000, texts.Text("cell", "Cell"), texts.Text("cell.hint", "The length of a side of a cell."), unit: "m"))
        {
            Set(grid with { CellSize = cell });
            return;
        }

        if (ui.Checkbox("flow.grid.wraps", ref wraps, texts.Text("wraps", "Around the edge"), texts.Text("wraps.hint", "What leaves on one side comes back on the other.")))
        {
            Set(grid with { Wraps = wraps });
            return;
        }

        foreach (var layer in grid.Layers)
        {
            using (ui.Columns(6, 1))
            {
                var type = Types[(int)layer.Type];
                if (ui.Choice($"flow.layer.{layer.Name}", ref type, Types, layer.Name, hint: texts.Text("layer.hint", "small: 0 to 255. whole: any whole number. number: with digits after the point.")))
                {
                    Set(grid with { Layers = grid.Layers.Replace(layer, layer with { Type = (GridLayerType)Array.IndexOf(Types, type) }) });
                    return;
                }

                if (ui.Button($"flow.layer.{layer.Name}.remove", "x", hint: texts.Text("layer.remove", "Removes this layer.")))
                {
                    Set(grid with { Layers = grid.Layers.Remove(layer) });
                    return;
                }
            }
        }

        if (ui.TextField("flow.layer.new", ref _layer, placeholder: texts.Text("layer.new", "New layer")) && _layer.Trim() is { Length: > 0 } name && grid.Layers.All(layer => layer.Name != name)
            && Set(grid with { Layers = grid.Layers.Add(new GridLayerInfo(name, GridLayerType.Small)) }))
        {
            _layer = "";
        }
    }

    // As it is written in the file.
    private bool Set(CellGridInfo? grid)
    {
        return board.Do(new SetFlow(Grid: grid == null ? JsonSerializer.SerializeToElement(false) : JsonSerializer.SerializeToElement(new
        {
            size = new[] { grid.East, grid.Up, grid.South }, at = new[] { grid.At.X, grid.At.Y, grid.At.Z }, cell = grid.CellSize, edge = grid.Wraps ? "wrap" : "empty",
            layers = grid.Layers.ToDictionary(layer => layer.Name, layer => Types[(int)layer.Type])
        })));
    }
}
