//
// Parts.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Localization;
using Fluint.Layer.Scripts;
using Fluint.Layer.UI.Panels;

namespace Fluint.Scripts.Panel;

/// <summary>The short list of what a script has besides its boxes: variables and functions. What is chosen there is shown in the Details.</summary>
internal sealed class Parts(Board board, ILocalizationManager? texts)
{
    public void Draw(IPanelUi ui)
    {
        if (board.Drawing is not { } drawing)
        {
            return;
        }

        ui.Heading(texts.Text("variables", "Variables"));
        foreach (var variable in drawing.Script.Variables)
        {
            var pick = new ScriptPick(variable.Name);
            var type = ScriptTypes.Find(variable.Type);
            var action = ui.Row($"variable.{variable.Name}", variable.Name, selected: board.View.Picked == pick, hint: $"{ScriptWords.TypeOf(texts, variable.Type)}\n{variable.About}".TrimEnd(),
                look: new RowLook { Note = NoteOf(variable), Swatch = type == null ? null : uint.Parse(type.Color.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture) });
            ui.Offer(new PanelDrag(Hand.Variable, variable.Name, variable.Name));
            if (action != RowAction.None)
            {
                board.Pick(pick);
            }
        }

        using (ui.Disabled(drawing.Damage != null))
        {
            if (ui.Link("add_variable", texts.Text("variable.add", "+ Variable")))
            {
                var name = ScriptNames.Free(texts.Text("variable.new", "Number"), taken => drawing.Script.Variables.Any(known => known.Name == taken));
                if (board.Do(new AddScriptVariable(name, ScriptTypes.Number.Name)))
                {
                    board.Pick(new ScriptPick(name));
                }
            }
        }

        ui.Heading(texts.Text("functions", "Functions"));
        foreach (var function in drawing.Script.Functions)
        {
            var pick = new ScriptPick(function.Name, true);
            var action = ui.Row($"function.{function.Name}", function.Name, selected: board.View.Picked == pick, hint: function.About.Length > 0 ? function.About : null,
                look: new RowLook(Icons.Function) { Note = board.Function == function.Name ? texts.Text("function.open", "open") : null });
            ui.Offer(new PanelDrag(Hand.Function, function.Name, function.Name));
            if (action == RowAction.Activate)
            {
                board.GoInto(ScriptKinds.Call + function.Name);
                return;
            }

            if (action != RowAction.None)
            {
                board.Pick(pick);
            }
        }

        using (ui.Disabled(drawing.Damage != null))
        {
            if (ui.Link("add_function", texts.Text("function.add", "+ Function")))
            {
                var name = ScriptNames.Free(texts.Text("function.new", "Function"), taken => drawing.Script.Functions.Any(known => known.Name == taken));
                if (board.Do(new AddScriptFunction(name)))
                {
                    board.Pick(new ScriptPick(name, true));
                }
            }
        }
    }

    private string NoteOf(ScriptVariable variable)
    {
        if (variable.IsShared)
        {
            return variable.Per == ScriptPer.Cell ? texts.Text("shared.cell", "level, each cell") : texts.Text("shared.one", "level");
        }

        return variable.Per switch
        {
            ScriptPer.Cell => texts.Text("per.cell", "each cell"),
            ScriptPer.Run => texts.Text("per.run", "each run"),
            _ => variable.Default is { } json ? PanelValues.TextOf(ScriptFields.Shown(variable.Type, json)!) : ""
        };
    }
}
