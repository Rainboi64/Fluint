//
// ScriptEdits.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;
using Fluint.Layer.UI.Nodes;

namespace Fluint.Scripts.Editor;

/// <summary>What each <see cref="ScriptChange" /> does to a script.</summary>
/// <remarks>
///     A script that is not whole yet is fine: an input without a value, a box that nothing leads to. Refused is only what is a mistake in itself, such as
///     a wire that does not fit. Which types the pins have is not decided here: the check that comes before every run says it.
/// </remarks>
internal sealed class ScriptEdits(string path, ScriptDrawing drawing, IReadOnlyList<ScriptBoxInfo> boxes, IScriptRunner runner, IScriptFormat format, ScriptGraphs graphs)
{
    private (ScriptDocument Script, ScriptReading Reading) _known = (drawing.Script, drawing.Reading);

    /// <summary>What other scripts have to follow.</summary>
    public List<RenamedElsewhere> Elsewhere { get; } = [];

    public ScriptDocument Apply(ScriptDocument script, ScriptChange change)
    {
        return change switch
        {
            AddScriptBox add => Add(script, add),
            RemoveScriptBox remove => Remove(script, remove),
            MoveScriptBox move => Replace(Placed(script, move.In), Need(script, move.In, move.Name) with { Position = Finite(move.At) }),
            RenameScriptBox rename => Rename(script, rename),
            SetScriptBox set => Set(script, set),
            ConnectScript connect => Connect(script, connect.In, WireOf(script, connect.In, connect.From, connect.To)),
            CutScript cut => Cut(script, cut.In, WireOf(script, cut.In, cut.From, cut.To)),
            AddScriptVariable add => Add(script, add),
            SetScriptVariable set => Set(script, set),
            RenameScriptVariable rename => Rename(script, rename),
            RemoveScriptVariable remove => script with { Variables = script.Variables.Remove(Variable(script, remove.Name)) },
            AddScriptFunction add => Add(script, add),
            SetScriptFunction set => Set(script, set),
            RenameScriptFunction rename => Rename(script, rename),
            RenameScriptPin rename => Rename(script, rename),
            RemoveScriptFunction remove => Remove(script, Function(script, remove.Name)),
            RenamedElsewhere rename => Follow(script, rename),
            GatherScript gather => new Gathering(this).Run(script, gather),
            AddScriptNote add => Add(script, add),
            SetScriptNote set => Set(script, set),
            RemoveScriptNote remove => script with { Notes = script.Notes.Remove(Note(script, remove.In, remove.Name)) },
            SetScript set => Set(script, set),
            TidyScript tidy => Tidy(script, tidy.In),
            PasteScript paste => Paste(script, paste),
            _ => throw new LevelEditException("invalid_change", $"{change?.GetType().Name ?? "Nothing"} is no change of a script.")
        };
    }

    // ---------------------------------------------------------------------------------------------------------
    // Wires
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>A wire as the drawing has it: the pin of a white one is <c>@</c> and the name of the way out.</summary>
    public static Wire WireOf(NodeEnd from, NodeEnd to)
    {
        var isOrder = to.Pin == ScriptGraphs.OrderPin;
        return new Wire(from.Box, from.Pin.StartsWith('@') ? from.Pin[1..] : from.Pin, to.Box, isOrder ? "" : to.Pin, isOrder);
    }

    /// <summary>A wire as a command has it.</summary>
    private Wire WireOf(ScriptDocument script, string function, string from, string to)
    {
        var ((box, output), (target, input)) = (EndOf(from), EndOf(to));
        var isOrder = !to.Contains('.', StringComparison.Ordinal);
        var source = Need(script, function, box);
        Need(script, function, target);
        if (output.Length == 0 && Read(script).PinsOf(source) is { } pins)
        {
            if (!isOrder && pins.Outputs.Count > 1)
            {
                throw new LevelEditException("invalid_wire", $"\"{box}\" gives more than one thing, and it was not said which.", $"It has {Listed(pins.Outputs.Select(pin => $"{box}.{pin.Name}"))}.");
            }

            if (isOrder && pins.Then.Count > 0 && !pins.Then.Contains(""))
            {
                throw new LevelEditException("invalid_wire", $"\"{box}\" has more than one way out, and it was not said which.", $"It has {Listed(pins.Then.Select(then => $"{box}.{then}"))}.");
            }
        }

        return new Wire(box, output, target, input, isOrder);

        static (string, string) EndOf(string end)
        {
            var dot = end?.IndexOf('.', StringComparison.Ordinal) ?? throw new LevelEditException("invalid_wire", "A wire needs both ends.");
            return dot < 0 ? (end, "") : (end[..dot], end[(dot + 1)..]);
        }
    }

    /// <summary>Why a wire cannot be laid, or null.</summary>
    public ScriptProblem? WhyNot(ScriptDocument script, string function, Wire wire)
    {
        var reading = Read(script);
        if (Find(script, function, wire.From) is not { } source || Find(script, function, wire.To) is not { } target)
        {
            return new ScriptProblem("", $"There is no box \"{(Find(script, function, wire.From) == null ? wire.From : wire.To)}\" here.");
        }

        if (reading.PinsOf(source) is not { } gives || reading.PinsOf(target) is not { } takes)
        {
            var unknown = reading.PinsOf(source) == null ? source : target;
            return new ScriptProblem(unknown.Name, $"Nobody knows the pins of \"{unknown.Name}\", because there is no box \"{unknown.Kind}\".", "Its module may be missing.");
        }

        if (wire.IsOrder)
        {
            return !gives.Then.Contains(wire.Output) ? new ScriptProblem(source.Name, gives.Then.Count == 0 ? $"Nothing can come after \"{source.Name}\"." : $"\"{source.Name}\" has no way out \"{wire.Output}\".",
                    gives.Then.Count == 0 ? "It only works something out, or it ends the function." : $"It has {Listed(gives.Then.Select(then => then.Length == 0 ? "one without a name" : then))}.")
                : !takes.Acts ? new ScriptProblem(target.Name, takes.Begins ? $"\"{target.Name}\" is where something begins, so nothing comes before it." : $"\"{target.Name}\" only works something out. It is asked whenever its value is needed.")
                : Leads(script, function, wire.To, wire.From) ? new ScriptProblem(target.Name, "It would go around in a circle.", "Use Repeat, Repeat while or For each to do something several times.")
                : null;
        }

        var output = wire.Output.Length == 0 && gives.Outputs.Count == 1 ? gives.Outputs[0] : gives.Outputs.FirstOrDefault(pin => pin.Name == wire.Output);
        if (output == null)
        {
            return new ScriptProblem(source.Name, $"\"{source.Name}\" has no output \"{wire.Output}\".", gives.Outputs.Count == 0 ? "It gives nothing." : $"It has {Listed(gives.Outputs.Select(pin => pin.Name))}.");
        }

        if (takes.Inputs.FirstOrDefault(pin => pin.Name == wire.Input) is not { } input)
        {
            return new ScriptProblem(target.Name, $"\"{target.Name}\" has no input \"{wire.Input}\".", takes.Inputs.Count == 0 ? "It takes nothing." : $"It has {Listed(takes.Inputs.Select(pin => pin.Name))}.");
        }

        if (input.Choices != null || input.Type == ScriptInput.CellVariable)
        {
            return new ScriptProblem(target.Name, "No wire can lead here.", "It is chosen from a list.");
        }

        if (Needs(script, function, wire.From, wire.To))
        {
            return new ScriptProblem(target.Name, "Its value would go around in a circle.", "Keep something of the last round in a variable.");
        }

        var (from, to) = (ScriptTypes.Find(output.Type), ScriptTypes.Find(input.Type));
        if (from == null)
        {
            return null; // Not known yet, so nothing can be said against it.
        }

        // One that takes anything has the type of what is there already. Only a look at all of it together can say whether both fit.
        if (to == null || IsOpen(target, wire.Input))
        {
            var after = Read(Laid(script, function, wire), false);
            var label = ScriptReading.LabelOf(function, target.Name);
            var known = reading.Problems.ToHashSet();
            return after.PinsOf(target) is { } pins && pins.Inputs.First(pin => pin.Name == wire.Input).Type is ScriptInput.Any or ScriptInput.ListOfAny
                ? after.Problems.FirstOrDefault(problem => problem.IsError && problem.Box == label && !known.Contains(problem))
                : null;
        }

        return ScriptTypes.Fits(from, to) ? null
            : new ScriptProblem(target.Name, $"This needs a {to}, and that is a {from}.",
                to == ScriptTypes.Truth && from.IsNumber ? "Compare it first, for example with More than."
                : to.IsNumber && from == ScriptTypes.Place ? "Parts of place has its three numbers."
                : to.IsNumber && from == ScriptTypes.Color ? "Parts of color has its three numbers." : null);
    }

    /// <summary>Whether an input can be anything, whatever it is at the moment.</summary>
    private bool IsOpen(ScriptBox box, string input)
    {
        return boxes.FirstOrDefault(info => info.Name == box.Kind)?.Inputs.FirstOrDefault(pin => pin.Name == input)?.Type is ScriptInput.Any or ScriptInput.ListOfAny;
    }

    private static bool Leads(ScriptDocument script, string function, string from, string to)
    {
        return Reaches(from, to, box => box.Then.Select(step => step.Box), script, function);
    }

    private static bool Needs(ScriptDocument script, string function, string box, string other)
    {
        return Reaches(box, other, one => one.From.Select(wire => wire.Box), script, function);
    }

    private static bool Reaches(string from, string to, Func<ScriptBox, IEnumerable<string>> next, ScriptDocument script, string function)
    {
        var group = script.Boxes.Where(box => box.In == function).ToDictionary(box => box.Name, StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal) { from };
        var open = new Stack<string>([from]);
        while (open.TryPop(out var name))
        {
            if (name == to)
            {
                return true;
            }

            foreach (var other in group.TryGetValue(name, out var box) ? next(box).Where(seen.Add) : [])
            {
                open.Push(other);
            }
        }

        return false;
    }

    private ScriptDocument Connect(ScriptDocument script, string function, Wire wire)
    {
        return WhyNot(script, function, wire) is { } problem ? throw Refused(problem) : Laid(script, function, wire);
    }

    private ScriptDocument Laid(ScriptDocument script, string function, Wire wire)
    {
        if (wire.IsOrder)
        {
            var source = Need(script, function, wire.From);
            return Replace(script, source with { Then = Sorted(source.Then.RemoveAll(step => step.Output == wire.Output).Add(new ScriptStep(wire.Output, wire.To))) });
        }

        var target = Need(script, function, wire.To);
        // The file says which output only when there are several.
        var output = Read(script).PinsOf(Need(script, function, wire.From)) is { Outputs.Count: 1 } ? "" : wire.Output;
        return Replace(script, target with { Set = target.Set.Without(wire.Input), From = Sorted(target.From.RemoveAll(known => known.Input == wire.Input).Add(new ScriptWire(wire.Input, wire.From, output))) });
    }

    private static ScriptDocument Cut(ScriptDocument script, string function, Wire wire)
    {
        if (wire.IsOrder)
        {
            var source = Need(script, function, wire.From);
            var steps = source.Then.RemoveAll(step => step.Output == wire.Output && step.Box == wire.To);
            return steps.Length < source.Then.Length ? Replace(script, source with { Then = steps })
                : throw new LevelEditException("unknown_wire", $"No white wire leads from \"{wire.From}\"{(wire.Output.Length == 0 ? "" : $" ({wire.Output})")} to \"{wire.To}\".");
        }

        var target = Need(script, function, wire.To);
        var wires = target.From.RemoveAll(known => known.Input == wire.Input && known.Box == wire.From && (known.Output == wire.Output || known.Output.Length == 0 || wire.Output.Length == 0));
        return wires.Length < target.From.Length ? Replace(script, target with { From = wires })
            : throw new LevelEditException("unknown_wire", $"No wire leads from \"{wire.From}\" to {wire.To}.{wire.Input}.",
                target.From.Length == 0 ? $"None leads to \"{wire.To}\"." : $"To \"{wire.To}\" there are {Listed(target.From.Select(known => $"{known.Box}{(known.Output.Length == 0 ? "" : ".")}{known.Output} → {known.Input}"))}.");
    }

    // ---------------------------------------------------------------------------------------------------------
    // Boxes
    // ---------------------------------------------------------------------------------------------------------

    private ScriptDocument Add(ScriptDocument script, AddScriptBox add)
    {
        CheckFunction(script, add.In);
        var kind = add.Box?.Trim() ?? "";
        CheckKind(script, add.In, kind);
        var name = add.Name?.Trim() ?? ScriptNames.For(script, add.In, kind);
        CheckName(script, add.In, name);
        script = Placed(script, add.In);
        var next = script with { Boxes = script.Boxes.Add(new ScriptBox(name, add.In, kind, PropertyMap.Empty, [], [], Finite(add.At ?? FreePlace(script, add.In)))) };
        return add.Set is { Count: > 0 } set ? Set(next, new SetScriptBox(name, set, null, add.In)) : next;
    }

    private void CheckKind(ScriptDocument script, string function, string kind)
    {
        if (ScriptKinds.VariableOf(kind) is { } variable)
        {
            Variable(script, variable);
        }
        else if (kind.StartsWith(ScriptKinds.Call, StringComparison.Ordinal))
        {
            Function(script, kind[ScriptKinds.Call.Length..]);
        }
        else if (ScriptKinds.PropertyOf(kind) is { Length: > 0 })
        {
            // Which properties there are changes with the modules, so the check says it at the box.
        }
        else if (kind is ScriptKinds.Function or ScriptKinds.Return)
        {
            if (function.Length == 0)
            {
                throw new LevelEditException("does_not_fit", $"\"{kind}\" belongs into a function.");
            }

            if (kind == ScriptKinds.Function && script.Boxes.Any(box => box.In == function && box.Kind == kind))
            {
                throw new LevelEditException("does_not_fit", $"The function \"{function}\" has a beginning already.");
            }
        }
        else if (boxes.FirstOrDefault(info => info.Name == kind) is not { } info)
        {
            var words = kind.Split('-', ' ', '_', ':').Where(word => word.Length > 2).ToList();
            var similar = boxes.Select(box => box.Name).Where(name => words.Exists(word => name.Contains(word, StringComparison.OrdinalIgnoreCase))).ToList();
            throw new LevelEditException("unknown_box", $"There is no box \"{kind}\".", similar.Count > 0 ? $"Did you mean {Listed(similar)}?" : "script-boxes lists what there is.");
        }
        else if (info.IsEvent && function.Length > 0)
        {
            throw new LevelEditException("does_not_fit", "An event cannot be in a function.", "Let the event call the function.");
        }
    }

    private static ScriptDocument Remove(ScriptDocument script, RemoveScriptBox remove)
    {
        var gone = Need(script, remove.In, remove.Name);
        return gone.Kind == ScriptKinds.Function ? throw new LevelEditException("does_not_fit", $"\"{gone.Name}\" is where the function begins, so it stays.", "remove_function takes the whole function away.")
            : script with
            {
                Boxes =
                [
                    .. script.Boxes.Where(box => box != gone).Select(box => box.In != remove.In ? box
                        : box with { From = box.From.RemoveAll(wire => wire.Box == gone.Name), Then = box.Then.RemoveAll(step => step.Box == gone.Name) })
                ]
            };
    }

    private static ScriptDocument Rename(ScriptDocument script, RenameScriptBox rename)
    {
        var (box, to) = (Need(script, rename.In, rename.Name), rename.To?.Trim() ?? "");
        if (to == box.Name)
        {
            return script;
        }

        CheckName(script, rename.In, to);
        return Renamed(script, rename.In, box.Name, to);
    }

    private static ScriptDocument Renamed(ScriptDocument script, string function, string name, string to)
    {
        return script with
        {
            Boxes =
            [
                .. script.Boxes.Select(box => box.In != function ? box : box with
                {
                    Name = box.Name == name ? to : box.Name,
                    From = [.. box.From.Select(wire => wire.Box == name ? wire with { Box = to } : wire)],
                    Then = [.. box.Then.Select(step => step.Box == name ? step with { Box = to } : step)]
                })
            ]
        };
    }

    private ScriptDocument Set(ScriptDocument script, SetScriptBox set)
    {
        var box = Need(script, set.In, set.Name);
        var pins = Read(script).PinsOf(box);
        foreach (var (name, json) in set.Set ?? PropertyMap.Empty)
        {
            if (pins != null)
            {
                var input = pins.Inputs.FirstOrDefault(pin => pin.Name == name) ?? throw new LevelEditException("no_input", $"\"{box.Name}\" has no input \"{name}\".",
                    pins.Inputs.Count == 0 ? "It takes nothing." : $"It has {Listed(pins.Inputs.Select(pin => pin.Name))}.");
                Check(input, json, IsOpen(box, name));
            }

            box = box with { Set = box.Set.With(name, json), From = box.From.RemoveAll(wire => wire.Input == name) };
        }

        return Replace(script, box with { Set = (set.Unset ?? []).Aggregate(box.Set, (map, name) => map.Without(name)) });
    }

    /// <summary>Whether something can be typed there.</summary>
    private static void Check(ScriptInput input, string json, bool isOpen)
    {
        if (input.Choices is { } choices && !choices.Contains(ScriptTypes.Read(ScriptTypes.Text, json) as string ?? ""))
        {
            throw new LevelEditException("invalid_value", $"The input \"{input.Name}\" cannot be {json}.", $"It is one of {Listed(choices)}.");
        }

        if (input.Choices == null && !isOpen && ScriptTypes.Find(input.Type) is { } type)
        {
            CheckValue($"The input \"{input.Name}\"", type, json, input.Min, input.Max);
        }
    }

    private static void CheckValue(string what, ScriptType type, string json, double? least, double? most)
    {
        var value = type.CanBeTyped ? ScriptTypes.Read(type, json) : null;
        var number = value is double or int ? Convert.ToDouble(value, CultureInfo.InvariantCulture) : 0;
        if (value == null || number < least || number > most)
        {
            var range = string.Create(CultureInfo.InvariantCulture, $"{(least == null ? "" : $" of at least {least}")}{(most == null ? "" : least == null ? $" of at most {most}" : $" and at most {most}")}");
            throw new LevelEditException("invalid_value", $"{what} cannot be {(json.Length > 40 ? json[..40] + "…" : json)}.", $"It has to be {type.Expected}{range}.");
        }
    }

    private ScriptDocument Paste(ScriptDocument script, PasteScript paste)
    {
        CheckFunction(script, paste.In);
        var piece = paste.Piece;
        script = Placed(script, paste.In) with { Variables = [.. script.Variables, .. piece.Variables.Where(variable => script.Variables.All(known => known.Name != variable.Name))] };
        var corner = piece.Boxes.Select(box => box.Position).Concat(piece.Notes.Select(note => note.Position)).Aggregate(Vector2.Min);
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in piece.Boxes.Select(box => box.Name).Concat(piece.Notes.Select(note => note.Name)).Distinct())
        {
            names[name] = ScriptNames.Free(name, taken => ScriptNames.IsTaken(script, paste.In, taken) || names.ContainsValue(taken));
        }

        foreach (var box in piece.Boxes.Where(box => paste.In.Length > 0 ? boxes.Any(info => info.Name == box.Kind && info.IsEvent) : box.Kind == ScriptKinds.Return))
        {
            throw new LevelEditException("does_not_fit", $"\"{box.Name}\" cannot be here.", paste.In.Length > 0 ? "An event cannot be in a function." : "What gives something back belongs into a function.");
        }

        return script with
        {
            Boxes =
            [
                .. script.Boxes, .. piece.Boxes.Select(box => box with
                {
                    Name = names[box.Name], In = paste.In, Position = Finite(box.Position - corner + paste.At),
                    From = [.. box.From.Select(wire => wire with { Box = names[wire.Box] })], Then = [.. box.Then.Select(step => step with { Box = names[step.Box] })]
                })
            ],
            Notes = [.. script.Notes, .. piece.Notes.Select(note => note with { Name = names[note.Name], In = paste.In, Position = Finite(note.Position - corner + paste.At) })]
        };
    }

    // ---------------------------------------------------------------------------------------------------------
    // Variables
    // ---------------------------------------------------------------------------------------------------------

    private static ScriptDocument Add(ScriptDocument script, AddScriptVariable add)
    {
        var name = add.Name?.Trim() ?? "";
        CheckName(name, "a variable", script.Variables.Any(known => known.Name == name));
        return With(script, null, new ScriptVariable(name, add.Type, add.Per, JsonOf(add.Default)) { IsShared = add.Shared, IsSetting = add.Setting, Min = add.Min, Max = add.Max, About = add.About ?? "" });
    }

    private static ScriptDocument Set(ScriptDocument script, SetScriptVariable set)
    {
        var old = Variable(script, set.Name);
        var unset = set.Unset ?? [];
        var next = old with
        {
            Type = set.Type ?? old.Type, Per = set.Per ?? old.Per, IsShared = set.Shared ?? old.IsShared, Default = unset.Contains("default") ? null : JsonOf(set.Default) ?? old.Default, IsSetting = set.Setting ?? old.IsSetting,
            Min = unset.Contains("min") ? null : set.Min ?? old.Min, Max = unset.Contains("max") ? null : set.Max ?? old.Max, About = set.About ?? old.About
        };
        if (next.Type != old.Type && ScriptTypes.Find(next.Type) is { } type)
        {
            // What belonged to the old type goes with it, so that one change is enough.
            next = next with
            {
                Default = set.Default == null && next.Default is { } json && (!type.CanBeTyped || ScriptTypes.Read(type, json) == null) ? null : next.Default,
                Min = type.IsNumber ? next.Min : set.Min, Max = type.IsNumber ? next.Max : set.Max, IsSetting = type.CanBeTyped && next.IsSetting
            };
        }

        // The same for what a setting cannot be, and for one that is new each time and so cannot belong to the level.
        next = next with { IsSetting = next.IsSetting && (set.Setting == true || (set.Shared != true && set.Per is null or ScriptPer.Script)) };
        return With(script, old, next with { IsShared = next.IsShared && (set.Shared == true || (set.Setting != true && set.Per != ScriptPer.Run)) });
    }

    private static ScriptDocument With(ScriptDocument script, ScriptVariable? old, ScriptVariable next)
    {
        var type = ScriptTypes.Find(next.Type) ?? throw new LevelEditException("unknown_type", $"There is no type \"{next.Type}\".",
            $"There are {Listed(ScriptTypes.All.Select(known => known.Name))}, and lists such as \"list of number\".");
        if (next.Per == ScriptPer.Cell && !type.FitsInCell)
        {
            throw new LevelEditException("does_not_fit", $"A cell cannot have a {type}.", "It can have a truth, a whole number, or a number.");
        }

        if (next.IsShared && (next.Per == ScriptPer.Run || !type.CanBeTyped))
        {
            throw new LevelEditException("does_not_fit", $"\"{next.Name}\" cannot belong to the level.", next.Per == ScriptPer.Run ? "It is new each time something happens. The script or every cell can have it." : $"The level cannot have a {type}, only something that can be typed.");
        }

        if (next is { IsShared: true, IsSetting: true })
        {
            throw new LevelEditException("does_not_fit", $"\"{next.Name}\" cannot be a setting.", "It belongs to the level, so it is the same for every object.");
        }

        if (next.IsSetting && (next.Per != ScriptPer.Script || !type.CanBeTyped))
        {
            throw new LevelEditException("does_not_fit", $"\"{next.Name}\" cannot be a setting.", "A setting is one for the whole script, and something that can be typed.");
        }

        if (next.Min > next.Max || ((next.Min ?? next.Max) != null && !type.IsNumber))
        {
            throw new LevelEditException("invalid_value", type.IsNumber ? "The lowest it can be is above the highest." : "Only a number has a lowest and a highest value.");
        }

        if (next.Default is { } json && (old == null || old.Default != json || old.Min != next.Min || old.Max != next.Max))
        {
            CheckValue("What it starts with", type, json, next.Min, next.Max);
        }

        return script with { Variables = old == null ? script.Variables.Add(next) : script.Variables.Replace(old, next) };
    }

    private ScriptDocument Rename(ScriptDocument script, RenameScriptVariable rename)
    {
        var (variable, to) = (Variable(script, rename.Name), rename.To?.Trim() ?? "");
        if (to == variable.Name)
        {
            return script;
        }

        CheckName(to, "a variable", script.Variables.Any(known => known.Name == to));
        var reading = Read(script);
        return script with
        {
            Variables = script.Variables.Replace(variable, variable with { Name = to }),
            Boxes =
            [
                .. script.Boxes.Select(box => box with
                {
                    Kind = ScriptKinds.VariableOf(box.Kind) == variable.Name ? box.Kind[..^variable.Name.Length] + to : box.Kind,
                    Set = (reading.PinsOf(box)?.Inputs ?? []).Where(input => input.Type == ScriptInput.CellVariable && box.Set[input.Name] is { } json && ScriptTypes.Read(ScriptTypes.Text, json) is string name && name == variable.Name)
                        .Aggregate(box.Set, (map, input) => map.WithText(input.Name, to))
                })
            ]
        };
    }

    // ---------------------------------------------------------------------------------------------------------
    // Functions
    // ---------------------------------------------------------------------------------------------------------

    private static ScriptDocument Add(ScriptDocument script, AddScriptFunction add)
    {
        var name = add.Name?.Trim() ?? "";
        CheckName(name, "a function", script.Functions.Any(known => known.Name == name));
        return script with
        {
            Functions = script.Functions.Add(new ScriptFunction(name, PinsOf(add.Takes ?? []), PinsOf(add.Gives ?? [])) { About = add.About ?? "" }),
            Boxes = script.Boxes.Add(new ScriptBox("begin", name, ScriptKinds.Function, PropertyMap.Empty, [], [], Vector2.Zero))
        };
    }

    private static ScriptDocument Set(ScriptDocument script, SetScriptFunction set)
    {
        var old = Function(script, set.Name);
        var next = old with { Takes = set.Takes == null ? old.Takes : PinsOf(set.Takes), Gives = set.Gives == null ? old.Gives : PinsOf(set.Gives), About = set.About ?? old.About };
        // A wire that did not have to say which output it comes from, because there was only one, has to say it now.
        script = old.Takes.Length == 1 && next.Takes.Length > 1 ? Said(script, box => box.In == old.Name && box.Kind == ScriptKinds.Function, old.Takes[0].Name) : script;
        script = old.Gives.Length == 1 && next.Gives.Length > 1 ? Said(script, box => box.Kind == ScriptKinds.Call + old.Name, old.Gives[0].Name) : script;
        return script with { Functions = script.Functions.Replace(old, next) };

        static ScriptDocument Said(ScriptDocument script, Func<ScriptBox, bool> isIt, string output)
        {
            var sources = script.Boxes.Where(isIt).Select(box => (box.In, box.Name)).ToHashSet();
            return script with { Boxes = [.. script.Boxes.Select(box => box with { From = [.. box.From.Select(wire => wire.Output.Length == 0 && sources.Contains((box.In, wire.Box)) ? wire with { Output = output } : wire)] })] };
        }
    }

    private ScriptDocument Rename(ScriptDocument script, RenameScriptFunction rename)
    {
        var (function, to) = (Function(script, rename.Name), rename.To?.Trim() ?? "");
        if (to == function.Name)
        {
            return script;
        }

        CheckName(to, "a function", script.Functions.Any(known => known.Name == to));
        Elsewhere.Add(new RenamedElsewhere(path, $"{path}:{function.Name}", $"{path}:{to}", null));
        return script with
        {
            Functions = script.Functions.Replace(function, function with { Name = to }),
            Boxes = [.. script.Boxes.Select(box => box with { In = box.In == function.Name ? to : box.In, Kind = box.Kind == ScriptKinds.Call + function.Name ? ScriptKinds.Call + to : box.Kind })],
            Notes = [.. script.Notes.Select(note => note.In == function.Name ? note with { In = to } : note)]
        };
    }

    private ScriptDocument Rename(ScriptDocument script, RenameScriptPin rename)
    {
        var (function, to) = (Function(script, rename.Function), rename.To?.Trim() ?? "");
        var pins = function.Takes.Concat(function.Gives).Select(pin => pin.Name).ToList();
        if (!pins.Contains(rename.Name))
        {
            throw new LevelEditException("no_pin", $"\"{function.Name}\" neither takes nor gives \"{rename.Name}\".", pins.Count == 0 ? null : $"There are {Listed(pins)}.");
        }

        if (to == rename.Name)
        {
            return script;
        }

        CheckName(to, "a pin", pins.Contains(to));
        Elsewhere.Add(new RenamedElsewhere(path, $"{path}:{function.Name}", $"{path}:{function.Name}", (rename.Name, to)));
        var next = script with { Functions = script.Functions.Replace(function, function with { Takes = New(function.Takes), Gives = New(function.Gives) }) };
        next = PinRenamed(next, box => box.Kind == ScriptKinds.Call + function.Name, rename.Name, to);
        return PinRenamed(next, box => box.In == function.Name && box.Kind is ScriptKinds.Function or ScriptKinds.Return, rename.Name, to);

        ImmutableArray<ScriptPin> New(ImmutableArray<ScriptPin> list)
        {
            return [.. list.Select(pin => pin.Name == rename.Name ? pin with { Name = to } : pin)];
        }
    }

    /// <summary>Gives a pin of some boxes another name, with the values that were typed into it and the wires at it.</summary>
    private static ScriptDocument PinRenamed(ScriptDocument script, Func<ScriptBox, bool> isIt, string name, string to)
    {
        var those = script.Boxes.Where(isIt).Select(box => (box.In, box.Name)).ToHashSet();
        return script with
        {
            Boxes =
            [
                .. script.Boxes.Select(box =>
                {
                    var isOne = those.Contains((box.In, box.Name));
                    return box with
                    {
                        Set = isOne && box.Set[name] is { } json ? box.Set.Without(name).With(to, json) : box.Set,
                        From = Sorted([
                            .. box.From.Select(wire => wire with
                            {
                                Input = isOne && wire.Input == name ? to : wire.Input, Output = wire.Output == name && those.Contains((box.In, wire.Box)) ? to : wire.Output
                            })
                        ])
                    };
                })
            ]
        };
    }

    private static ScriptDocument Follow(ScriptDocument script, RenamedElsewhere rename)
    {
        bool IsIt(ScriptBox box)
        {
            return string.Equals(box.Kind, rename.Kind, StringComparison.OrdinalIgnoreCase);
        }

        return rename.Pin is { } pin ? PinRenamed(script, IsIt, pin.From, pin.To) : script with { Boxes = [.. script.Boxes.Select(box => IsIt(box) ? box with { Kind = rename.To } : box)] };
    }

    private static ScriptDocument Remove(ScriptDocument script, ScriptFunction function)
    {
        return script with
        {
            Functions = script.Functions.Remove(function), Boxes = [.. script.Boxes.Where(box => box.In != function.Name)], Notes = [.. script.Notes.Where(note => note.In != function.Name)]
        };
    }

    public static ImmutableArray<ScriptPin> PinsOf(IReadOnlyList<ScriptPinChange> pins)
    {
        var found = ImmutableArray.CreateBuilder<ScriptPin>();
        foreach (var pin in pins)
        {
            var name = pin.Name?.Trim() ?? "";
            CheckName(name, "a pin", found.Any(known => known.Name == name));
            var type = ScriptTypes.Find(pin.Type) ?? throw new LevelEditException("unknown_type", $"There is no type \"{pin.Type}\".", $"There are {Listed(ScriptTypes.All.Select(known => known.Name))}.");
            var json = JsonOf(pin.Default);
            if (json != null)
            {
                CheckValue($"What \"{name}\" is when nothing is said", type, json, null, null);
            }

            found.Add(new ScriptPin(name, type.Name, json, pin.About ?? ""));
        }

        return found.ToImmutable();
    }

    // ---------------------------------------------------------------------------------------------------------
    // The drawing, and the script itself
    // ---------------------------------------------------------------------------------------------------------

    private static ScriptDocument Add(ScriptDocument script, AddScriptNote add)
    {
        CheckFunction(script, add.In);
        var name = add.Name?.Trim() ?? ScriptNames.Free(script, add.In, "comment");
        CheckName(script, add.In, name);
        return script with { Notes = script.Notes.Add(new ScriptNote(name, add.In, add.Text ?? "", Finite(add.At), Sized(add.Size))) };
    }

    private static ScriptDocument Set(ScriptDocument script, SetScriptNote set)
    {
        var note = Note(script, set.In, set.Name);
        return script with
        {
            Notes = script.Notes.Replace(note, note with { Text = set.Text ?? note.Text, Position = set.At is { } at ? Finite(at) : note.Position, Size = set.Size is { } size ? Sized(size) : note.Size })
        };
    }

    private ScriptDocument Set(ScriptDocument script, SetScript set)
    {
        if (set.Beat is { } beat && beat is not (>= 0.000001 and <= 1e6))
        {
            throw new LevelEditException("invalid_beat", "The beat cannot be this long.", "It is the time between two beats in seconds, more than 0.");
        }

        var (grid, name) = set.Grid switch
        {
            null => (script.Grid, script.GridName),
            { ValueKind: JsonValueKind.False or JsonValueKind.Null } => (null, ""),
            { } wanted => ReadGrid(wanted)
        };
        return script with { About = set.About ?? script.About, Beat = set.Beat ?? script.Beat, Grid = grid, GridName = name };
    }

    /// <summary>A grid as it is written in the file. Only the format knows how, so it reads a file with nothing else in it.</summary>
    private (CellGridInfo? Grid, string Name) ReadGrid(JsonElement grid)
    {
        try
        {
            var read = format.Read(path, Encoding.UTF8.GetBytes($"{{\"fluint_script\":1,\"grid\":{JsonSerializer.Serialize(grid)}}}"));
            return (read.Grid, read.GridName);
        }
        catch (LevelEditException exception)
        {
            const string where = "Line 1: ";
            var start = exception.Message.IndexOf(where, StringComparison.Ordinal);
            throw new LevelEditException("invalid_grid", $"This cannot be the grid: {(start < 0 ? exception.Message : exception.Message[(start + where.Length)..])}",
                "It looks like {\"size\":[64,1,64],\"cell\":1,\"edge\":\"wrap\"}, or {\"name\":\"ground\"} for one of the level.");
        }
    }

    private ScriptDocument Tidy(ScriptDocument script, string function)
    {
        CheckFunction(script, function);
        var graph = graphs.Of(new ScriptDrawing(path, 0, script, Read(script)), function, null);
        var (places, shapes) = (NodeOrderly.Tidy(graph), NodeShape.Of(graph));
        var old = graph.Boxes.ToDictionary(box => box.Id, box => box.Position, StringComparer.Ordinal);
        return script with
        {
            Boxes = [.. script.Boxes.Select(box => box.In == function ? box with { Position = places[box.Name] } : box)],
            Notes =
            [
                .. script.Notes.Select(note =>
                {
                    // A comment goes along with the boxes that it is around.
                    var inside = note.In != function ? [] : shapes.Where(pair => (old[pair.Key] + pair.Value.Size / 2 - note.Position) is var middle && middle is { X: > 0, Y: > 0 } && middle.X < note.Size.X && middle.Y < note.Size.Y).ToList();
                    if (inside.Count == 0)
                    {
                        return note;
                    }

                    var from = inside.Select(pair => places[pair.Key]).Aggregate(Vector2.Min) - new Vector2(16, 34);
                    var to = inside.Select(pair => places[pair.Key] + pair.Value.Size).Aggregate(Vector2.Max) + new Vector2(16, 16);
                    return note with { Position = from, Size = to - from };
                })
            ]
        };
    }

    /// <summary>With places for all boxes, when the file says nothing about them. Otherwise the first box that is moved would be the only one with a place.</summary>
    private ScriptDocument Placed(ScriptDocument script, string function)
    {
        return ScriptGraphs.HasPlaces(script, function) ? script : Tidy(script, function);
    }

    private Vector2 FreePlace(ScriptDocument script, string function)
    {
        var shapes = NodeShape.Of(graphs.Of(new ScriptDrawing(path, 0, script, Read(script)), function, null));
        return shapes.Count == 0 ? Vector2.Zero : new Vector2(shapes.Values.Min(shape => shape.Box.Position.X), shapes.Values.Max(shape => shape.Box.Position.Y + shape.Size.Y) + 40);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Shared
    // ---------------------------------------------------------------------------------------------------------

    public ScriptReading Read(ScriptDocument script, bool keep = true)
    {
        if (ReferenceEquals(script, _known.Script))
        {
            return _known.Reading;
        }

        var reading = runner.Read(path, script);
        if (keep)
        {
            _known = (script, reading);
        }

        return reading;
    }

    private static void CheckName(ScriptDocument script, string function, string name)
    {
        CheckName(name, "a box", ScriptNames.IsTaken(script, function, name));
    }

    public static void CheckName(string name, string what, bool isTaken)
    {
        if (!ScriptBox.IsName(name))
        {
            throw new LevelEditException("invalid_name", $"\"{name}\" is no name for {what}.", "It has up to 100 letters, digits, spaces, - and _.");
        }

        if (isTaken)
        {
            throw new LevelEditException("name_taken", $"There is \"{name}\" already.", "Choose another name.");
        }
    }

    public static void CheckFunction(ScriptDocument script, string function)
    {
        if (function.Length > 0)
        {
            Function(script, function);
        }
    }

    public static ScriptBox? Find(ScriptDocument script, string function, string name)
    {
        return script.Boxes.FirstOrDefault(box => box.In == function && box.Name == name);
    }

    public static ScriptBox Need(ScriptDocument script, string function, string name)
    {
        return Find(script, function, name) ?? throw new LevelEditException("unknown_box", $"There is no box \"{name}\" {(function.Length == 0 ? "outside of functions" : $"in the function \"{function}\"")}.",
            script.Boxes.Where(box => box.In == function).Select(box => box.Name).ToList() is { Count: > 0 } names ? $"There are {Listed(names)}." : "There is none yet.");
    }

    private static ScriptVariable Variable(ScriptDocument script, string name)
    {
        return script.Variables.FirstOrDefault(variable => variable.Name == name) ?? throw new LevelEditException("unknown_variable", $"There is no variable \"{name}\".",
            script.Variables.Length == 0 ? "add_variable makes one." : $"There are {Listed(script.Variables.Select(variable => variable.Name))}.");
    }

    private static ScriptFunction Function(ScriptDocument script, string name)
    {
        return script.Functions.FirstOrDefault(function => function.Name == name) ?? throw new LevelEditException("unknown_function", $"There is no function \"{name}\".",
            script.Functions.Length == 0 ? "add_function makes one." : $"There are {Listed(script.Functions.Select(function => function.Name))}.");
    }

    private static ScriptNote Note(ScriptDocument script, string function, string name)
    {
        return script.Notes.FirstOrDefault(note => note.In == function && note.Name == name) ?? throw new LevelEditException("unknown_comment", $"There is no comment \"{name}\" here.");
    }

    private static ScriptDocument Replace(ScriptDocument script, ScriptBox box)
    {
        return script with { Boxes = [.. script.Boxes.Select(other => other.In == box.In && other.Name == box.Name ? box : other)] };
    }

    private static ImmutableArray<ScriptWire> Sorted(ImmutableArray<ScriptWire> wires)
    {
        return [.. wires.OrderBy(wire => wire.Input, StringComparer.Ordinal)];
    }

    private static ImmutableArray<ScriptStep> Sorted(ImmutableArray<ScriptStep> steps)
    {
        return [.. steps.OrderBy(step => step.Output, StringComparer.Ordinal)];
    }

    private static string? JsonOf(JsonElement? json)
    {
        return json is { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) } value ? value.GetRawText() : null;
    }

    private static Vector2 Finite(Vector2 at)
    {
        return float.IsFinite(at.X) && float.IsFinite(at.Y) ? at : throw new LevelEditException("invalid_place", "A place is two numbers.");
    }

    private static Vector2 Sized(Vector2 size)
    {
        return Finite(size) is { X: > 0, Y: > 0 } ? size : throw new LevelEditException("invalid_size", "A size is two numbers of more than 0.");
    }

    private static LevelEditException Refused(ScriptProblem problem)
    {
        return new LevelEditException("does_not_fit", problem.Box.Length > 0 ? $"{problem.Box}: {problem.Message}" : problem.Message, problem.Hint);
    }

    public static string Listed(IEnumerable<string> names)
    {
        var all = names.ToList();
        return string.Join(", ", all.Take(20)) + (all.Count > 20 ? ", …" : "");
    }

    /// <param name="From">The box it comes from.</param>
    /// <param name="Output">Which output, or empty for the only one.</param>
    /// <param name="To">The box it leads to.</param>
    /// <param name="Input">Which input. Empty for a white one.</param>
    /// <param name="IsOrder">Whether it is a white one.</param>
    public readonly record struct Wire(string From, string Output, string To, string Input, bool IsOrder);
}
