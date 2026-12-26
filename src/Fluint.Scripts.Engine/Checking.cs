//
// Checking.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Fluint.Layer.Ecs;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Machines;
using Fluint.Layer.Playing;
using Fluint.Layer.Properties;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Engine;

/// <summary>One check of one script. It goes on after a mistake, so that all of them are said at once.</summary>
/// <remarks>
///     In three steps. First every box is looked at by itself: what it is, which wires and values it has, and which types follow.
///     Then the boxes that belong together are gathered, from every event and every function. At the end it follows every event
///     through the functions it calls, because what may be done there depends on what it runs for.
/// </remarks>
internal sealed class Checking(Dictionary<string, BoxMethod> methods, string path, ScriptDocument script, Func<string, ScriptDocument> load, RunLimits limits, IItemProperties? properties)
{
    private readonly List<CheckedItem> _items = [];
    private readonly SortedSet<string> _properties = new(StringComparer.Ordinal);
    private readonly List<BuiltFunction> _functions = [];
    private readonly List<ScriptProblem> _problems = [];
    private readonly HashSet<(string, string)> _said = [];
    private readonly Dictionary<string, Unit?> _units = new(StringComparer.Ordinal);
    private readonly List<CheckedVariable> _variables = [];
    private string? _needsObject;
    private int _boxes;

    public CheckedScript? Run(out IReadOnlyList<ScriptProblem> problems)
    {
        problems = _problems;
        var isSurface = ScriptSurfaces.IsSurface(script);
        var unit = new Unit(path, isSurface ? WithPoint(script) : script, "");
        _units.Add(path, unit);
        AddVariables(unit, true, isSurface);
        Look(unit);
        foreach (var function in script.Functions)
        {
            FunctionOf(unit, function.Name);
        }

        var surface = isSurface ? FunctionOf(unit, ScriptSurfaces.Function) : -1;

        var events = new List<CheckedEvent>();
        foreach (var box in unit.In("").Values.Where(box => box.Method?.Event != null))
        {
            if (Gather(box) is { } body)
            {
                events.Add(ToEvent(box, body));
            }
        }

        BuildFunctions();
        SayWhatNeverRuns(unit);
        if (isSurface && events.Count > 0)
        {
            Say(events[0].Name, "A script is either a material or something that happens, and this one has a surface.", "Take the events or the surface into a script of its own.");
        }

        if (events.Count == 0 && script.Functions.Length == 0 && !isSurface)
        {
            Say("", "Nothing starts it.", "It needs an event, such as \"start\", \"beat\" or \"every-cell\".", false);
        }

        if (_boxes > limits.Boxes)
        {
            Say("", $"It has {_boxes} boxes with those of its functions. At most {limits.Boxes} are allowed.", RunLimits.Hint);
        }

        if (HasErrors)
        {
            return null;
        }

        var functions = Finish();
        foreach (var one in events)
        {
            Follow(one, functions);
        }

        if (events.Find(one => !one.Grows.IsEmpty) is { } growing && _variables.Find(variable => variable.IsShared) is { } shared)
        {
            Say(growing.Name, $"A living thing grows once and stays as it is, so it cannot follow \"{shared.Name}\", which belongs to the level.", "A script on an object can.");
        }

        if (isSurface)
        {
            FollowSurface(functions, surface);
        }

        return HasErrors ? null : new CheckedScript
        {
            NeedsObject = _needsObject, Path = path, Beat = script.Beat, Grid = script.Grid is { } grid ? grid with { Layers = LayersOf(_variables) } : null, GridName = script.GridName, Variables = [.. _variables], Functions = functions,
            Events = [.. events.OrderBy(one => one.Name, StringComparer.Ordinal)], Surface = surface,
            Items = [.. _items], Properties = [.. _properties], FindProperty = name => properties?.Find(name)
        };
    }

    /// <summary>The pins of all boxes of the script that are known, after <see cref="Run" />, also when there are mistakes.</summary>
    public Dictionary<string, ScriptBoxPins> Pins()
    {
        var pins = new Dictionary<string, ScriptBoxPins>(StringComparer.Ordinal);
        if (!_units.TryGetValue(path, out var unit) || unit == null)
        {
            return pins;
        }

        foreach (var box in unit.Groups.Values.SelectMany(group => group.Values).Where(box => box.IsKnown))
        {
            // Arrays, because an open script keeps them, and the list that [..] makes is a type of this module, which could never be replaced then.
            pins[box.Label] = new ScriptBoxPins(box.Inputs.Select(input => input with { Type = NameOf(input.Type, box.Any), Choices = input.Choices?.ToArray() }).ToArray(),
                box.Outputs.Select(output => output with { Type = NameOf(output.Type, box.Any) }).ToArray(), box.Then.ToArray(), box.Acts)
            {
                Begins = box.Kind is CheckedKind.Event or CheckedKind.Function, Title = box.Method?.Info.Title, About = box.Method?.Info.About ?? ScriptOperations.Find(box.Box.Kind)?.About ?? ScriptSurfaces.Boxes.FirstOrDefault(known => known.Name == box.Box.Kind)?.About ?? ""
            };
        }

        return pins;
    }

    private static string NameOf(string type, ScriptType? any)
    {
        return any == null || type is not (ScriptInput.Any or ScriptInput.ListOfAny) ? type : TypeOf(type, any).Name;
    }

    // A surface that is the same everywhere does not need to know where it is.
    private static ScriptDocument WithPoint(ScriptDocument script)
    {
        if (script.Boxes.Any(box => box is { Kind: ScriptKinds.Point, In: "" }))
        {
            return script;
        }

        var name = ScriptKinds.Point;
        while (script.Boxes.Any(box => box.Name == name && box.In.Length == 0))
        {
            name += "_";
        }

        return script with { Boxes = script.Boxes.Add(new ScriptBox(name, "", ScriptKinds.Point, PropertyMap.Empty, [], [], default)) };
    }

    /// <summary>The layers that the grid needs for the variables of a script.</summary>
    public static ImmutableArray<GridLayerInfo> LayersOf(ScriptDocument script)
    {
        return [.. script.Variables.Where(variable => variable is { Per: ScriptPer.Cell, IsShared: false } && ScriptTypes.Find(variable.Type) is { FitsInCell: true })
            .Select(variable => new GridLayerInfo(variable.Name, LayerFor(ScriptTypes.Find(variable.Type)!)))];
    }

    internal static ImmutableArray<GridLayerInfo> LayersOf(IEnumerable<CheckedVariable> variables)
    {
        return [.. variables.Where(variable => variable.Layer >= 0).OrderBy(variable => variable.Layer).Select(variable => new GridLayerInfo(variable.Name, LayerFor(variable.Type)))];
    }

    private static GridLayerType LayerFor(ScriptType type)
    {
        return type == ScriptTypes.Truth ? GridLayerType.Small : type == ScriptTypes.Whole ? GridLayerType.Whole : GridLayerType.Number;
    }

    private bool HasErrors => _problems.Exists(problem => problem.IsError);

    private void Say(string box, string message, string? hint = null, bool isError = true)
    {
        if (_said.Add((box, message)))
        {
            _problems.Add(new ScriptProblem(box, message, hint, isError));
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Variables and functions
    // ---------------------------------------------------------------------------------------------------------

    private void AddVariables(Unit unit, bool isOwn, bool isSurface = false)
    {
        var layers = 0;
        foreach (var variable in unit.Script.Variables)
        {
            var label = unit.Prefix + variable.Name;
            if (ScriptTypes.Find(variable.Type) is not { } type)
            {
                Say(label, $"The variable has the type \"{variable.Type}\", which there is not.", KnownTypes);
                continue;
            }

            if (variable.Per == ScriptPer.Cell && !type.FitsInCell)
            {
                Say(label, $"A cell cannot have a {type}.", "It can have a truth, a whole number, or a number.");
                continue;
            }

            if (variable.IsShared && (variable.Per == ScriptPer.Run || variable.IsSetting))
            {
                Say(label, variable.IsSetting ? "It belongs to the level, so it cannot be a setting of the script." : "It cannot belong to the level and to every run.", "Take \"of\":\"level\" away, or the other.");
            }

            if (variable.IsShared && !type.CanBeTyped)
            {
                Say(label, $"A {type} cannot belong to the level.", "It can have what can be typed.");
                continue;
            }

            if (variable is { IsShared: true, Per: ScriptPer.Cell } && isOwn && !isSurface && unit.Script.GridName.Length == 0)
            {
                Say(label, "Every cell should have it, and it belongs to the level, but the grid of the script has no name.", "Give the grid one in the first line: \"grid\":{\"name\":\"ground\",\"size\":[64,1,64],\"cell\":1}. Scripts with a grid of the same name have the same one.");
            }
            else if (variable is { Per: ScriptPer.Cell, IsShared: false } && !unit.Script.HasGrid && isOwn)
            {
                Say(label, "Every cell should have this variable, but the script has no grid.", "Add one to its first line: \"grid\":{\"size\":[32,1,32],\"cell\":1}.");
            }

            if (variable.IsSetting && (variable.Per != ScriptPer.Script || !(type.CanBeTyped || type == ScriptTypes.Block)))
            {
                Say(label, "It cannot be a setting.", "A setting is one for the whole script, and something that can be typed or pointed at.");
            }

            if ((variable.Min ?? variable.Max) != null && !type.IsNumber)
            {
                Say(label, "Only a number has \"min\" and \"max\".");
            }

            var value = variable.Default == null ? type.Nothing : Typed(label, "its default", type, variable.Default, variable.Min, variable.Max) ?? type.Nothing;
            unit.Variables.Add(variable.Name, _variables.Count);
            _variables.Add(new CheckedVariable(label, type, variable.Per, value)
            {
                IsSetting = variable.IsSetting, Min = variable.Min, Max = variable.Max, IsShared = variable.IsShared, Layer = variable is { Per: ScriptPer.Cell, IsShared: false } && isOwn ? layers++ : -1,
                IsSet = unit.Script.Boxes.Any(box => box.Kind == ScriptKinds.Set + variable.Name || box.Kind == ScriptKinds.Increase + variable.Name)
            });
        }

        if (isOwn && unit.Script.Grid is { } grid && grid.CellCount * Math.Max(1, layers) > limits.Cells)
        {
            Say("", $"The grid has {grid.CellCount} cells with {layers} variables each. At most {limits.Cells} are allowed in all.", $"Make it smaller, or the cells larger. {RunLimits.Hint}");
        }
    }

    private static string KnownTypes => $"There are {string.Join(", ", ScriptTypes.All.Select(type => type.Name))}, and lists such as \"list of number\".";

    /// <summary>Another script, or null when there is something wrong with it, which was said.</summary>
    private Unit? UnitAt(string other, string box)
    {
        if (_units.TryGetValue(other, out var known))
        {
            return known;
        }

        Unit? unit = null;
        try
        {
            unit = new Unit(other, load(other), other + ":");
        }
        catch (LevelEditException exception)
        {
            Say(box, exception.Message, exception.Hint);
        }

        _units.Add(other, unit);
        if (unit != null)
        {
            AddVariables(unit, false);
        }

        return unit;
    }

    /// <summary>The number of a function, or -1 when there is no such one.</summary>
    private int FunctionOf(Unit unit, string name)
    {
        var index = _functions.FindIndex(function => function.Unit == unit && function.Function.Name == name);
        if (index >= 0)
        {
            return index;
        }

        var isSurface = name == ScriptSurfaces.Function;
        var found = isSurface ? new ScriptFunction(name, ScriptSurfaces.Takes, [.. ScriptSurfaces.Gives.Select(input => new ScriptPin(input.Name, input.Type, input.Default, input.About))])
            : unit.Script.Functions.FirstOrDefault(function => function.Name == name);
        if (found == null)
        {
            return -1;
        }

        var label = unit.Prefix + name;
        var built = new BuiltFunction(unit, found) { Takes = PinsOf(label, found.Takes), Gives = PinsOf(label, found.Gives) };
        built.OnlyCalculates = unit.Script.Boxes.FirstOrDefault(box => box.In == name && box.Kind == (isSurface ? ScriptKinds.Point : ScriptKinds.Function)) is not { Then.IsEmpty: false };
        if (found.Takes.Length > 12 || found.Gives.Length > 7)
        {
            Say(label, "A function takes at most 12 things and gives at most 7.", "Put some of them into a list.");
        }

        _functions.Add(built);
        return _functions.Count - 1;
    }

    private ImmutableArray<CheckedOutput> PinsOf(string label, ImmutableArray<ScriptPin> pins)
    {
        var types = ImmutableArray.CreateBuilder<CheckedOutput>();
        foreach (var pin in pins)
        {
            var type = ScriptTypes.Find(pin.Type);
            if (type == null)
            {
                Say(label, $"\"{pin.Name}\" has the type \"{pin.Type}\", which there is not.", KnownTypes);
            }

            types.Add(new CheckedOutput(pin.Name, type ?? ScriptTypes.Number));
        }

        return types.ToImmutable();
    }

    private void BuildFunctions()
    {
        // The list grows while it is gone through: a function can call one of another script.
        for (var i = 0; i < _functions.Count; i++)
        {
            var function = _functions[i];
            Look(function.Unit);
            var label = function.Unit.Prefix + function.Function.Name;
            var boxes = function.Unit.In(function.Function.Name).Values;
            var entries = boxes.Where(box => box.Kind == CheckedKind.Function).ToList();
            var returns = boxes.Where(box => box.Kind == CheckedKind.Return).ToList();
            var isSurface = function.Function.Name == ScriptSurfaces.Function;
            if (isSurface && (entries.Count != 1 || returns.Count == 0 || (function.OnlyCalculates && returns.Count != 1)))
            {
                var many = entries.Count > 1 ? entries[1] : returns.Count > 1 ? returns[1] : null;
                Say(many?.Label ?? entries.FirstOrDefault()?.Label ?? label, entries.Count > 1 ? $"There is more than one box \"{ScriptKinds.Point}\"." : many != null ? $"There is more than one box \"{ScriptKinds.Surface}\", but no order."
                    : $"It begins at a point, but nothing says what it looks like there.", many != null ? "Take one of them away, or let a white wire lead from the point to one of them each time." : $"Add a box \"{ScriptKinds.Surface}\".");
                continue;
            }

            if (entries.Count != 1)
            {
                Say(label, entries.Count == 0 ? "The function has no beginning." : "The function has more than one beginning.", "It needs one box \"function\".");
                continue;
            }

            if (function.OnlyCalculates && returns.Count != 1)
            {
                Say(label, returns.Count == 0 ? "The function does nothing and gives nothing." : "The function gives something in more than one place, but has no order.",
                    "Let a white wire start at its box \"function\", or give it one box \"return\".");
                continue;
            }

            function.Body = Gather(entries[0], function.OnlyCalculates ? returns[0] : null);
        }
    }

    private ImmutableArray<CheckedFunction> Finish()
    {
        var count = _functions.Count;
        var calls = _functions.Select(function => function.Body!.Boxes.Where(box => box.Kind == CheckedKind.Call).Select(box => box.Function).ToHashSet()).ToArray();
        var needs = _functions.Select(function => function.Body!.Boxes.Any(box => box.Kind == CheckedKind.Method)).ToArray();
        for (var isNew = true; isNew;)
        {
            isNew = false;
            for (var i = 0; i < count; i++)
            {
                foreach (var other in calls[i].ToList())
                {
                    var before = calls[i].Count;
                    calls[i].UnionWith(calls[other]);
                    isNew |= calls[i].Count > before || (needs[other] && !needs[i]);
                    needs[i] |= needs[other];
                }
            }
        }

        return [.. _functions.Select((function, index) => new CheckedFunction(function.Unit.Prefix + function.Function.Name, function.Takes, function.Gives, Mark(function.Body!, needs))
        {
            OnlyCalculates = function.OnlyCalculates, NeedsDotNet = needs[index], CallsItself = calls[index].Contains(index),
            Result = function.OnlyCalculates ? function.Body!.Boxes.Length - 1 : -1
        })];
    }

    private static CheckedBody Mark(CheckedBody body, bool[] needs)
    {
        return new CheckedBody([.. body.Boxes.Select(box => box.Kind == CheckedKind.Call ? box with { NeedsDotNet = needs[box.Function] } : box)]);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Every box by itself
    // ---------------------------------------------------------------------------------------------------------

    private void Look(Unit unit)
    {
        if (unit.IsLookedAt)
        {
            return;
        }

        unit.IsLookedAt = true;
        // Only the functions of another script are used. What it does by itself has nothing to do with this one.
        var boxes = unit.Script.Boxes.Where(box => unit.Prefix.Length == 0 || box.In.Length > 0).ToList();
        foreach (var box in boxes)
        {
            var one = new BoxState(unit, box);
            if (box.In.Length > 0 && unit.Script.Functions.All(function => function.Name != box.In))
            {
                Say(one.Label, $"It is in the function \"{box.In}\", which there is not.");
            }

            unit.In(box.In).Add(box.Name, one);
            Recognize(one);
        }

        _boxes += boxes.Count;
        foreach (var box in unit.Groups.Values.SelectMany(group => group.Values).ToList())
        {
            FindWires(box);
        }

        foreach (var box in unit.Groups.Values.SelectMany(group => group.Values).ToList())
        {
            FindTypes(box);
        }
    }

    /// <summary>What is it, and which pins does it have?</summary>
    private void Recognize(BoxState box)
    {
        var kind = box.Box.Kind;
        if (ScriptOperations.Find(kind) is { } operation)
        {
            box.Kind = CheckedKind.Operation;
            box.Operation = operation.Operation;
            box.SetPins(operation.Inputs, operation.Outputs, operation.Then ?? [], !operation.OnlyCalculates);
        }
        else if (methods.GetValueOrDefault(kind) is { } method)
        {
            if (method.Problem != null)
            {
                Say(box.Label, $"The box \"{kind}\" cannot be used: {method.Problem}", "This is a mistake in its module.");
                return;
            }

            box.Kind = method.Event == null ? CheckedKind.Method : CheckedKind.Event;
            box.Method = method;
            box.SetPins(method.Inputs, method.Outputs, method.Info.Then, method.Event == null && !method.Info.OnlyCalculates);
            if (method.Event != null && box.Box.In.Length > 0)
            {
                Say(box.Label, "An event cannot be in a function.", "Let the event call the function.");
            }
        }
        else if (kind is ScriptKinds.Function or ScriptKinds.Return)
        {
            RecognizeEnd(box, kind == ScriptKinds.Function);
        }
        else if (kind is ScriptKinds.Point or ScriptKinds.Surface)
        {
            if (box.Box.In.Length > 0)
            {
                Say(box.Label, $"\"{kind}\" cannot be in a function.", "A function takes what it needs, and gives something back.");
                return;
            }

            RecognizeEnd(box, kind == ScriptKinds.Point);
        }
        else if (kind.StartsWith(ScriptKinds.Call, StringComparison.Ordinal))
        {
            RecognizeCall(box, box.Unit, kind[ScriptKinds.Call.Length..]);
        }
        else if (ScriptFiles.IsFunctionElsewhere(kind, out var other, out var name))
        {
            if (UnitAt(other, box.Label) is { } unit)
            {
                RecognizeCall(box, unit, name);
            }
        }
        else if (new[] { ScriptKinds.Get, ScriptKinds.Set, ScriptKinds.Increase }.FirstOrDefault(start => kind.StartsWith(start, StringComparison.Ordinal)) is { } start)
        {
            RecognizeVariable(box, start, kind[start.Length..]);
        }
        else if (kind == ScriptKinds.Item)
        {
            RecognizeItem(box);
        }
        else if (ScriptKinds.PropertyOf(kind) is { } property)
        {
            RecognizeProperty(box, property, kind.StartsWith(ScriptKinds.SetProperty, StringComparison.Ordinal));
        }
        else
        {
            Say(box.Label, $"There is no box \"{kind}\".", Similar(kind, ScriptOperations.All.Select(known => known.Name).Concat(methods.Keys)) ?? "script-boxes lists all there are.");
        }
    }

    private void RecognizeEnd(BoxState box, bool isBeginning)
    {
        var isSurface = box.Box.Kind is ScriptKinds.Point or ScriptKinds.Surface;
        var index = isSurface || box.Box.In.Length > 0 ? FunctionOf(box.Unit, box.Box.In) : -1;
        if (index < 0)
        {
            Say(box.Label, $"\"{box.Box.Kind}\" belongs into a function.", "Say in which with \"in\".");
            return;
        }

        var function = _functions[index];
        box.Kind = isBeginning ? CheckedKind.Function : CheckedKind.Return;
        box.SetPins(isBeginning ? [] : isSurface ? ScriptSurfaces.Gives : [.. function.Function.Gives.Select(pin => new ScriptInput(pin.Name, pin.Type, pin.About) { IsNeeded = true })], isBeginning ? function.Function.Takes : [],
            isBeginning ? [""] : [], !isBeginning && !function.OnlyCalculates);
    }

    private void RecognizeCall(BoxState box, Unit unit, string name)
    {
        var index = FunctionOf(unit, name);
        if (index < 0)
        {
            Say(box.Label, $"There is no function \"{name}\"{(unit == box.Unit ? "" : $" in \"{unit.Path}\"")}.", Similar(name, unit.Script.Functions.Select(function => function.Name), true));
            return;
        }

        var function = _functions[index];
        box.Kind = CheckedKind.Call;
        box.Function = index;
        box.SetPins([.. function.Function.Takes.Select(pin => new ScriptInput(pin.Name, pin.Type, pin.About) { Default = pin.Default, IsNeeded = pin.Default == null && ScriptTypes.Find(pin.Type) is not { CanBeTyped: false } })],
            function.Function.Gives, function.OnlyCalculates ? [] : [""], !function.OnlyCalculates);
    }

    private void RecognizeVariable(BoxState box, string start, string name)
    {
        if (!box.Unit.Variables.TryGetValue(name, out var index))
        {
            Say(box.Label, $"There is no variable \"{name}\".", Similar(name, box.Unit.Script.Variables.Select(variable => variable.Name), true) ?? "Add a line {\"variable\":…} for it.");
            return;
        }

        var variable = _variables[index];
        if (box.Unit.Prefix.Length > 0 && variable.Per != ScriptPer.Run)
        {
            Say(box.Label, $"A function that another script uses cannot use the variable \"{name}\" of its own script.", "Let it take what it needs as an input. Variables with \"per\":\"run\" are fine.");
            return;
        }

        if (start == ScriptKinds.Increase && !variable.Type.IsNumber)
        {
            Say(box.Label, $"The variable \"{name}\" is a {variable.Type}, and only a number can be increased.", $"Use \"{ScriptKinds.Set}{name}\".");
            return;
        }

        box.Variable = index;
        box.Kind = start == ScriptKinds.Get ? CheckedKind.Get : start == ScriptKinds.Set ? CheckedKind.Set : CheckedKind.Increase;
        var type = variable.Type.Name;
        IEnumerable<ScriptInput> cell = variable.Per == ScriptPer.Cell ? [new ScriptInput("cell", ScriptTypes.Cell.Name, "Which cell. Its own when nothing is said.")] : [];
        ScriptInput? value = box.Kind switch
        {
            CheckedKind.Set => new ScriptInput("to", type, "What it is then.") { IsNeeded = true },
            CheckedKind.Increase => new ScriptInput("by", type, "How much is added.") { Default = "1" },
            _ => null
        };
        box.SetPins(value == null ? [.. cell] : [value, .. cell], box.Kind == CheckedKind.Get ? [new ScriptPin("value", type)] : [], box.Kind == CheckedKind.Get ? [] : [""], box.Kind != CheckedKind.Get);
    }

    private void RecognizeItem(BoxState box)
    {
        var id = box.Box.Set["id"] is { } json && ScriptTypes.Read(ScriptTypes.Text, json) is string text && StableId.TryParse(text, out var parsed) ? parsed : StableId.None;
        var name = box.Box.Set["name"] is { } word ? ScriptTypes.Read(ScriptTypes.Text, word) as string ?? "" : "";
        if (id.IsNone && name.Length == 0)
        {
            Say(box.Label, "It points at nothing.", "Drag something from the view or the list of objects here, or set its \"name\".");
        }

        var index = _items.FindIndex(item => item.Id == id && item.Name == name);
        if (index < 0)
        {
            index = _items.Count;
            _items.Add(new CheckedItem(id, name, box.Label));
        }

        box.Kind = CheckedKind.Method;
        box.Direct = (typeof(PropertyBoxes).GetMethod(nameof(PropertyBoxes.Item))!, new CheckedInput("index", new CheckedValue.Typed(ScriptTypes.Whole, index)));
        box.SetPins([.. PropertyBoxes.ItemInputs], [new ScriptPin("item", ScriptTypes.Block.Name)], [], false);
    }

    private void RecognizeProperty(BoxState box, string name, bool isSet)
    {
        if (properties?.Find(name) is not { } property)
        {
            Say(box.Label, properties == null ? "Nothing knows the properties of objects." : $"There is no property \"{name}\".",
                properties == null ? $"This needs {nameof(IItemProperties)}, which no loaded module provides." : Similar(name, properties.All.Select(known => known.Name)) ?? "The command item-properties lists those of an object. A value that an object has for itself has \"own.\" in front.");
            return;
        }

        _properties.Add(name);
        if (isSet && property.WhyFixed is { } why)
        {
            Say(box.Label, $"A script cannot set \"{name}\". {why}", $"\"{ScriptKinds.GetProperty}{name}\" reads it.");
        }

        if (isSet && property.Value.Choices != null && box.Box.Set["to"] is { } typed && property.Parse(typed) is { } value && property.Problem(value) is { } problem)
        {
            Say(box.Label, problem);
        }

        var type = property.Type;
        box.Kind = CheckedKind.Method;
        box.Direct = ((isSet ? typeof(PropertyBoxes).GetMethod(nameof(PropertyBoxes.Set)) : typeof(PropertyBoxes).GetMethod(nameof(PropertyBoxes.Get)))!.MakeGenericMethod(type.Clr), new CheckedInput("property", new CheckedValue.Typed(ScriptTypes.Text, name)));
        var item = new ScriptInput("item", ScriptTypes.Block.Name, "Whose. That of the object that the script is on when nothing is said.");
        box.SetPins(isSet ? [item, new ScriptInput("to", type.Name, property.Value.Description) { IsNeeded = true, Min = property.Value.Min, Max = property.Value.Max }]
            : [item, new ScriptInput("otherwise", type.Name, "What it gives when the object is gone or does not have it.")], isSet ? [] : [new ScriptPin("value", type.Name)], isSet ? [""] : [], isSet);
    }

    private void FindWires(BoxState box)
    {
        if (!box.IsKnown)
        {
            return;
        }

        var group = box.Unit.In(box.Box.In);
        foreach (var name in box.Box.Set.Select(value => value.Key).Concat(box.Box.From.Select(wire => wire.Input)))
        {
            if (box.Inputs.All(input => input.Name != name))
            {
                Say(box.Label, $"\"{box.Box.Kind}\" has no input \"{name}\".", box.Inputs.Length == 0 ? "It has none." : $"It has {string.Join(", ", box.Inputs.Select(input => input.Name))}.");
            }
        }

        foreach (var wire in box.Box.From)
        {
            if (box.Box.Set[wire.Input] != null)
            {
                Say(box.Label, $"The input \"{wire.Input}\" has a value and a wire.", "Take one of them away.");
            }

            if (!group.TryGetValue(wire.Box, out var source))
            {
                Say(box.Label, $"A wire comes from \"{wire.Box}\", which is no box here.", Similar(wire.Box, group.Keys, true));
                continue;
            }

            if (!source.IsKnown)
            {
                continue;
            }

            var output = wire.Output.Length == 0 && (source.Method?.MainOutput ?? (source.Outputs.Length == 1 ? 0 : -1)) is >= 0 and var main ? main : Array.FindIndex([.. source.Outputs], pin => pin.Name == wire.Output);
            if (output < 0)
            {
                Say(box.Label, wire.Output.Length == 0 ? $"A wire comes from \"{wire.Box}\", but it does not say from which output." : $"\"{wire.Box}\" has no output \"{wire.Output}\".",
                    source.Outputs.Length == 0 ? "It has none." : $"It has {string.Join(", ", source.Outputs.Select(pin => pin.Name))}.");
                continue;
            }

            box.From[wire.Input] = (source, output);
        }

        foreach (var step in box.Box.Then)
        {
            var output = box.Then.IndexOf(step.Output);
            if (output < 0)
            {
                Say(box.Label, box.Then.Length == 0 ? "A white wire starts at it, but nothing can come after it." : $"It has no white output \"{step.Output}\".",
                    box.Then.Length == 0 ? "It only calculates, or it ends the function." : box.Then is [""] ? "It has only one: \"then\":\"the next box\"." : $"It has {string.Join(", ", box.Then)}.");
            }
            else if (!group.TryGetValue(step.Box, out var next))
            {
                Say(box.Label, $"A white wire leads to \"{step.Box}\", which is no box here.", Similar(step.Box, group.Keys, true));
            }
            else if (next.IsKnown && !next.Acts)
            {
                Say(box.Label, $"A white wire leads to \"{step.Box}\", but that {(next.Kind is CheckedKind.Event or CheckedKind.Function ? "is where something begins" : "only calculates")}.", "Lead it to a box that does something.");
            }
            else
            {
                box.Next[output] = next;
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Types and values
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Works out the types of the pins and the value of every input.</summary>
    /// <returns>False when it cannot be known because of a mistake that was said.</returns>
    private bool FindTypes(BoxState box)
    {
        if (box.Types != TypeState.Open)
        {
            if (box.Types == TypeState.Working)
            {
                Say(box.Label, "Its value goes around in a circle: it is needed to work out itself.", "Keep something of the last round in a variable.");
            }

            return box.Types == TypeState.Done;
        }

        RuntimeHelpers.EnsureSufficientExecutionStack();
        box.Types = TypeState.Working;
        box.Types = box.IsKnown && Resolve(box) ? TypeState.Done : TypeState.Wrong;
        return box.Types == TypeState.Done;
    }

    private bool Resolve(BoxState box)
    {
        ScriptType? any = null;
        if (box.Inputs.Any(IsOpen) && (any = FindAny(box)) == null)
        {
            return false;
        }

        // Its outputs are known now. That is enough for whoever asks, also when an input is wrong.
        box.Any = any;
        box.OutputTypes = [.. box.Outputs.Select(pin => new CheckedOutput(pin.Name, TypeOf(pin.Type, any)))];
        var isRight = true;
        var values = new List<InputState>();
        foreach (var input in box.Inputs)
        {
            if (IsAboutTheRound(box, input))
            {
                // It is worked out in the round, so it can use what the box gives. All other inputs are known by now.
                box.Types = isRight ? TypeState.Done : box.Types;
            }

            if (ValueOf(box, input, any) is { } value)
            {
                values.Add(value);
            }
            else if (!(box.Operation is ScriptOperation.AllOf or ScriptOperation.AnyOf && box.Kind == CheckedKind.Operation && box.Box.Set[input.Name] == null && !box.From.ContainsKey(input.Name)))
            {
                isRight = false;
            }
        }

        box.Values = [.. values];
        return isRight;
    }

    private static bool IsAboutTheRound(BoxState box, ScriptInput input)
    {
        return box is { Kind: CheckedKind.Operation, Operation: ScriptOperation.ForEach } && input.Name == ScriptOperationInfo.Called;
    }

    private static bool IsOpen(ScriptInput input)
    {
        return input.Type is ScriptInput.Any or ScriptInput.ListOfAny;
    }

    private static ScriptType TypeOf(string name, ScriptType? any)
    {
        return name == ScriptInput.Any ? any! : name == ScriptInput.ListOfAny ? ScriptTypes.ListOf(any!) : ScriptTypes.Find(name) ?? ScriptTypes.Number;
    }

    /// <summary>The one type that all pins of a box have that can be anything: that of the wires, or of what was typed.</summary>
    private ScriptType? FindAny(BoxState box)
    {
        ScriptType? any = null;
        var isWhole = true;
        foreach (var input in box.Inputs.Where(IsOpen))
        {
            if (!box.From.TryGetValue(input.Name, out var source))
            {
                continue;
            }

            if (!FindTypes(source.Box) && source.Box.OutputTypes.IsDefaultOrEmpty)
            {
                return null;
            }

            var type = source.Box.OutputTypes[source.Output].Type;
            if (input.Type == ScriptInput.ListOfAny)
            {
                if (type.Item == null)
                {
                    Say(box.Label, $"The input \"{input.Name}\" needs a list, and gets a {type}.");
                    return null;
                }

                type = type.Item;
            }

            if (any == null || ScriptTypes.Fits(any, type) && !(any.IsNumber && type == ScriptTypes.Whole))
            {
                any = type;
            }
            else if (!ScriptTypes.Fits(type, any))
            {
                Say(box.Label, $"It gets a {any} and a {type}, and both have to be the same.");
                return null;
            }
        }

        foreach (var input in box.Inputs.Where(IsOpen))
        {
            if (box.Box.Set[input.Name] is { } json)
            {
                any ??= Guess(json, input.Type == ScriptInput.ListOfAny);
                isWhole &= any != ScriptTypes.Whole || ScriptTypes.Read(ScriptTypes.Whole, json) != null;
            }
        }

        // A whole number and a half are both numbers.
        any = any == ScriptTypes.Whole && !isWhole ? ScriptTypes.Number : any;
        if (box.Kind == CheckedKind.Operation && box.Operation == ScriptOperation.Mix)
        {
            any = any == ScriptTypes.Whole ? ScriptTypes.Number : any == ScriptTypes.Cell || any == ScriptTypes.Block ? ScriptTypes.Place : any;
            if (any != null && any != ScriptTypes.Number && any != ScriptTypes.Color && any != ScriptTypes.Place)
            {
                Say(box.Label, $"There is nothing between two of the type {any}.", "It mixes numbers, colours and places.");
                return null;
            }
        }

        if (any == null)
        {
            Say(box.Label, $"It cannot be known what goes through it.", $"Set {string.Join(" or ", box.Inputs.Where(IsOpen).Select(input => $"\"{input.Name}\""))}, or lead a wire there.");
        }
        else if (any.Item != null && box.Kind == CheckedKind.Operation && box.Operation is ScriptOperation.Equal or ScriptOperation.NotEqual)
        {
            Say(box.Label, "Lists cannot be compared.");
            return null;
        }

        return any;
    }

    private static ScriptType? Guess(string json, bool isList)
    {
        using var document = JsonDocument.Parse(json);
        var value = document.RootElement;
        if (isList)
        {
            return value.ValueKind == JsonValueKind.Array && value.GetArrayLength() > 0 ? Guess(value[0].GetRawText(), false) : null;
        }

        return new[] { ScriptTypes.Truth, ScriptTypes.Number, ScriptTypes.Color, ScriptTypes.Text, ScriptTypes.Place }.FirstOrDefault(type => ScriptTypes.Read(type, json) != null);
    }

    private InputState? ValueOf(BoxState box, ScriptInput input, ScriptType? any)
    {
        var json = box.Box.Set[input.Name];
        var hasWire = box.Box.From.Any(wire => wire.Input == input.Name);
        if (input.Type == ScriptInput.CellVariable)
        {
            return AllCells(box, input, json, hasWire);
        }

        var type = TypeOf(input.Type, any);
        var state = new InputState(input) { Type = type };
        if (hasWire)
        {
            if (input.Choices != null)
            {
                Say(box.Label, $"The input \"{input.Name}\" takes no wire.", $"Choose one of {string.Join(", ", input.Choices)}.");
                return null;
            }

            if (!box.From.TryGetValue(input.Name, out var source) || (!FindTypes(source.Box) && source.Box.OutputTypes.IsDefaultOrEmpty))
            {
                return null; // That was said.
            }

            var from = source.Box.OutputTypes[source.Output].Type;
            if (!ScriptTypes.Fits(from, type))
            {
                Say(box.Label, $"The input \"{input.Name}\" needs a {type}, and \"{source.Box.Box.Name}\" gives a {from}.", HintFor(from, type));
                return null;
            }

            return state with { From = source.Box, Output = source.Output, FromType = from };
        }

        if (input.Choices is { } choices)
        {
            return Choose(box, input, choices, json ?? input.Default);
        }

        if ((json ?? input.Default) is { } text)
        {
            if (Typed(box.Label, $"The input \"{input.Name}\"", type, text, input.Min, input.Max) is not { } value)
            {
                return null;
            }

            if (input.IsKey && !(KeyNames.TryParse(value as string, out var key) && ILevelKeys.IsFree(key)))
            {
                Say(box.Label, $"No level can have the key \"{value}\".", "For example W, Space, Up or 1.");
                return null;
            }

            return state with { Typed = value };
        }

        if (input.IsNeeded)
        {
            Say(box.Label, $"The input \"{input.Name}\" has nothing.", type.CanBeTyped ? $"Set it to {type.Expected}, or lead a wire there." : $"Lead a wire there that has a {type}.");
            return null;
        }

        return (type == ScriptTypes.Cell || type == ScriptTypes.Block) && !input.IsNoneWithoutWire ? state with { IsOwn = true, CanBeNone = input.CanBeNone }
            : box.Operation is ScriptOperation.AllOf or ScriptOperation.AnyOf && box.Kind == CheckedKind.Operation ? null : state with { Typed = type.Nothing };
    }

    private InputState? AllCells(BoxState box, ScriptInput input, string? json, bool hasWire)
    {
        if (!hasWire && !input.IsNeeded && (json == null || ScriptTypes.Read(ScriptTypes.Text, json) is ""))
        {
            return new InputState(input) { Type = ScriptTypes.Text, Special = new CheckedValue.AllCells(-1, TypeOfParameter(box, input)) };
        }

        var names = box.Unit.Script.Variables.Where(variable => variable.Per == ScriptPer.Cell).Select(variable => variable.Name).ToList();
        var hint = names.Count == 0 ? "No variable has \"per\":\"cell\"." : $"There are {string.Join(", ", names)}.";
        if (hasWire || json == null || ScriptTypes.Read(ScriptTypes.Text, json) is not string name || !box.Unit.Variables.TryGetValue(name, out var index) || _variables[index].Per != ScriptPer.Cell)
        {
            Say(box.Label, $"The input \"{input.Name}\" is the name of a variable that every cell has{(json == null || hasWire ? "" : $", and {json} is none")}.", hint);
            return null;
        }

        if (box.Unit.Prefix.Length > 0)
        {
            Say(box.Label, $"A function that another script uses cannot use the variable \"{name}\" of its own script.");
            return null;
        }

        var parameter = TypeOfParameter(box, input);
        if (parameter.GetGenericArguments()[0] == typeof(bool) && _variables[index].Type != ScriptTypes.Truth)
        {
            Say(box.Label, $"The input \"{input.Name}\" needs a variable that is a truth, and \"{name}\" is a {_variables[index].Type}.");
            return null;
        }

        return new InputState(input) { Type = ScriptTypes.Text, Special = new CheckedValue.AllCells(index, parameter) };
    }

    private static Type TypeOfParameter(BoxState box, ScriptInput input)
    {
        return box.Method!.Method.GetParameters().First(parameter => BoxMethod.IsInput(parameter) && BoxMethod.Named(parameter.Name!) == input.Name).ParameterType;
    }

    private InputState? Choose(BoxState box, ScriptInput input, IReadOnlyList<string> choices, string? json)
    {
        var word = json == null ? null : ScriptTypes.Read(ScriptTypes.Text, json) as string;
        var type = box.Method!.Method.GetParameters().First(parameter => BoxMethod.IsInput(parameter) && BoxMethod.Named(parameter.Name!) == input.Name).ParameterType;
        if (word == null || !choices.Contains(word))
        {
            Say(box.Label, $"The input \"{input.Name}\" cannot be {json ?? "left out"}.", $"It is one of {string.Join(", ", choices)}.");
            return null;
        }

        return new InputState(input) { Type = ScriptTypes.Text, Special = new CheckedValue.Choice(Enum.Parse(type, Enum.GetNames(type).First(name => BoxMethod.Named(name) == word))) };
    }

    private object? Typed(string label, string what, ScriptType type, string json, double? least, double? most)
    {
        var value = ScriptTypes.Read(type, json);
        var number = value is double or int ? Convert.ToDouble(value, CultureInfo.InvariantCulture) : 0;
        if (value != null && !(number < least) && !(number > most))
        {
            return value;
        }

        var shown = json.Length > 40 ? json[..40] + "…" : json;
        var range = string.Create(CultureInfo.InvariantCulture, $"{(least, most) switch
        {
            ({ } a, { } b) => string.Create(CultureInfo.InvariantCulture, $" from {a} to {b}"),
            ({ } a, null) => string.Create(CultureInfo.InvariantCulture, $" of at least {a}"),
            (null, { } b) => string.Create(CultureInfo.InvariantCulture, $" of at most {b}"),
            _ => ""
        }}");
        Say(label, $"{char.ToUpperInvariant(what[0])}{what[1..]} cannot be {shown}.", $"It has to be {type.Expected}{range}.");
        return null;
    }

    private static string? HintFor(ScriptType from, ScriptType to)
    {
        return to == ScriptTypes.Truth && from.IsNumber ? "Compare it first, for example with \"more-than\"."
            : to.IsNumber && from == ScriptTypes.Place ? "\"parts-of-place\" has its three numbers."
            : to.IsNumber && from == ScriptTypes.Color ? "\"parts-of-color\" has its three numbers."
            : null;
    }

    // ---------------------------------------------------------------------------------------------------------
    // What belongs together
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Everything that can be reached from where an event or a function begins.</summary>
    /// <param name="entry">Where it begins.</param>
    /// <param name="result">For a function that only calculates: what it gives.</param>
    /// <returns>Null when there is something wrong, which was said.</returns>
    private CheckedBody? Gather(BoxState entry, BoxState? result = null)
    {
        var order = new List<BoxState>();
        var index = new Dictionary<BoxState, int>();
        var isRight = FollowOrder(entry, order, index);
        foreach (var box in order.ToList())
        {
            isRight &= GatherValues(entry, box, order, index, []);
        }

        isRight &= result == null || GatherValues(entry, result, order, index, []);
        if (result != null && isRight)
        {
            index.TryAdd(result, order.Count);
            order.Add(result);
        }

        foreach (var box in order)
        {
            box.IsReached = true;
        }

        return isRight && order.TrueForAll(box => box.Types == TypeState.Done) ? new CheckedBody([.. order.Select(box => ToChecked(box, index))]) : null;
    }

    /// <summary>Along the white wires. Not with recursion, because they can be long.</summary>
    private bool FollowOrder(BoxState entry, List<BoxState> order, Dictionary<BoxState, int> index)
    {
        var done = new HashSet<BoxState>();
        var way = new Stack<(BoxState Box, int Next)>();
        way.Push((entry, 0));
        index.Add(entry, 0);
        order.Add(entry);
        while (way.TryPop(out var at))
        {
            if (at.Next == at.Box.Next.Length)
            {
                done.Add(at.Box);
                continue;
            }

            way.Push((at.Box, at.Next + 1));
            if (at.Box.Next[at.Next] is not { } next || done.Contains(next))
            {
                continue;
            }

            if (!index.TryAdd(next, order.Count))
            {
                Say(at.Box.Label, $"The white wire to \"{next.Box.Name}\" leads back, so it would go around in a circle.", "Use \"repeat\", \"repeat-while\" or \"for-each\" to do something several times.");
                return false;
            }

            order.Add(next);
            way.Push((next, 0));
        }

        return true;
    }

    private bool GatherValues(BoxState entry, BoxState box, List<BoxState> order, Dictionary<BoxState, int> index, HashSet<BoxState> working)
    {
        RuntimeHelpers.EnsureSufficientExecutionStack();
        var isRight = true;
        foreach (var source in box.Values.Where(value => value.From != null).Select(value => value.From!))
        {
            if (index.ContainsKey(source))
            {
                if (box == entry)
                {
                    Say(box.Label, "When it happens cannot depend on what it does.", "Use a variable of the script.");
                    isRight = false;
                }

                continue;
            }

            if (source.Acts || source.Kind is CheckedKind.Event or CheckedKind.Function)
            {
                Say(box.Label, $"It uses what \"{source.Box.Name}\" gives, but that does not run when \"{entry.Box.Name}\" does.", "Keep it in a variable, or lead a white wire there first.");
                isRight = false;
                continue;
            }

            if (!working.Add(source))
            {
                Say(source.Label, "Its value goes around in a circle: it is needed to work out itself.", "Keep something of the last round in a variable.");
                return false;
            }

            isRight &= GatherValues(entry, source, order, index, working);
            working.Remove(source);
            if (index.TryAdd(source, order.Count))
            {
                order.Add(source);
            }
        }

        return isRight;
    }

    private static CheckedBox ToChecked(BoxState box, Dictionary<BoxState, int> index)
    {
        var method = box.Kind != CheckedKind.Method ? null : box.Direct is { } direct ? direct.Method : box.Method!.Method;
        var inputs = box.Kind == CheckedKind.Event ? [] : InputsOf(box, index);
        return new CheckedBox(box.Box.Name, box.Label, box.Kind, box.Direct is { } own ? box.Box.Kind == ScriptKinds.Item ? [own.Hidden] : [.. inputs, own.Hidden] : inputs, box.OutputTypes,
            [.. box.Then.Select((name, output) => new CheckedStep(name, box.Next[output] is { } next ? index[next] : -1))])
        {
            Operation = box.Operation, Function = box.Function, Variable = box.Variable, NeedsDotNet = box.Kind == CheckedKind.Method,
            Method = method is { IsGenericMethodDefinition: true } ? method.MakeGenericMethod(box.Any!.Clr) : method,
            OnlyCalculates = !box.Acts && box.Kind is not (CheckedKind.Event or CheckedKind.Function)
        };
    }

    private static ImmutableArray<CheckedInput> InputsOf(BoxState box, Dictionary<BoxState, int> index)
    {
        return [.. box.Values.Select(value => new CheckedInput(value.Input.Name, ToValue(value, index), value.Input.IsLazy) { Min = value.Input.Min, Max = value.Input.Max, IsKey = value.Input.IsKey })];
    }

    private static CheckedValue ToValue(InputState value, Dictionary<BoxState, int> index)
    {
        if (value.Special != null)
        {
            return value.Special;
        }

        if (value.From == null)
        {
            return value.IsOwn ? new CheckedValue.Own(value.Type, value.CanBeNone) : new CheckedValue.Typed(value.Type, value.Typed!);
        }

        var wire = new CheckedValue.Wire(value.FromType!, index[value.From], value.Output);
        return value.FromType == value.Type ? wire : new CheckedValue.Converted(value.Type, wire);
    }

    private static CheckedEvent ToEvent(BoxState box, CheckedBody body)
    {
        var index = body.Boxes.Select((one, i) => (one.Name, i)).ToDictionary(pair => pair.Name, pair => pair.i);
        var states = box.Unit.In("").Values.Where(state => index.ContainsKey(state.Box.Name)).ToDictionary(state => state, state => index[state.Box.Name]);
        var mark = box.Method!.Event!;
        var needs = InputsOf(box, states);
        return new CheckedEvent(box.Box.Name, mark.Each, box.Method.Method, box.Method.Gives, body)
        {
            Grows = [.. mark.Grows], Repeats = mark.Repeats, When = mark.When, On = mark.On, Needs = needs, Way = box.Method.Way,
            Near = mark.Near.Length > 0 && needs.FirstOrDefault(input => input.Name == mark.Near)?.Value is CheckedValue.AllCells near ? near.Variable : -1
        };
    }

    private void SayWhatNeverRuns(Unit unit)
    {
        foreach (var box in unit.Groups.Values.SelectMany(group => group.Values).Where(box => box is { IsKnown: true, Acts: true, IsReached: false }))
        {
            Say(box.Label, "Nothing leads to it, so it never runs.", "Lead a white wire there, or take it away.", false);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // What an event may do
    // ---------------------------------------------------------------------------------------------------------

    private void Follow(CheckedEvent one, ImmutableArray<CheckedFunction> functions)
    {
        foreach (var input in one.Needs.Where(input => IsOwn(input.Value)))
        {
            if (input.Value.Type == ScriptTypes.Block)
            {
                _needsObject ??= one.Name;
                continue;
            }

            Say(one.Name, $"The input \"{input.Name}\" has nothing.");
        }

        var seen = new HashSet<int>();
        var waiting = new Queue<CheckedBody>([one.Body]);
        while (waiting.TryDequeue(out var body))
        {
            foreach (var box in body.Boxes)
            {
                Follow(one, box);
                if (box.Kind == CheckedKind.Call && seen.Add(box.Function))
                {
                    waiting.Enqueue(functions[box.Function].Body);
                }
            }
        }
    }

    /// <summary>What a surface may do: it is calculated for every point by itself, and nobody knows how often.</summary>
    private void FollowSurface(ImmutableArray<CheckedFunction> functions, int surface)
    {
        var seen = new HashSet<int> { surface };
        var waiting = new Queue<int>(seen);
        while (waiting.TryDequeue(out var index))
        {
            foreach (var box in functions[index].Body.Boxes)
            {
                var isShared = box.Variable >= 0 && _variables[box.Variable].IsShared;
                if (isShared && !_variables[box.Variable].Type.FitsInCell)
                {
                    Say(box.Label, $"A surface cannot read \"{_variables[box.Variable].Name}\", because it is a {_variables[box.Variable].Type}.", "It reads numbers and truths of the level.");
                }

                // Without a cell it is what the level has at the point.
                if (box.Inputs.FirstOrDefault(input => IsOwn(input.Value)) is { } own && !(isShared && box.Kind == CheckedKind.Get))
                {
                    Say(box.Label, $"It does not say which {own.Value.Type}, and a surface is not calculated for one.");
                }

                if (box.Kind is CheckedKind.Set or CheckedKind.Increase && _variables[box.Variable].Per != ScriptPer.Run)
                {
                    Say(box.Label, "A surface is calculated for every point by itself, so it cannot change something that all of them have.", "A variable with \"per\":\"run\" can be changed.");
                }

                if (box is { Kind: CheckedKind.Operation, Operation: ScriptOperation.Chance or ScriptOperation.Random })
                {
                    Say(box.Label, "There is no chance in a surface: the same point has to look the same every time.", "\"noise\" gives every place its own number.");
                }

                if (box is { Kind: CheckedKind.Operation, Operation: ScriptOperation.Image } && box.Inputs[0].Value is not CheckedValue.Typed { Value: string { Length: > 0 } })
                {
                    Say(box.Label, "The file of a picture has to be typed, because it is read before.", "Set \"file\" to something like \"textures/wood.png\".");
                }

                if (box.Kind == CheckedKind.Call && seen.Add(box.Function))
                {
                    waiting.Enqueue(box.Function);
                }
            }
        }
    }

    private void Follow(CheckedEvent one, CheckedBox box)
    {
        if (box is { Kind: CheckedKind.Operation, Operation: ScriptOperation.Image })
        {
            Say(box.Label, "Only a surface can look into a picture.", $"A script with a box \"{ScriptKinds.Surface}\" is a material.");
        }

        foreach (var input in box.Inputs)
        {
            if (IsOwn(input.Value) && one.Each != (input.Value.Type == ScriptTypes.Cell ? ScriptEach.Cell : ScriptEach.Block))
            {
                if (input.Value.Type == ScriptTypes.Block && one.Grows.IsEmpty)
                {
                    _needsObject ??= box.Label; // The object that the script is on.
                    continue;
                }

                Say(box.Label, $"It does not say which {input.Value.Type}, and \"{one.Name}\" does not run for one.", $"Lead a wire to \"{input.Name}\", or use an event for every {input.Value.Type}.");
            }
        }

        if (box.Kind == CheckedKind.Set && one.Each != ScriptEach.Once && _variables[box.Variable].Per == ScriptPer.Script)
        {
            Say(box.Label, $"\"{one.Name}\" runs for many at the same time, so it would be left to chance what \"{_variables[box.Variable].Name}\" is in the end.",
                $"\"{ScriptKinds.Increase}{_variables[box.Variable].Name}\" adds up what all of them want. Or set it in an event that runs once.");
        }
    }

    private static bool IsOwn(CheckedValue value)
    {
        return value is CheckedValue.Own { OrNone: false };
    }

    // ---------------------------------------------------------------------------------------------------------

    /// <summary>What was probably meant, or null.</summary>
    private static string? Similar(string word, IEnumerable<string> known, bool all = false)
    {
        var names = known.Distinct().ToList();
        var near = names.Select(name => (name, Distance: Steps(word.ToUpperInvariant(), name.ToUpperInvariant()))).Where(pair => pair.Distance <= Math.Max(2, word.Length / 3))
            .OrderBy(pair => pair.Distance).ThenBy(pair => pair.name, StringComparer.Ordinal).Take(3).Select(pair => $"\"{pair.name}\"").ToList();
        return near.Count > 0 ? $"Did you mean {string.Join(" or ", near)}?"
            : all && names.Count is > 0 and <= 20 ? $"There {(names.Count == 1 ? "is" : "are")} {string.Join(", ", names)}." : null;
    }

    /// <summary>How many letters are different.</summary>
    private static int Steps(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var (corner, before) = (row[0], i);
            row[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                before = Math.Min(Math.Min(before, row[j]) + 1, corner + (a[i - 1] == b[j - 1] ? 0 : 1));
                (corner, row[j]) = (row[j], before);
            }
        }

        return row[^1];
    }

    private enum TypeState
    {
        Open,
        Working,
        Done,
        Wrong
    }

    /// <summary>A script: this one, or another one with functions that are used here.</summary>
    private sealed class Unit(string path, ScriptDocument script, string prefix)
    {
        public string Path => path;

        public ScriptDocument Script => script;

        /// <summary>In front of its names. Empty for the script itself.</summary>
        public string Prefix => prefix;

        public bool IsLookedAt
        {
            get;
            set;
        }

        public Dictionary<string, int> Variables
        {
            get;
        } = new(StringComparer.Ordinal);

        /// <summary>Its boxes by the function they are in.</summary>
        public Dictionary<string, Dictionary<string, BoxState>> Groups
        {
            get;
        } = new(StringComparer.Ordinal);

        public Dictionary<string, BoxState> In(string function)
        {
            if (!Groups.TryGetValue(function, out var group))
            {
                Groups.Add(function, group = new Dictionary<string, BoxState>(StringComparer.Ordinal));
            }

            return group;
        }
    }

    private sealed class BuiltFunction(Unit unit, ScriptFunction function)
    {
        public Unit Unit => unit;

        public ScriptFunction Function => function;

        public ImmutableArray<CheckedOutput> Takes
        {
            get;
            init;
        }

        public ImmutableArray<CheckedOutput> Gives
        {
            get;
            init;
        }

        public bool OnlyCalculates
        {
            get;
            set;
        }

        public CheckedBody? Body
        {
            get;
            set;
        }
    }

    private sealed record InputState(ScriptInput Input)
    {
        public required ScriptType Type
        {
            get;
            init;
        }

        public object? Typed
        {
            get;
            init;
        }

        public BoxState? From
        {
            get;
            init;
        }

        public ScriptType? FromType
        {
            get;
            init;
        }

        public int Output
        {
            get;
            init;
        }

        public bool CanBeNone
        {
            get;
            init;
        }

        public bool IsOwn
        {
            get;
            init;
        }

        public CheckedValue? Special
        {
            get;
            init;
        }
    }

    private sealed class BoxState(Unit unit, ScriptBox box)
    {
        public Unit Unit => unit;

        public ScriptBox Box => box;

        public string Label
        {
            get;
        } = unit.Prefix + (box.In.Length == 0 ? "" : box.In + "/") + box.Name;

        /// <summary>Whether it was found out what it is.</summary>
        public bool IsKnown
        {
            get;
            private set;
        }

        public CheckedKind Kind
        {
            get;
            set;
        }

        public ScriptOperation Operation
        {
            get;
            set;
        }

        public BoxMethod? Method
        {
            get;
            set;
        }

        /// <summary>For a box of the language itself that is a method: which one, and what else it gets that nobody sees.</summary>
        public (System.Reflection.MethodInfo Method, CheckedInput Hidden)? Direct
        {
            get;
            set;
        }

        public int Function
        {
            get;
            set;
        } = -1;

        public int Variable
        {
            get;
            set;
        } = -1;

        public ImmutableArray<ScriptInput> Inputs
        {
            get;
            private set;
        } = [];

        public ImmutableArray<ScriptPin> Outputs
        {
            get;
            private set;
        } = [];

        public ImmutableArray<string> Then
        {
            get;
            private set;
        } = [];

        /// <summary>Whether a white wire can lead to it.</summary>
        public bool Acts
        {
            get;
            private set;
        }

        public Dictionary<string, (BoxState Box, int Output)> From
        {
            get;
        } = new(StringComparer.Ordinal);

        /// <summary>By the white outputs. Null where nothing comes.</summary>
        public BoxState?[] Next
        {
            get;
            private set;
        } = [];

        public TypeState Types
        {
            get;
            set;
        }

        public ScriptType? Any
        {
            get;
            set;
        }

        public ImmutableArray<CheckedOutput> OutputTypes
        {
            get;
            set;
        } = [];

        public ImmutableArray<InputState> Values
        {
            get;
            set;
        } = [];

        public bool IsReached
        {
            get;
            set;
        }

        public void SetPins(ImmutableArray<ScriptInput> inputs, ImmutableArray<ScriptPin> outputs, IReadOnlyList<string> then, bool acts)
        {
            (Inputs, Outputs, Then, Acts) = (inputs, outputs, [.. then], acts);
            Next = new BoxState?[then.Count];
            IsKnown = true;
        }
    }
}
