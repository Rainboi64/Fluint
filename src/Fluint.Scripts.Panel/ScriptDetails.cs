//
// ScriptDetails.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Fluint.Layer.Levels;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Nodes;
using Fluint.Layer.UI.Panels;
using Fluint.Layer.Values;

namespace Fluint.Scripts.Panel;

/// <summary>Shows in the Details what is selected in the script panel: a box, a wire, a comment, a variable, a function, or the script itself.</summary>
public sealed class ScriptDetails : ISelectionDetails
{
    private readonly Board _board;
    private readonly Hand _hand;
    private readonly Items _items;
    private readonly Offers _offers;
    private readonly ILocalizationManager? _texts;

    public ScriptDetails(LevelWorkspace workspace, IScriptEditor editor, ILocalizationManager? texts = null)
    {
        _texts = texts;
        _board = new Board(workspace, editor);
        _offers = new Offers(_board, texts);
        _items = new Items(_board, texts);
        _hand = new Hand(_board, _offers, _items, texts);
    }

    public string Source => Board.Source;

    public bool HasSomething => _board.View.Place != null;

    public void Draw(IPanelUi ui)
    {
        ArgumentNullException.ThrowIfNull(ui);
        _board.Update();
        if (_board.Drawing is not { } drawing)
        {
            return;
        }

        using (ui.Disabled(drawing.Damage != null))
        {
            var script = drawing.Script;
            if (_board.View.Picked is { } pick)
            {
                if (pick.IsFunction)
                {
                    DrawFunction(ui, script.Functions.First(function => function.Name == pick.Name));
                }
                else
                {
                    DrawVariable(ui, script, script.Variables.First(variable => variable.Name == pick.Name));
                }
            }
            else if (_board.Seen.Wire is { } wire)
            {
                DrawWire(ui, drawing, wire);
            }
            else if (_board.Chosen is { } box)
            {
                DrawBox(ui, drawing, box);
            }
            else if (_board.Seen.Selected.Count == 1 && Board.NoteIn(_board.Seen.Selected.First()) is { } id && _board.NoteOf(id) is { } note)
            {
                DrawNote(ui, note);
            }
            else if (_board.Seen.Selected.Count > 0)
            {
                DrawSeveral(ui);
            }
            else if (_board.Function.Length > 0 && script.Functions.FirstOrDefault(function => function.Name == _board.Function) is { } function)
            {
                DrawFunction(ui, function);
            }
            else
            {
                DrawScript(ui, drawing);
            }
        }

        if (_board.Message is { } message)
        {
            ui.Text(message.Text, message.IsProblem ? ThemeColor.Problem : ThemeColor.Muted);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Boxes, wires and comments
    // ---------------------------------------------------------------------------------------------------------

    private void DrawBox(IPanelUi ui, ScriptDrawing drawing, ScriptBox box)
    {
        if (box.Kind == ScriptKinds.Item)
        {
            _items.DrawDetails(ui, drawing, box);
            return;
        }

        var pins = drawing.Reading.PinsOf(box);
        ui.Heading(ScriptWords.TitleOf(_texts, box.Kind, pins?.Title), true);
        var about = pins is { About.Length: > 0 } ? pins.About : ScriptWords.AboutOf(_texts, drawing.Script, box.Kind);
        if (about.Length > 0)
        {
            ui.Text(about, ThemeColor.Muted);
        }

        var label = ScriptReading.LabelOf(box.In, box.Name);
        foreach (var problem in drawing.Problems.Where(problem => problem.Box == label))
        {
            ui.Text($"{problem.Message} {problem.Hint}".TrimEnd(), problem.IsError ? ThemeColor.Problem : ThemeColor.Warning);
        }

        // Every field belongs to this box, so that half a word typed for one cannot end up in the next.
        var name = box.Name;
        if (ui.TextField($"name.{label}", ref name, Text("name", "Name")) && name.Trim() != box.Name && _board.Do(new RenameScriptBox(box.Name, name.Trim(), box.In)))
        {
            _board.Seen.Select(name.Trim());
            return;
        }

        foreach (var input in pins?.Inputs ?? [])
        {
            DrawInput(ui, drawing, box, label, input);
        }

        if (box.Kind.StartsWith(ScriptKinds.Call, StringComparison.Ordinal) || ScriptFiles.IsFunctionElsewhere(box.Kind, out _, out _))
        {
            if (ui.Button("open", Text("open", "Go inside"), hint: "Tab"))
            {
                _board.GoInto(box.Kind);
            }
        }
    }

    private void DrawInput(IPanelUi ui, ScriptDrawing drawing, ScriptBox box, string label, ScriptInput input)
    {
        var title = ValueInfo.InWords(ScriptWords.PinOf(_texts, input.Name));
        if (box.From.FirstOrDefault(wire => wire.Input == input.Name) is { } wire)
        {
            var source = _board.BoxOf(wire.Box);
            var from = source == null ? wire.Box : ScriptWords.TitleOf(_texts, source.Kind, drawing.Reading.PinsOf(source)?.Title);
            using (ui.Line())
            {
                ui.Text(title, ThemeColor.Muted);
                if (ui.Link($"from.{label}.{input.Name}", wire.Output.Length > 0 ? $"{from}: {ScriptWords.PinOf(_texts, wire.Output)}" : from, hint: Text("from.hint", "Where the wire comes from.")))
                {
                    _board.Select(wire.Box);
                }
            }

            return;
        }

        if (ScriptFields.Of(input, title, drawing.Script.Variables) is not { } info)
        {
            return; // Only a wire can lead there, and the drawing shows whether one does.
        }

        var json = ScriptFields.Shown(input.Type, box.Set[input.Name]);
        if (ui.Value($"set.{label}.{input.Name}", info, ref json))
        {
            _hand.Type(box.Name, input.Name, json ?? "\"\"", ui.IsContinuing);
        }
    }

    private void DrawWire(IPanelUi ui, ScriptDrawing drawing, NodeWire wire)
    {
        var graph = _board.Editor.Graph(drawing, _board.Function);
        var (from, to) = (graph.Boxes.FirstOrDefault(box => box.Id == wire.From.Box), graph.Boxes.FirstOrDefault(box => box.Id == wire.To.Box));
        var isOrder = wire.From.Pin.StartsWith('@');
        ui.Heading(isOrder ? Text("wire.order", "What comes next") : Text("wire.value", "A value"), true);
        if (from != null && ui.Link("wire.from", NameOf(from, from.Outputs.FirstOrDefault(pin => pin.Id == wire.From.Pin)), hint: Text("from.hint", "Where the wire comes from.")))
        {
            _board.Select(from.Id);
        }

        if (to != null && ui.Link("wire.to", NameOf(to, to.Inputs.FirstOrDefault(pin => pin.Id == wire.To.Pin)), hint: Text("to.hint", "Where the wire leads.")))
        {
            _board.Select(to.Id);
        }

        if (!isOrder && _board.BoxOf(wire.From.Box) is { } source && drawing.Reading.PinsOf(source)?.Outputs.FirstOrDefault(pin => pin.Name == wire.From.Pin) is { } output)
        {
            ui.Text(ScriptWords.TypeOf(_texts, output.Type), ThemeColor.Muted);
        }

        if (ui.Button("wire.cut", Text("cut_wire", "Take the wire away")))
        {
            _board.Do(Hand.Cut(wire, _board.Function));
        }

        static string NameOf(NodeBox box, NodePin? pin)
        {
            return pin is { Label.Length: > 0 } ? $"{box.Title}: {pin.Label}" : box.Title;
        }
    }

    private void DrawNote(IPanelUi ui, ScriptNote note)
    {
        ui.Heading(Text("comment", "Comment"), true);
        var text = note.Text;
        if (ui.TextField($"comment.{note.In}/{note.Name}", ref text, Text("comment.text", "Text")))
        {
            _board.Do(new SetScriptNote(note.Name, text.Trim(), In: note.In));
        }
    }

    private void DrawSeveral(IPanelUi ui)
    {
        ui.Heading(Text("several", "{0} boxes", _board.Seen.Selected.Count), true);
        if (ui.Button("gather", Text("gather", "Make a function of it")))
        {
            _offers.Gather();
        }

        if (ui.Button("delete", Text("delete", "Delete")))
        {
            _offers.Delete();
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Variables and functions
    // ---------------------------------------------------------------------------------------------------------

    private void DrawVariable(IPanelUi ui, ScriptDocument script, ScriptVariable variable)
    {
        ui.Heading(variable.Name, true, Text("variable", "Variable"));
        var name = variable.Name;
        if (ui.TextField($"variable.name.{variable.Name}", ref name, Text("name", "Name")) && name.Trim() != variable.Name && _board.Do(new RenameScriptVariable(variable.Name, name.Trim())))
        {
            _board.Pick(new ScriptPick(name.Trim()));
            return;
        }

        var type = variable.Type;
        if (DrawType(ui, $"variable.type.{variable.Name}", ref type))
        {
            _board.Do(new SetScriptVariable(variable.Name, type));
        }

        string[] whose = [Text("per.script.long", "The script"), Text("per.cell.long", "Every cell"), Text("per.run.long", "Every run of an event")];
        ScriptPer[] pers = [ScriptPer.Script, ScriptPer.Cell, ScriptPer.Run];
        var per = whose[Array.IndexOf(pers, variable.Per)];
        if (ui.Choice($"variable.per.{variable.Name}", ref per, whose, Text("per", "Belongs to"), hint: Text("per.hint", "The script has one, or every cell of the grid has its own, or it is new each time something happens.")))
        {
            _board.Do(new SetScriptVariable(variable.Name, Per: pers[Array.IndexOf(whose, per)]));
        }

        if (variable.IsShared || (variable.Per != ScriptPer.Run && ScriptTypes.Find(variable.Type) is { CanBeTyped: true }))
        {
            var isShared = variable.IsShared;
            if (ui.Checkbox($"variable.shared.{variable.Name}", ref isShared, Text("shared", "Shared in the level"),
                    Text("shared.hint", "All scripts of the level that share a variable of this name have the same one. Details of the level says which they are, when nothing is selected.")))
            {
                _board.Do(new SetScriptVariable(variable.Name, Shared: isShared));
            }
        }

        if (ScriptFields.Of(variable.Type, "default", Text("default", "Starts with"), "", variable.Default) is { } info)
        {
            var known = ScriptTypes.Find(variable.Type);
            var json = ScriptFields.Shown(variable.Type, variable.Default) ?? (known == ScriptTypes.Truth ? "false" : known is { IsNumber: true } ? "0" : null);
            if (ui.Value($"variable.default.{variable.Name}", info with { Min = variable.Min, Max = variable.Max }, ref json) && json != null)
            {
                _board.Drag($"default/{variable.Name}", PanelValues.TextOf(json).Length == 0 && known != ScriptTypes.Text ? new SetScriptVariable(variable.Name, Unset: ["default"])
                    : new SetScriptVariable(variable.Name, Default: Element(ScriptFields.Read(variable.Type, json))), ui.IsContinuing);
            }

            if (variable is { Per: ScriptPer.Script, IsShared: false })
            {
                var isSetting = variable.IsSetting;
                if (ui.Checkbox($"variable.setting.{variable.Name}", ref isSetting, Text("setting", "A setting"), Text("setting.hint", "It can be set for every object that the script is on, without opening the script.")))
                {
                    _board.Do(new SetScriptVariable(variable.Name, Setting: isSetting));
                }
            }

            if (known is { IsNumber: true })
            {
                DrawLimit(ui, variable, "min", Text("min", "At least"), variable.Min);
                DrawLimit(ui, variable, "max", Text("max", "At most"), variable.Max);
            }
        }

        var about = variable.About;
        if (ui.TextField($"variable.about.{variable.Name}", ref about, Text("about", "What it is for")))
        {
            _board.Do(new SetScriptVariable(variable.Name, About: about.Trim()));
        }

        var uses = script.Boxes.Count(box => ScriptKinds.VariableOf(box.Kind) == variable.Name || box.Set.Any(set => set.Value == JsonSerializer.Serialize(variable.Name)));
        ui.Text(uses == 0 ? Text("uses.none", "No box uses it.") : Text("uses", "Used in {0} places.", uses), ThemeColor.Muted);
        if (ui.Button("variable.remove", Text("delete", "Delete"), hint: uses > 0 ? Text("remove.used", "The boxes that use it stay, and say that it is gone.") : null))
        {
            _board.Do(new RemoveScriptVariable(variable.Name));
        }
    }

    private void DrawLimit(IPanelUi ui, ScriptVariable variable, string which, string title, double? limit)
    {
        var text = limit?.ToString(CultureInfo.InvariantCulture) ?? "";
        if (!ui.TextField($"variable.{which}.{variable.Name}", ref text, title, Text("limit.none", "Any")))
        {
            return;
        }

        if (text.Trim().Length == 0)
        {
            _board.Do(new SetScriptVariable(variable.Name, Unset: [which]));
        }
        else if (double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number))
        {
            _board.Do(which == "min" ? new SetScriptVariable(variable.Name, Min: number) : new SetScriptVariable(variable.Name, Max: number));
        }
        else
        {
            _board.Say(Text("no_number", "\"{0}\" is no number.", text), true);
        }
    }

    private void DrawFunction(IPanelUi ui, ScriptFunction function)
    {
        ui.Heading(function.Name, true, Text("function", "Function"));
        var name = function.Name;
        if (ui.TextField($"function.name.{function.Name}", ref name, Text("name", "Name")) && name.Trim() != function.Name)
        {
            Rename(function, name.Trim());
            return;
        }

        var about = function.About;
        if (ui.TextField($"function.about.{function.Name}", ref about, Text("about", "What it is for")))
        {
            _board.Do(new SetScriptFunction(function.Name, About: about.Trim()));
        }

        DrawPins(ui, function, function.Takes, "takes", Text("takes", "It takes"));
        DrawPins(ui, function, function.Gives, "gives", Text("gives", "It gives"));
        if (_board.Function != function.Name && ui.Button("function.open", Text("open", "Go inside")))
        {
            _board.GoInto(ScriptKinds.Call + function.Name);
        }

        if (ui.Button("function.remove", Text("delete", "Delete"), hint: Text("remove.function", "With all that is in it.")))
        {
            _board.Do(new RemoveScriptFunction(function.Name));
        }
    }

    private void Rename(ScriptFunction function, string to)
    {
        var (path, wasInside) = (_board.Drawing!.Path, _board.Function == function.Name);
        if (!_board.Do(new RenameScriptFunction(function.Name, to)))
        {
            return;
        }

        // The place that was open has another name now.
        var trail = _board.View.Trail;
        if (wasInside)
        {
            trail.Add(new ScriptPlace(path, to));
            _board.View.Views[trail[^1]] = _board.View.Of(new ScriptPlace(path, function.Name));
            _board.Update();
        }

        if (!wasInside)
        {
            _board.Pick(new ScriptPick(to, true));
        }
    }

    private void DrawPins(IPanelUi ui, ScriptFunction function, ImmutableArray<ScriptPin> pins, string which, string title)
    {
        ui.Heading(title);
        for (var i = 0; i < pins.Length; i++)
        {
            var pin = pins[i];
            var id = $"{which}.{function.Name}.{pin.Name}";
            var (name, type) = (pin.Name, pin.Type);
            using (ui.Columns(5, 4, 1.6f))
            {
                if (ui.TextField($"{id}.name", ref name, "") && name.Trim() != pin.Name)
                {
                    _board.Do(new RenameScriptPin(function.Name, pin.Name, name.Trim()));
                    return;
                }

                if (DrawType(ui, $"{id}.type", ref type, ""))
                {
                    Set(pins.SetItem(i, pin with { Type = type, Default = null }));
                    return;
                }

                if (ui.Button($"{id}.remove", "×", hint: Text("delete", "Delete")))
                {
                    Set(pins.RemoveAt(i));
                    return;
                }
            }
        }

        if (ui.Link($"{which}.add", Text("pin.add", "+ One more")))
        {
            var all = function.Takes.Concat(function.Gives).Select(pin => pin.Name).ToHashSet(StringComparer.Ordinal);
            Set(pins.Add(new ScriptPin(ScriptNames.Free(Text("pin.new", "Number"), all.Contains), ScriptTypes.Number.Name)));
        }

        return;

        void Set(ImmutableArray<ScriptPin> next)
        {
            ScriptPinChange[] changed = [.. next.Select(pin => new ScriptPinChange(pin.Name, pin.Type, pin.Default is { } json ? Element(json) : null, pin.About))];
            _board.Do(which == "takes" ? new SetScriptFunction(function.Name, changed) : new SetScriptFunction(function.Name, Gives: changed));
        }
    }

    private bool DrawType(IPanelUi ui, string id, ref string type, string? label = null)
    {
        var all = ScriptTypes.All.Select(known => known.Name).ToList();
        if (!all.Contains(type))
        {
            all.Add(type); // A list of something.
        }

        List<string> shown = [.. all.Select(one => ScriptWords.TypeOf(_texts, one))];
        var chosen = ScriptWords.TypeOf(_texts, type);
        if (!ui.Choice(id, ref chosen, shown, label ?? Text("type", "Type")))
        {
            return false;
        }

        type = all[shown.IndexOf(chosen)];
        return true;
    }

    // ---------------------------------------------------------------------------------------------------------
    // The script itself
    // ---------------------------------------------------------------------------------------------------------

    private void DrawScript(IPanelUi ui, ScriptDrawing drawing)
    {
        var script = drawing.Script;
        ui.Heading(ScriptFiles.TitleOf(drawing.Path), true, Text("title", "Script"));
        var about = script.About;
        if (ui.TextField($"about.{drawing.Path}", ref about, Text("about.script", "What it does")))
        {
            _board.Do(new SetScript(about.Trim()));
        }

        if (ScriptSurfaces.IsSurface(script))
        {
            ui.Text(Text("surface.about", "This script is a material. What you change here shows at once wherever it is used."), ThemeColor.Muted);
            return; // It has no beat and no cells.
        }

        var beat = script.Beat;
        if (ui.Number($"beat.{drawing.Path}", ref beat, 0.000001, 1e6, Text("beat", "Beat"), Text("beat.hint", "The time between two beats."), 0.01, "s"))
        {
            _board.Drag("beat", new SetScript(Beat: Math.Round(beat, 6)), ui.IsContinuing);
        }

        ui.Heading(Text("grid", "Grid"));
        var hasGrid = script.HasGrid;
        if (ui.Checkbox($"grid.{drawing.Path}", ref hasGrid, Text("grid.has", "Has a grid"), Text("grid.hint", "Cells in the level, each with its own variables.")))
        {
            SetGrid(hasGrid ? FirstGrid : null, "");
            return;
        }

        if (!hasGrid)
        {
            return;
        }

        var called = script.GridName;
        if (ui.TextField($"grid.name.{drawing.Path}", ref called, Text("grid.name", "Name in the level"), Text("grid.name.none", "Only this script")) && called.Trim() != script.GridName)
        {
            SetGrid(called.Trim().Length == 0 ? script.Grid ?? FirstGrid : script.Grid, called.Trim());
            return;
        }

        if (script.GridName.Length > 0)
        {
            var brings = script.Grid != null;
            if (ui.Checkbox($"grid.brings.{drawing.Path}", ref brings, Text("grid.brings", "Brings it along"), Text("grid.brings.hint", "When the level has no grid of this name yet, this script makes it. Otherwise the one of the level is used.")))
            {
                SetGrid(brings ? FirstGrid : null, script.GridName);
                return;
            }
        }

        if (script.Grid is not { } grid)
        {
            return;
        }

        var size = new Vector3(grid.East, grid.Up, grid.South);
        if (ui.Vector($"grid.size.{drawing.Path}", ref size, Text("grid.size", "Cells"), 1, 1))
        {
            SetGrid(grid with { East = (int)MathF.Round(size.X), Up = (int)MathF.Round(size.Y), South = (int)MathF.Round(size.Z) }, script.GridName, ui.IsContinuing);
        }

        var at = grid.At;
        if (ui.Vector($"grid.at.{drawing.Path}", ref at, Text("grid.at", "From"), unit: "m"))
        {
            SetGrid(grid with { At = at }, script.GridName, ui.IsContinuing);
        }

        var cell = grid.CellSize;
        if (ui.Number($"grid.cell.{drawing.Path}", ref cell, 0.001f, 1000, Text("grid.cell", "Size of a cell"), null, 0.05f, "m"))
        {
            SetGrid(grid with { CellSize = cell }, script.GridName, ui.IsContinuing);
        }

        var wraps = grid.Wraps;
        if (ui.Checkbox($"grid.wraps.{drawing.Path}", ref wraps, Text("grid.wraps", "Goes around"), Text("grid.wraps.hint", "What leaves on one side comes back on the other.")))
        {
            SetGrid(grid with { Wraps = wraps }, script.GridName);
        }
    }

    private static CellGridInfo FirstGrid => new(32, 1, 32, new Vector3(-16, 0, -16), 1, false, []);

    /// <param name="grid">Null for one that somebody else brings, or without a name, for none.</param>
    /// <param name="name">Empty for a grid that only this script has.</param>
    /// <param name="isContinuing">Whether the mouse is still dragging it.</param>
    private void SetGrid(CellGridInfo? grid, string name, bool isContinuing = false)
    {
        Dictionary<string, object> parts = [];
        if (name.Length > 0)
        {
            parts["name"] = name;
        }

        if (grid != null)
        {
            (parts["size"], parts["at"]) = (new[] { grid.East, grid.Up, grid.South }, new[] { grid.At.X, grid.At.Y, grid.At.Z });
            (parts["cell"], parts["edge"]) = (grid.CellSize, grid.Wraps ? "wrap" : "empty");
        }

        _board.Drag("grid", new SetScript(Grid: Element(parts.Count == 0 ? "false" : JsonSerializer.Serialize(parts))), isContinuing);
    }

    private static JsonElement Element(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private string Text(string name, string english, params object[] parts)
    {
        return _texts.Text(name, english, parts);
    }
}
