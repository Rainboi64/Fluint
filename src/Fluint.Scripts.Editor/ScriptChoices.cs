//
// ScriptChoices.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Properties;
using Fluint.Layer.Scripts;
using Fluint.Layer.UI.Nodes;

namespace Fluint.Scripts.Editor;

/// <summary>Everything that can be added to a script, and for a wire that is held only what it fits to.</summary>
internal sealed class ScriptChoices(ILocalizationManager? texts, IScriptRunner runner, LevelWorkspace workspace, IItemProperties? properties)
{
    private static readonly string Picture = ScriptOperations.All.First(operation => operation.Operation == ScriptOperation.Image).Name;

    public IReadOnlyList<ScriptChoice> Of(ScriptDrawing drawing, string function, IReadOnlyList<ScriptBoxInfo> boxes, NodeEnd? pulled)
    {
        // A script is a material or something that happens, never both.
        var isSurface = ScriptSurfaces.IsSurface(drawing.Script);
        var hasEvents = drawing.Script.Boxes.Any(box => boxes.Any(info => info.IsEvent && info.Name == box.Kind));
        var all = Variables(drawing.Script).Concat(Functions(drawing, function, boxes)).Concat(boxes.Where(box => !IsFunction(box) && box.Name != ScriptKinds.Item && (function.Length == 0 || (!box.IsEvent && !IsEnd(box))) && !(isSurface && box.IsEvent) && !(hasEvents && IsEnd(box))).Select(Named));
        all = all.Concat(Properties(isSurface ? null : PointedItems.OwnerOf(workspace, drawing.Path), true));
        if (pulled is not { } end)
        {
            return [.. all.Select(one => Choice(one, ""))];
        }

        if (end.Pin.StartsWith('@'))
        {
            return end.IsOutput ? [.. all.Where(one => !one.Info.IsEvent && !one.Info.OnlyCalculates && one.Info.Name != ScriptKinds.Point).Select(one => Choice(one, ""))]
                : [.. all.Where(one => one.Info.Then.Count > 0).Select(one => Choice(one, one.Info.Then[0]))];
        }

        if (ScriptEdits.Find(drawing.Script, function, end.Box) is not { } box || drawing.Reading.PinsOf(box) is not { } pins)
        {
            return [];
        }

        var type = end.IsOutput ? pins.Outputs.FirstOrDefault(pin => pin.Name == end.Pin)?.Type : pins.Inputs.FirstOrDefault(pin => pin.Name == end.Pin)?.Type;
        if (type == null)
        {
            return [];
        }

        // Pulled out of something that is pointed at, what it has comes first: that is why somebody pulls there.
        if (end.IsOutput && type == ScriptTypes.Block.Name)
        {
            var item = box.Kind == "own-block" ? PointedItems.OwnerOf(workspace, drawing.Path) : PointedItems.Of(workspace, box);
            all = Properties(item, false).Concat(all.Where(one => ScriptKinds.PropertyOf(one.Info.Name) == null));
        }

        var found = all.Select(one => (one, Pin: end.IsOutput ? InputFor(one.Info, type) : OutputFor(one.Info, type))).Where(pair => pair.Pin != null).Select(pair => Choice(pair.one, pair.Pin!)).ToList();
        if (end.IsOutput)
        {
            var wrong = Refused(drawing, box, end.Pin, found.Where(choice => boxes.Any(info => info.Name == choice.Kind && info.Inputs.Any(input => input.Name == choice.Pin && input.Type is ScriptInput.Any or ScriptInput.ListOfAny))).ToList());
            found.RemoveAll(choice => wrong.Contains(choice.Kind));
        }

        return found;
    }

    /// <summary>Those that take anything, but not this. Only the check knows it: it is asked about all of them at once, on a copy of the script that has them.</summary>
    private HashSet<string> Refused(ScriptDrawing drawing, ScriptBox box, string output, List<ScriptChoice> open)
    {
        var several = drawing.Reading.PinsOf(box)!.Outputs.Count > 1;
        var added = open.Select((choice, i) => new ScriptBox(ScriptNames.Free(drawing.Script, box.In, $"try-{i}"), box.In, choice.Kind, PropertyMap.Empty, [new ScriptWire(choice.Pin, box.Name, several ? output : "")], [], Vector2.Zero)).ToList();
        var reading = runner.Read(drawing.Path, drawing.Script with { Boxes = drawing.Script.Boxes.AddRange(added) });
        return [.. added.Where(one => reading.PinsOf(one) is { } pins && pins.Inputs.First(input => input.Name == one.From[0].Input).Type is ScriptInput.Any or ScriptInput.ListOfAny).Select(one => one.Kind)];
    }

    private static string? InputFor(ScriptBoxInfo info, string type)
    {
        var from = ScriptTypes.Find(type);
        return info.Inputs.Where(input => input.Choices == null && input.Type != ScriptInput.CellVariable && Fits(from, input.Type))
            .OrderBy(input => input.Type != type).ThenBy(input => !input.IsNeeded).FirstOrDefault()?.Name;
    }

    private static string? OutputFor(ScriptBoxInfo info, string type)
    {
        var to = ScriptTypes.Find(type);
        return info.Outputs.Where(output => to == null || output.Type == ScriptInput.Any || (ScriptTypes.Find(output.Type) is { } from && ScriptTypes.Fits(from, to)))
            .OrderBy(output => output.Type != type).FirstOrDefault()?.Name;
    }

    private static bool Fits(ScriptType? from, string to)
    {
        return from == null || to == ScriptInput.Any || (to == ScriptInput.ListOfAny ? from.Item != null : ScriptTypes.Find(to) is { } type && ScriptTypes.Fits(from, type));
    }

    private static ScriptChoice Choice(Found one, string pin)
    {
        return new ScriptChoice(one.Info.Name, one.Title, one.Group, one.Info.About, pin, one.Info.Words) { Problem = one.Problem };
    }

    private Found Named(ScriptBoxInfo box)
    {
        var group = IsEnd(box) || box.Name == Picture ? ScriptWords.Fetch(texts, "group.surface", "What it looks like")
            : box.IsEvent ? ScriptWords.Fetch(texts, "group.events", "When it happens")
            : box.Then.Count > 1 ? ScriptWords.Fetch(texts, "group.order", "Which way it goes")
            : !box.OnlyCalculates ? ScriptWords.Fetch(texts, "group.acts", "Do something")
            : box.NeedsDotNet ? ScriptWords.Fetch(texts, "group.finds", "Find something out") : ScriptWords.Fetch(texts, "group.maths", "Work something out");
        return new Found(box, ScriptWords.TitleOf(texts, box.Name, box.Title), group);
    }

    /// <summary>Get and set for each property.</summary>
    /// <param name="item">Whose. Null when nobody knows what it will be, and then it can have all that there are.</param>
    /// <param name="onlyKnown">Whether to give nothing in that case.</param>
    private IEnumerable<Found> Properties(LevelItem? item, bool onlyKnown)
    {
        if (properties == null || (item == null && onlyKnown))
        {
            yield break;
        }

        foreach (var property in item == null ? properties.All : properties.Of(item))
        {
            var info = item == null ? property.Value : property.Of(item);
            var group = property.Part.Length > 0 ? ScriptWords.Fetch(texts, $"part.{property.Part}", property.Part) : item?.Name is { Length: > 0 } name ? name : ScriptWords.Fetch(texts, "group.properties", "Properties");
            var whose = new ScriptInput("item", ScriptTypes.Block.Name, "");
            var about = string.IsNullOrEmpty(info.Unit) ? info.Description : $"{info.Description} ({info.Unit})";
            yield return new Found(new ScriptBoxInfo(ScriptKinds.GetProperty + property.Name, about, [whose], [new ScriptPin("value", property.Type.Name)], [], true, false),
                ScriptWords.Fetch(texts, "title.get", "Get {0}", ScriptWords.PropertyOf(texts, property.Name, true)), group);
            yield return new Found(new ScriptBoxInfo(ScriptKinds.SetProperty + property.Name, about, [whose, new ScriptInput("to", property.Type.Name, info.Description) { IsNeeded = true }], [], [""], false, false),
                ScriptWords.TitleOf(texts, ScriptKinds.SetProperty + property.Name), group) { Problem = property.WhyFixed };
        }
    }

    private IEnumerable<Found> Variables(ScriptDocument script)
    {
        var group = ScriptWords.Fetch(texts, "group.variables", "Variables");
        foreach (var variable in script.Variables)
        {
            ScriptInput[] cell = variable.Per == ScriptPer.Cell ? [new ScriptInput("cell", ScriptTypes.Cell.Name, "")] : [];
            yield return Make(ScriptKinds.Get, cell, [new ScriptPin("value", variable.Type)], []);
            yield return Make(ScriptKinds.Set, [new ScriptInput("to", variable.Type, "") { IsNeeded = true }, .. cell], [], [""]);
            if (ScriptTypes.Find(variable.Type)?.IsNumber == true)
            {
                yield return Make(ScriptKinds.Increase, [new ScriptInput("by", variable.Type, ""), .. cell], [], [""]);
            }

            Found Make(string kind, ScriptInput[] inputs, ScriptPin[] outputs, string[] then)
            {
                var title = kind == ScriptKinds.Get ? ScriptWords.Fetch(texts, "title.get", "Get {0}", variable.Name) : ScriptWords.TitleOf(texts, kind + variable.Name);
                return new Found(new ScriptBoxInfo(kind + variable.Name, variable.About, inputs, outputs, then, then.Length == 0, false), title, group);
            }
        }
    }

    private IEnumerable<Found> Functions(ScriptDrawing drawing, string function, IReadOnlyList<ScriptBoxInfo> boxes)
    {
        var group = ScriptWords.Fetch(texts, "group.functions", "Functions");
        foreach (var one in drawing.Script.Functions)
        {
            // Those of this script are taken from it and not from the list, which has what was saved.
            var acts = drawing.Script.Boxes.Any(box => box.In == one.Name && box is { Kind: ScriptKinds.Function, Then.Length: > 0 });
            yield return new Found(new ScriptBoxInfo(ScriptKinds.Call + one.Name, one.About, [.. one.Takes.Select(pin => new ScriptInput(pin.Name, pin.Type, pin.About) { IsNeeded = pin.Default == null })], one.Gives, acts ? [""] : [], !acts, false),
                one.Name, group);
        }

        if (function.Length > 0 && drawing.Script.Functions.FirstOrDefault(known => known.Name == function) is { Gives.Length: > 0 } inside)
        {
            yield return new Found(new ScriptBoxInfo(ScriptKinds.Return, ScriptWords.Fetch(texts, "return.about", "What the function gives."), [.. inside.Gives.Select(pin => new ScriptInput(pin.Name, pin.Type, pin.About) { IsNeeded = true })], [], [],
                !drawing.Script.Boxes.Any(box => box.In == function && box is { Kind: ScriptKinds.Function, Then.Length: > 0 }), false), ScriptWords.TitleOf(texts, ScriptKinds.Return), group);
        }

        foreach (var box in boxes)
        {
            if (ScriptFiles.IsFunctionElsewhere(box.Name, out var path, out var name) && !string.Equals(path, drawing.Path, StringComparison.OrdinalIgnoreCase))
            {
                yield return new Found(box, name, path);
            }
        }
    }

    /// <summary>Where a surface begins and ends. Both are only in the script itself.</summary>
    private static bool IsEnd(ScriptBoxInfo box)
    {
        return box.Name is ScriptKinds.Point or ScriptKinds.Surface;
    }

    /// <summary>A function of a script, or a file that cannot be read and so has none.</summary>
    private static bool IsFunction(ScriptBoxInfo box)
    {
        return box.Name.Contains(ScriptFiles.Extension, StringComparison.OrdinalIgnoreCase);
    }

    private sealed record Found(ScriptBoxInfo Info, string Title, string Group)
    {
        /// <summary>Why it cannot be added, or null.</summary>
        public string? Problem
        {
            get;
            init;
        }
    }
}
