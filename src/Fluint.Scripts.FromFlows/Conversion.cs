//
// Conversion.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Fluint.Layer.Levels;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.FromFlows;

/// <summary>What went along the wires of an old flow.</summary>
internal enum ThingKind
{
    Signal,
    Cell,
    Block,
    Place,
    Space
}

/// <summary>One thing on its way through the boxes, as the script knows it.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="It">The cell or the object, or where a space or a place is.</param>
internal sealed record Thing(ThingKind Kind, Value It)
{
    /// <summary>Whether it is the cell or the object that the event runs for. Then nobody has to say which.</summary>
    public bool IsOwn { get; init; }

    /// <summary>Where it is by now, when it was turned or taken further on the way.</summary>
    public Value? Moved { get; init; }

    public Value Place => Moved ?? It;

    public Value Number { get; init; }

    /// <summary>For a space: how large it is.</summary>
    public Value Wide { get; init; }

    public Value High { get; init; }

    public Value Deep { get; init; }
}

/// <summary>Draws a script that does what an old flow did.</summary>
/// <remarks>
///     In a flow things went along wires, all of them at once. In a script an event happens for one thing, and white wires say
///     what comes after what. So this follows one thing through the boxes and draws what happens to it. Where a wire led to
///     several boxes, one comes after the other: all of them still see what was before.
/// </remarks>
internal sealed partial class Conversion
{
    private const string Spread = "spread";

    private static readonly string[] Growing = ["grown-from", "along", "scatter"];

    private readonly Dictionary<string, OldBox> _boxes;
    private readonly Drawing _drawing = new();
    private readonly OldFlow _flow;
    private readonly HashSet<(string Box, OldWire Wire)> _onTime = [];
    private readonly Dictionary<(string Box, ThingKind Kind), string> _messages = [];
    private readonly Queue<Action> _later = new();
    private readonly List<OldFlowProblem> _problems = [];
    private readonly Dictionary<string, string> _layers = new(StringComparer.Ordinal);

    /// <param name="flow">Without other flows in it.</param>
    private Conversion(OldFlow flow)
    {
        _flow = flow;
        _boxes = flow.Boxes.ToDictionary(box => box.Name);
    }

    /// <param name="path">The flow.</param>
    /// <param name="content">What is in it.</param>
    /// <param name="read">Reads the flows that are in it, or gives null.</param>
    /// <param name="grownFrom">What living things of the project already grow from with it.</param>
    /// <returns>The script, and what could not be turned over.</returns>
    public static (ScriptDocument Script, IReadOnlyList<OldFlowProblem> Problems) Of(string path, byte[] content, Func<string, byte[]?> read, IEnumerable<StrokeKind> grownFrom)
    {
        var problems = new List<OldFlowProblem>();
        var flow = OldFlow.Read(path, content).Flat(inner => read(inner) is { } bytes ? OldFlow.Read(inner, bytes) : null, (box, text) => problems.Add(new OldFlowProblem(box, text)));
        if (flow.Boxes.Any(box => box.Node == "input") && !flow.Boxes.Any(box => box.Node is "start" or "clock" or "find" or "cells" or "pattern" || Growing.Contains(box.Node)))
        {
            throw new LevelEditException("only_a_part", $"\"{path}\" is only a part for other flows and does nothing by itself.", "They get its boxes when they are turned into scripts.");
        }

        var conversion = new Conversion(flow);
        var script = conversion.Draw(grownFrom);
        return (script, [.. problems.Concat(conversion._problems).Distinct()]);
    }

    private ScriptDocument Draw(IEnumerable<StrokeKind> grownFrom)
    {
        foreach (var (name, json) in _flow.Settings)
        {
            var type = json[0] switch
            {
                '"' => ScriptTypes.Text.Name,
                't' or 'f' => ScriptTypes.Truth.Name,
                _ => ScriptTypes.Number.Name
            };
            _drawing.Variables.Add(new ScriptVariable(name, type, Default: json) { IsSetting = true });
        }

        foreach (var layer in _flow.Grid?.Layers ?? [])
        {
            var name = layer.Name;
            while (_drawing.Variables.Exists(variable => variable.Name == name))
            {
                name += " here";
            }

            _layers.Add(layer.Name, name);
            _drawing.Variables.Add(new ScriptVariable(name, layer.Type == GridLayerType.Number ? ScriptTypes.Number.Name : ScriptTypes.Whole.Name, ScriptPer.Cell));
        }

        if (_boxes.Values.Any(box => Growing.Contains(box.Node)))
        {
            Grow([.. grownFrom]);
        }
        else
        {
            Play();
        }

        while (_later.TryDequeue(out var next))
        {
            next();
        }

        foreach (var box in _boxes.Values.Where(box => !_reached.Contains(box.Name)))
        {
            Say(box, "Nothing ever led to it, so it did nothing. It is not in the script.");
        }

        return _drawing.Finish(new ScriptDocument { About = _flow.About, Beat = _flow.Beat, Grid = _flow.Grid is { } grid ? grid with { Layers = [] } : null });
    }

    private readonly HashSet<string> _reached = new(StringComparer.Ordinal);

    private void Say(OldBox box, string text)
    {
        _problems.Add(new OldFlowProblem(box.Name, text));
    }

    private Part AddEvent()
    {
        var part = new Part("", _drawing);
        _drawing.Events.Add(part);
        return part;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Settings of boxes
    // ---------------------------------------------------------------------------------------------------------

    private static Value Number(OldBox box, string setting, double otherwise)
    {
        return box[setting] is not { } json ? otherwise : OldFlow.SettingOf(json) is { } name ? Value.OfVariable(name)
            : double.TryParse(json, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : otherwise;
    }

    private static Value Text(OldBox box, string setting, string otherwise = "")
    {
        return box[setting] is not { } json ? Value.Of(otherwise) : OldFlow.SettingOf(json) is { } name ? Value.OfVariable(name) : Value.Of(json[0] == '"' ? JsonSerializer.Deserialize<string>(json)! : json);
    }

    /// <summary>One that a script can only have typed: a choice, or whether something is so.</summary>
    private string Choice(OldBox box, string setting, string otherwise)
    {
        if (OldFlow.SettingOf(box[setting]) is { } name)
        {
            Say(box, $"\"{setting}\" came from the setting \"{name}\". In the script it is typed, with what the setting says now.");
            return Plain(_flow.Settings[name]) ?? otherwise;
        }

        return Plain(box[setting]) ?? otherwise;

        static string? Plain(string? json)
        {
            return json == null ? null : json[0] == '"' ? JsonSerializer.Deserialize<string>(json) : json;
        }
    }

    private bool IsSet(OldBox box, string setting, bool otherwise = false)
    {
        return Choice(box, setting, otherwise ? "true" : "false") == "true";
    }

    private static bool IsEmpty(Value text)
    {
        return text.IsTyped && text.Text is null or "";
    }

    // ---------------------------------------------------------------------------------------------------------
    // Along the wires
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Goes on with a thing that comes out of a box.</summary>
    private void Send(Part part, OldBox box, string port, Thing thing)
    {
        // Pieces first: the first one in a function is called like the function.
        foreach (var wire in box.Wires.Where(wire => wire.Port == port && !_onTime.Contains((box.Name, wire))).OrderBy(wire => _boxes.GetValueOrDefault(wire.To)?.Node == "piece" ? 0 : 1))
        {
            if (_boxes.TryGetValue(wire.To, out var next))
            {
                Enter(part, next, wire.ToPort, thing);
            }
        }
    }

    private void Enter(Part part, OldBox box, string port, Thing thing)
    {
        _reached.Add(box.Name);
        if (!part.Open.Add(box.Name))
        {
            Say(box, "Its wires led in a circle, and nothing on the way gave a new name or waited.");
            return;
        }

        try
        {
            if (thing.Kind == ThingKind.Space ? !Shape(part, box, thing) && !Decide(part, box, thing) : !Decide(part, box, thing) && !Handle(part, box, port, thing))
            {
                Say(box, Why(box));
            }
        }
        finally
        {
            part.Open.Remove(box.Name);
        }
    }

    private static string Why(OldBox box)
    {
        return box.Node switch
        {
            "count" => "It counted everything that came at once. In a script every thing goes its own way: add to a variable with \"increase\", and look at it in an \"after\" event.",
            "combine" => "It put two numbers of the same thing together. In a script one box can take both wires; which two that are has to be drawn by hand.",
            "blocks-to-cells" => "Scripts have no box that finds all cells that a block fills. \"cell-at\" finds the one that its middle is in.",
            "piece" or "size" or "split" or "slice" or "on" or "along" or "scatter" or "grown-from" => "It is for things that grow, and here something else came to it.",
            _ => $"There is no box in scripts for \"{box.Node}\" with what came to it. If it is a box of your own in C#, it can become one for scripts: a method with [ScriptBox]."
        };
    }

    /// <summary>The boxes that only look at the number of a thing. They are the same for all kinds.</summary>
    /// <returns>Whether it is one of them.</returns>
    private bool Decide(Part part, OldBox box, Thing thing)
    {
        switch (box.Node)
        {
            case "if":
                part.Choose(box.Name, Compared(part, box, thing), () => Send(part, box, "yes", thing), () => Send(part, box, "no", thing));
                return true;
            case "compare":
                Send(part, box, "out", thing with { Number = Value.Of(part.Calculate(box.Name, "choose", ("is", Compared(part, box, thing)), ("yes", 1), ("no", 0))) });
                return true;
            case "chance":
                part.Choose(box.Name, Value.Of(part.Calculate($"{box.Name} by chance", "chance", ("of", Number(box, "of", 0.5)))), () => Send(part, box, "yes", thing), () => Send(part, box, "no", thing));
                return true;
            case "random":
                var (from, to) = (Number(box, "from", 0), Number(box, "to", 1));
                var number = Value.Of(part.Calculate(box.Name, "random", ("from", from), ("to", IsSet(box, "whole") ? part.Plus($"{box.Name} and one", to, 1) : to)));
                Send(part, box, "out", thing with { Number = IsSet(box, "whole") ? part.Calculated($"{box.Name} whole", "round-down", ("a", number)) : number });
                return true;
            case "calculate":
                Send(part, box, "out", thing with { Number = Calculated(part, box, thing.Number) });
                return true;
            case "input" or "output":
                Send(part, box, "out", thing);
                return true;
            default:
                return false;
        }
    }

    private Value Compared(Part part, OldBox box, Thing thing)
    {
        var kind = Choice(box, "is", "more") switch
        {
            "equal" => "equal",
            "not_equal" => "not-equal",
            "less" => "less-than",
            "at_most" => "at-most",
            "at_least" => "at-least",
            _ => "more-than"
        };
        return part.Calculated($"{box.Name} is so", kind, ("a", thing.Number), ("b", Number(box, "than", 0)));
    }

    private Value Calculated(Part part, OldBox box, Value number)
    {
        var by = Number(box, "by", 1);
        return Choice(box, "do", "add") switch
        {
            "subtract" => part.Minus(box.Name, number, by),
            "multiply" => part.Times(box.Name, number, by),
            "divide" => part.DividedBy(box.Name, number, by),
            "remainder" => part.Calculated(box.Name, "remainder", ("a", number), ("b", by)),
            "power" => part.Calculated(box.Name, "power", ("a", number), ("b", by)),
            "smaller" => part.Calculated(box.Name, "smaller-of", ("a", number), ("b", by)),
            "larger" => part.Calculated(box.Name, "larger-of", ("a", number), ("b", by)),
            _ => part.Plus(box.Name, number, by)
        };
    }
}
