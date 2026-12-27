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
using Fluint.Layer.Levels;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Engine;

/// <summary>One check of one script. It goes on after a mistake, so that all of them are said at once.</summary>
/// <remarks>
///     First every box is looked at by itself: what it is, which wires and values it has, and which types follow. Then the boxes that
///     belong together are gathered, those of the surface and those of every function.
/// </remarks>
internal sealed class Checking(string path, ScriptDocument script, Func<string, ScriptDocument> load)
{
    private const int MostBoxes = 5000;

    private readonly List<BuiltFunction> _functions = [];
    private readonly List<ScriptProblem> _problems = [];
    private readonly HashSet<(string, string)> _said = [];
    private readonly Dictionary<string, Unit?> _units = new(StringComparer.Ordinal);
    private readonly List<CheckedVariable> _variables = [];
    private int _boxes;

    public CheckedScript? Run(out IReadOnlyList<ScriptProblem> problems)
    {
        problems = _problems;
        var isSurface = ScriptSurfaces.IsSurface(script);
        var unit = new Unit(path, isSurface ? WithPoint(script) : script, "");
        _units.Add(path, unit);
        AddVariables(unit);
        Look(unit);
        foreach (var function in script.Functions)
        {
            FunctionOf(unit, function.Name);
        }

        var surface = isSurface ? FunctionOf(unit, ScriptSurfaces.Function) : -1;
        BuildFunctions();
        SayWhatNeverRuns(unit);
        if (!isSurface && script.Functions.Length == 0)
        {
            Say("", "It has no surface and no function.", $"A material needs a box \"{ScriptKinds.Surface}\".", false);
        }

        if (_boxes > MostBoxes)
        {
            Say("", $"It has {_boxes} boxes with those of its functions. At most {MostBoxes} are allowed.");
        }

        if (HasErrors)
        {
            return null;
        }

        SayWhatCallsItself();
        foreach (var function in _functions)
        {
            Follow(function.Body!);
        }

        return HasErrors ? null : new CheckedScript
        {
            Path = path, Variables = [.. _variables], Surface = surface,
            Functions =
            [
                .. _functions.Select(function => new CheckedFunction(function.Unit.Prefix + function.Function.Name, function.Takes, function.Gives, function.Body!)
                {
                    OnlyCalculates = function.OnlyCalculates, Result = function.OnlyCalculates ? function.Body!.Boxes.Length - 1 : -1
                })
            ]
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
            pins[box.Label] = new ScriptBoxPins(box.Inputs.Select(input => input with { Type = NameOf(input.Type, box.Any) }).ToArray(),
                box.Outputs.Select(output => output with { Type = NameOf(output.Type, box.Any) }).ToArray(), box.Then.ToArray(), box.Acts)
            {
                Begins = box.Kind == CheckedKind.Function, About = ScriptOperations.Find(box.Box.Kind)?.About ?? ScriptSurfaces.Boxes.FirstOrDefault(known => known.Name == box.Box.Kind)?.About ?? ""
            };
        }

        return pins;
    }

    private static string NameOf(string type, ScriptType? any)
    {
        return any != null && type == ScriptInput.Any ? any.Name : type;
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

    private void AddVariables(Unit unit)
    {
        foreach (var variable in unit.Script.Variables)
        {
            var label = unit.Prefix + variable.Name;
            if (ScriptTypes.Find(variable.Type) is not { } type)
            {
                Say(label, $"The variable has the type \"{variable.Type}\", which there is not.", KnownTypes);
                continue;
            }

            if (variable.IsSetting && variable.Per != ScriptPer.Script)
            {
                Say(label, "It cannot be a setting.", "A setting is one for the whole script.");
            }

            if ((variable.Min ?? variable.Max) != null && !type.IsNumber)
            {
                Say(label, "Only a number has \"min\" and \"max\".");
            }

            var value = variable.Default == null ? type.Nothing : Typed(label, "its default", type, variable.Default, variable.Min, variable.Max) ?? type.Nothing;
            unit.Variables.Add(variable.Name, _variables.Count);
            _variables.Add(new CheckedVariable(label, type, variable.Per, value)
            {
                IsSetting = variable.IsSetting, Min = variable.Min, Max = variable.Max
            });
        }
    }

    private static string KnownTypes => $"There are {string.Join(", ", ScriptTypes.All.Select(type => type.Name))}.";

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
            AddVariables(unit);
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
            Say(label, "A function takes at most 12 things and gives at most 7.");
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

    // A graphics card cannot do that, and it is not known beforehand when it ends.
    private void SayWhatCallsItself()
    {
        var calls = _functions.Select(function => function.Body!.Boxes.Where(box => box.Kind == CheckedKind.Call).Select(box => box.Function).ToHashSet()).ToArray();
        for (var isNew = true; isNew;)
        {
            isNew = false;
            foreach (var some in calls)
            {
                var before = some.Count;
                some.UnionWith(some.SelectMany(other => calls[other]).ToList());
                isNew |= some.Count > before;
            }
        }

        for (var i = 0; i < _functions.Count; i++)
        {
            foreach (var box in _functions[i].Body!.Boxes.Where(box => box.Kind == CheckedKind.Call && (box.Function == i || calls[box.Function].Contains(i))))
            {
                Say(box.Label, $"The function \"{_functions[i].Function.Name}\" calls itself.", "Use \"repeat\" with a number.");
            }
        }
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
        else
        {
            Say(box.Label, $"There is no box \"{kind}\".", Similar(kind, ScriptBoxInfo.All.Select(known => known.Name)) ?? "script-boxes lists all there are.");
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
        box.SetPins([.. function.Function.Takes.Select(pin => new ScriptInput(pin.Name, pin.Type, pin.About) { Default = pin.Default, IsNeeded = pin.Default == null })],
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
        ScriptInput? value = box.Kind switch
        {
            CheckedKind.Set => new ScriptInput("to", type, "What it is then.") { IsNeeded = true },
            CheckedKind.Increase => new ScriptInput("by", type, "How much is added.") { Default = "1" },
            _ => null
        };
        box.SetPins(value == null ? [] : [value], box.Kind == CheckedKind.Get ? [new ScriptPin("value", type)] : [], box.Kind == CheckedKind.Get ? [] : [""], box.Kind != CheckedKind.Get);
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

            var output = wire.Output.Length == 0 && source.Outputs.Length == 1 ? 0 : Array.FindIndex([.. source.Outputs], pin => pin.Name == wire.Output);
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
                Say(box.Label, $"A white wire leads to \"{step.Box}\", but that {(next.Kind == CheckedKind.Function ? "is where something begins" : "only calculates")}.", "Lead it to a box that does something.");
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

    private static bool IsOpen(ScriptInput input)
    {
        return input.Type == ScriptInput.Any;
    }

    private static ScriptType TypeOf(string name, ScriptType? any)
    {
        return name == ScriptInput.Any ? any! : ScriptTypes.Find(name) ?? ScriptTypes.Number;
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
                // A colour is written as a text, and a whole number can be half of one as well.
                any ??= new[] { ScriptTypes.Truth, ScriptTypes.Number, ScriptTypes.Color, ScriptTypes.Place, ScriptTypes.Text }.FirstOrDefault(type => ScriptTypes.Read(type, json) != null);
                isWhole &= any != ScriptTypes.Whole || ScriptTypes.Read(ScriptTypes.Whole, json) != null;
            }
        }

        // A whole number and a half are both numbers.
        any = any == ScriptTypes.Whole && !isWhole ? ScriptTypes.Number : any;
        if (box.Kind == CheckedKind.Operation && box.Operation == ScriptOperation.Mix)
        {
            any = any == ScriptTypes.Whole ? ScriptTypes.Number : any;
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

        return any;
    }

    private InputState? ValueOf(BoxState box, ScriptInput input, ScriptType? any)
    {
        var json = box.Box.Set[input.Name];
        var hasWire = box.Box.From.Any(wire => wire.Input == input.Name);
        var type = TypeOf(input.Type, any);
        var state = new InputState(input) { Type = type };
        if (hasWire)
        {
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

        if ((json ?? input.Default) is { } text)
        {
            return Typed(box.Label, $"The input \"{input.Name}\"", type, text, input.Min, input.Max) is { } value ? state with { Typed = value } : null;
        }

        if (input.IsNeeded)
        {
            Say(box.Label, $"The input \"{input.Name}\" has nothing.", $"Set it to {type.Expected}, or lead a wire there.");
            return null;
        }

        return box.Operation is ScriptOperation.AllOf or ScriptOperation.AnyOf && box.Kind == CheckedKind.Operation ? null : state with { Typed = type.Nothing };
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

    /// <summary>Everything that can be reached from where a function begins.</summary>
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
                Say(at.Box.Label, $"The white wire to \"{next.Box.Name}\" leads back, so it would go around in a circle.", "Use \"repeat\" to do something several times.");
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
                continue;
            }

            if (source.Acts || source.Kind == CheckedKind.Function)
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
        return new CheckedBox(box.Box.Name, box.Label, box.Kind, InputsOf(box, index), box.OutputTypes,
            [.. box.Then.Select((name, output) => new CheckedStep(name, box.Next[output] is { } next ? index[next] : -1))])
        {
            Operation = box.Operation, Function = box.Function, Variable = box.Variable, OnlyCalculates = !box.Acts && box.Kind != CheckedKind.Function
        };
    }

    private static ImmutableArray<CheckedInput> InputsOf(BoxState box, Dictionary<BoxState, int> index)
    {
        return [.. box.Values.Select(value => new CheckedInput(value.Input.Name, ToValue(value, index)) { Min = value.Input.Min, Max = value.Input.Max })];
    }

    private static CheckedValue ToValue(InputState value, Dictionary<BoxState, int> index)
    {
        if (value.From == null)
        {
            return new CheckedValue.Typed(value.Type, value.Typed!);
        }

        var wire = new CheckedValue.Wire(value.FromType!, index[value.From], value.Output);
        return value.FromType == value.Type ? wire : new CheckedValue.Converted(value.Type, wire);
    }

    private void SayWhatNeverRuns(Unit unit)
    {
        foreach (var box in unit.Groups.Values.SelectMany(group => group.Values).Where(box => box is { IsKnown: true, Acts: true, IsReached: false }))
        {
            Say(box.Label, "Nothing leads to it, so it never runs.", "Lead a white wire there, or take it away.", false);
        }
    }

    // It is calculated for every point by itself, and nobody knows how often.
    private void Follow(CheckedBody body)
    {
        foreach (var box in body.Boxes)
        {
            if (box.Kind is CheckedKind.Set or CheckedKind.Increase && _variables[box.Variable].Per != ScriptPer.Run)
            {
                Say(box.Label, "A surface is calculated for every point by itself, so it cannot change something that all of them have.", "A variable with \"per\":\"run\" can be changed.");
            }

            if (box is { Kind: CheckedKind.Operation, Operation: ScriptOperation.Image } && box.Inputs[0].Value is not CheckedValue.Typed { Value: string { Length: > 0 } })
            {
                Say(box.Label, "The file of a picture has to be typed, because it is read before.", "Set \"file\" to something like \"textures/wood.png\".");
            }
        }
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
