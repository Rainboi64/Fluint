//
// ScriptGraphs.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Localization;
using Fluint.Layer.Properties;
using Fluint.Layer.Scripts;
using Fluint.Layer.UI.Nodes;
using Fluint.Layer.Values;

namespace Fluint.Scripts.Editor;

/// <summary>Makes boxes with pins and wires of a script, for the drawing.</summary>
internal sealed class ScriptGraphs(ILocalizationManager? texts)
{
    /// <summary>Where a white wire comes in. One that goes out starts at <c>@</c> with the name of the way.</summary>
    public const string OrderPin = "@in";

    /// <summary>In front of the name of a comment, so that it cannot be the same as a box.</summary>
    public const string NotePrefix = "#";

    // A box with more inputs than this does not show those that nobody has touched.
    private const int Many = 5;
    private const uint Unknown = 0x9A9AA2;
    private static readonly uint White = ColorOf(ScriptTypes.OrderColor);

    // Not by the drawing in a weak table: the drawing outlives this module, and would keep it in the memory by way of WhyNot.
    private readonly Dictionary<(string Path, string Function), (ScriptDrawing Drawing, NodeGraph Graph)> _known = [];

    public NodeGraph Of(ScriptDrawing drawing, string function, Func<ScriptDrawing, string, NodeEnd, NodeEnd, string?>? whyNot)
    {
        lock (_known)
        {
            var place = (drawing.Path, function);
            var isKnown = _known.TryGetValue(place, out var known) && ReferenceEquals(known.Drawing, drawing);
            if (isKnown && (whyNot == null || known.Graph.WhyNot != null))
            {
                return known.Graph;
            }

            var graph = isKnown ? known.Graph : Make(drawing, function);
            graph = whyNot == null ? graph : graph with { WhyNot = (from, to) => whyNot(drawing, function, from, to) };
            _known[place] = (drawing, graph);
            return graph;
        }
    }

    public static bool HasPlaces(ScriptDocument script, string function)
    {
        var boxes = script.Boxes.Where(box => box.In == function).ToList();
        return boxes.Count < 2 || boxes.Exists(box => box.Position != boxes[0].Position);
    }

    private NodeGraph Make(ScriptDrawing drawing, string function)
    {
        var script = drawing.Script;
        var boxes = script.Boxes.Where(box => box.In == function).ToList();
        var problems = drawing.Problems.Where(problem => problem.Box.Length > 0).ToLookup(problem => problem.Box, StringComparer.Ordinal);
        var used = boxes.SelectMany(box => box.From).ToLookup(wire => wire.Box, StringComparer.Ordinal);
        var made = boxes.Select(box => Make(script, box, drawing.Reading.PinsOf(box), used[box.Name]) with
        {
            Problem = problems[ScriptReading.LabelOf(function, box.Name)].OrderByDescending(problem => problem.IsError).FirstOrDefault() is { } problem
                ? new NodeProblem($"{problem.Message} {problem.Hint}".TrimEnd(), problem.IsError) : null
        }).ToImmutableArray();
        var pins = made.ToDictionary(box => box.Id, StringComparer.Ordinal);
        var graph = new NodeGraph
        {
            Boxes = made, Wires = [.. boxes.SelectMany(box => Wires(box, pins))], IsLocked = drawing.Damage != null,
            Frames = [.. script.Notes.Where(note => note.In == function).Select(note => new NodeFrame(NotePrefix + note.Name, note.Text, note.Position, note.Size))]
        };
        if (HasPlaces(script, function))
        {
            return graph;
        }

        var places = NodeOrderly.Tidy(graph);
        return graph with { Boxes = [.. graph.Boxes.Select(box => box with { Position = places[box.Id] })] };
    }

    private static IEnumerable<NodeWire> Wires(ScriptBox box, Dictionary<string, NodeBox> boxes)
    {
        foreach (var wire in box.From)
        {
            if (boxes.TryGetValue(wire.Box, out var source))
            {
                var output = wire.Output.Length > 0 ? wire.Output : source.Outputs.FirstOrDefault(pin => !pin.IsOrder)?.Id ?? "";
                yield return new NodeWire(new NodeEnd(wire.Box, output, true), new NodeEnd(box.Name, wire.Input, false));
            }
        }

        foreach (var step in box.Then)
        {
            yield return new NodeWire(new NodeEnd(box.Name, "@" + step.Output, true), new NodeEnd(step.Box, OrderPin, false));
        }
    }

    private NodeBox Make(ScriptDocument script, ScriptBox box, ScriptBoxPins? known, IEnumerable<ScriptWire> used)
    {
        // Of a box that nobody knows, what the file says about it is shown, so that nothing seems to be lost.
        var pins = known ?? new ScriptBoxPins([.. box.Set.Select(set => set.Key).Concat(box.From.Select(wire => wire.Input)).Distinct().Select(name => new ScriptInput(name, ScriptInput.Any, ""))],
            [.. used.Select(wire => wire.Output).Distinct().Select(name => new ScriptPin(name, ScriptInput.Any))], [.. box.Then.Select(step => step.Output)], true);
        // Something that is pointed at says what it is, and what it is kept by is of no use to anybody who looks.
        var isItem = box.Kind == ScriptKinds.Item;
        var isGet = isItem || box.Kind.StartsWith(ScriptKinds.Get, StringComparison.Ordinal);
        var wired = box.From.Select(wire => wire.Input).ToHashSet(StringComparer.Ordinal);
        var inputs = ImmutableArray.CreateBuilder<NodePin>();
        if (pins.Acts)
        {
            inputs.Add(new NodePin(OrderPin, "", White) { IsOrder = true });
        }

        var free = pins.Inputs.FirstOrDefault(input => IsLeftOut(input) && box.Set[input.Name] == null && !wired.Contains(input.Name))?.Name;
        foreach (var input in isItem ? [] : pins.Inputs)
        {
            var json = box.Set[input.Name];
            var isTouched = json != null || wired.Contains(input.Name);
            var isOwn = !input.IsNeeded && input.Default == null && ScriptTypes.Find(input.Type) is { CanBeTyped: false };
            inputs.Add(new NodePin(input.Name, isGet ? "" : ScriptWords.PinOf(texts, input.Name), ColorOfType(input.Type))
            {
                Value = known == null || IsLeftOut(input) ? null : ScriptFields.Of(input, ScriptWords.PinOf(texts, input.Name), script.Variables), Json = ScriptFields.Shown(input.Type, json),
                // Its own cell is what is nearly always meant, so it takes no space for saying so. How often an event happens neither.
                IsQuiet = !isTouched && (isOwn || (pins.Begins && !input.IsNeeded) || (IsLeftOut(input) && input.Name != free) || (pins.Inputs.Count > Many && !input.IsNeeded && !IsLeftOut(input))),
                Hint = Hint(ScriptWords.PinOf(texts, input.Name), input.Type, isOwn ? $"{input.About} {ScriptWords.Fetch(texts, "own", "Without a wire it is the one that this runs for.")}".Trim() : input.About)
            });
        }

        var hasInside = box.Kind.StartsWith(ScriptKinds.Call, StringComparison.Ordinal) || ScriptFiles.IsFunctionElsewhere(box.Kind, out _, out _);
        var title = isItem && PointedItems.NameIn(box) is { Length: > 0 } pointed ? pointed : ScriptWords.TitleOf(texts, box.Kind, pins.Title);
        return new NodeBox(box.Name, box.Kind == ScriptKinds.Function ? box.In : title, box.Position)
        {
            Look = isGet ? NodeLook.Pill : pins.Begins || hasInside ? NodeLook.Start : pins.Acts || known == null ? NodeLook.Plain : NodeLook.Quiet, Inputs = inputs.ToImmutable(), Outputs = Outputs(pins, isGet),
            Hint = $"{box.Name}\n{(pins.About.Length > 0 ? pins.About : ScriptWords.AboutOf(texts, script, box.Kind))}".TrimEnd()
        };
    }

    /// <summary>The white way out first, then the values, then the other ways: so that what is beside each other belongs together.</summary>
    private ImmutableArray<NodePin> Outputs(ScriptBoxPins pins, bool isGet)
    {
        var ways = pins.Then.Select(then => new NodePin("@" + then, then.Length == 0 ? "" : ScriptWords.PinOf(texts, then), White) { IsOrder = true }).ToList();
        // What gives only one thing says with its title what that is.
        var isPlain = isGet || (pins.Outputs.Count == 1 && !pins.Begins && pins.Then.Count < 2);
        var values = pins.Outputs.Select(output => new NodePin(output.Name, isPlain ? "" : ScriptWords.PinOf(texts, output.Name), ColorOfType(output.Type)) { Hint = Hint(ScriptWords.PinOf(texts, output.Name), output.Type, output.About) });
        return [.. ways.Take(1), .. values, .. ways.Skip(1)];
    }

    private string Hint(string name, string type, string about)
    {
        return $"{name}: {ScriptWords.TypeOf(texts, type)}\n{about}".TrimEnd();
    }

    /// <summary>One of the eight inputs that a box has only as far as they are used.</summary>
    private static bool IsLeftOut(ScriptInput input)
    {
        return input is { IsNeeded: false, Default: null, IsLazy: true } && input.Type == ScriptTypes.Truth.Name;
    }

    private static uint ColorOfType(string type)
    {
        return ScriptTypes.Find(type) is { } known ? ColorOf(known.Color) : Unknown;
    }

    private static uint ColorOf(string color)
    {
        return uint.Parse(color.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
    }
}
