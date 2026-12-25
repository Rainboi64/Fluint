//
// Gathering.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Editor;

/// <summary>Makes a function of some boxes, and puts one box that calls it in their place. Wires that lead in become what it takes, and those that lead out what it gives.</summary>
internal sealed class Gathering(ScriptEdits edits)
{
    public ScriptDocument Run(ScriptDocument script, GatherScript gather)
    {
        ScriptEdits.CheckFunction(script, gather.In);
        var into = gather.Into?.Trim() ?? "";
        ScriptEdits.CheckName(into, "a function", script.Functions.Any(function => function.Name == into));
        var names = (gather.Boxes ?? []).ToHashSet(StringComparer.Ordinal);
        var boxes = names.Select(name => ScriptEdits.Need(script, gather.In, name)).ToList();
        var reading = edits.Read(script);
        if (boxes.Count == 0)
        {
            throw new LevelEditException("nothing_selected", "It was not said which boxes.");
        }

        foreach (var box in boxes)
        {
            if (box.Kind is ScriptKinds.Function or ScriptKinds.Return || reading.PinsOf(box)?.Begins == true)
            {
                throw Refused($"\"{box.Name}\" cannot be in another function.", "Leave out where something begins and where it gives something back.");
            }
        }

        var outside = script.Boxes.Where(box => box.In == gather.In && !names.Contains(box.Name)).ToList();
        var acting = boxes.Where(box => reading.PinsOf(box)?.Acts == true).ToList();
        var (first, after, ends) = Order(boxes, acting, outside, reading);

        // What comes in, once for every output that it comes from.
        var takes = new List<(string Box, string Output, ScriptPin Pin)>();
        foreach (var (box, wire) in boxes.SelectMany(box => box.From.Where(wire => !names.Contains(wire.Box)).Select(wire => (box, wire))))
        {
            if (!takes.Exists(known => known.Box == wire.Box && known.Output == wire.Output))
            {
                takes.Add((wire.Box, wire.Output, new ScriptPin(Free(wire.Output.Length > 0 ? wire.Output : wire.Box, takes.Select(known => known.Pin.Name)), TypeOf(script, gather.In, wire, reading))));
            }
        }

        var gives = new List<(string Box, string Output, ScriptPin Pin)>();
        foreach (var wire in outside.SelectMany(box => box.From).Where(wire => names.Contains(wire.Box)))
        {
            if (!gives.Exists(known => known.Box == wire.Box && known.Output == wire.Output))
            {
                gives.Add((wire.Box, wire.Output, new ScriptPin(Free(wire.Output.Length > 0 ? wire.Output : wire.Box, gives.Select(known => known.Pin.Name).Concat(takes.Select(known => known.Pin.Name))), TypeOf(script, gather.In, wire, reading))));
            }
        }

        if (gives.Count == 0 && acting.Count == 0)
        {
            throw Refused("These boxes only work something out, and nobody uses it.", "Take along what uses it, or lead a wire out of them.");
        }

        var corner = boxes.Select(box => box.Position).Aggregate(Vector2.Min);
        var right = boxes.Max(box => box.Position.X) - corner.X;
        var begin = Free("begin", names);
        var end = Free("give back", names);
        var hasEnd = gives.Count > 0;
        var inside = boxes.Select(box => box with
        {
            In = into, Position = box.Position - corner + new Vector2(200, 0),
            From =
            [
                .. box.From.Select(wire => names.Contains(wire.Box) ? wire
                    : wire with { Box = begin, Output = takes.Count == 1 ? "" : takes.Find(known => known.Box == wire.Box && known.Output == wire.Output).Pin.Name })
            ],
            Then =
            [
                .. box.Then.Where(step => names.Contains(step.Box) || hasEnd).Select(step => names.Contains(step.Box) ? step : step with { Box = end }),
                .. hasEnd ? ends.Where(way => way.Box == box.Name).Select(way => new ScriptStep(way.Output, end)) : []
            ]
        });
        List<ScriptBox> made = [new(begin, into, ScriptKinds.Function, PropertyMap.Empty, [], first == null ? [] : [new ScriptStep("", first)], Vector2.Zero), .. inside];
        if (hasEnd)
        {
            made.Add(new ScriptBox(end, into, ScriptKinds.Return, PropertyMap.Empty, [.. gives.Select(known => new ScriptWire(known.Pin.Name, known.Box, known.Output)).OrderBy(wire => wire.Input, StringComparer.Ordinal)], [], new Vector2(right + 440, 0)));
        }

        var left = script with { Boxes = [.. script.Boxes.Where(box => box.In != gather.In || !names.Contains(box.Name))] };
        var called = ScriptNames.Free(left, gather.In, into);
        var call = new ScriptBox(called, gather.In, ScriptKinds.Call + into, PropertyMap.Empty,
            [.. takes.Select(known => new ScriptWire(known.Pin.Name, known.Box, known.Output)).OrderBy(wire => wire.Input, StringComparer.Ordinal)], after == null ? [] : [new ScriptStep("", after)], corner);
        return left with
        {
            Functions = left.Functions.Add(new ScriptFunction(into, [.. takes.Select(known => known.Pin)], [.. gives.Select(known => known.Pin)])),
            Boxes =
            [
                .. left.Boxes.Select(box => box.In != gather.In ? box : box with
                {
                    From =
                    [
                        .. box.From.Select(wire => !names.Contains(wire.Box) ? wire
                            : wire with { Box = called, Output = gives.Count == 1 ? "" : gives.Find(known => known.Box == wire.Box && known.Output == wire.Output).Pin.Name })
                    ],
                    Then = [.. box.Then.Select(step => names.Contains(step.Box) ? step with { Box = called } : step)]
                }),
                call, .. made
            ]
        };
    }

    /// <summary>Where the order comes in, what comes after it, and the ways that end inside. A function has one of each, so not everything can become one.</summary>
    private static (string? First, string? After, List<(string Box, string Output)> Ends) Order(List<ScriptBox> boxes, List<ScriptBox> acting, List<ScriptBox> outside, ScriptReading reading)
    {
        var names = boxes.Select(box => box.Name).ToHashSet(StringComparer.Ordinal);
        if (acting.Count == 0)
        {
            return (null, null, []);
        }

        var ledTo = boxes.SelectMany(box => box.Then).Select(step => step.Box).ToHashSet(StringComparer.Ordinal);
        var entries = outside.SelectMany(box => box.Then).Where(step => names.Contains(step.Box)).Select(step => step.Box).Concat(acting.Where(box => !ledTo.Contains(box.Name)).Select(box => box.Name)).Distinct().ToList();
        if (entries.Count != 1)
        {
            throw Refused("The order comes into these boxes in more than one place.", "Choose boxes that come one after the other.");
        }

        var leaving = boxes.SelectMany(box => box.Then).Where(step => !names.Contains(step.Box)).Select(step => step.Box).Distinct().ToList();
        if (leaving.Count > 1)
        {
            throw Refused("The order goes on in more than one place after these boxes.", "Choose boxes that all lead to the same one.");
        }

        // The ways that are done again and again go back to their beginning when they end, so they are no end of the function.
        var again = new HashSet<string>(StringComparer.Ordinal);
        var open = new Stack<string>(acting.Where(box => reading.PinsOf(box)!.Then.Contains("each")).SelectMany(box => box.Then.Where(step => step.Output == "each")).Select(step => step.Box));
        while (open.TryPop(out var name))
        {
            if (names.Contains(name) && again.Add(name))
            {
                foreach (var step in boxes.First(box => box.Name == name).Then)
                {
                    open.Push(step.Box);
                }
            }
        }

        var ends = acting.Where(box => !again.Contains(box.Name)).SelectMany(box => reading.PinsOf(box)!.Then.Where(output => output != "each" && box.Then.All(step => step.Output != output)).Select(output => (box.Name, output))).ToList();
        if (leaving.Count > 0 && ends.Count > 0)
        {
            throw Refused($"One way through these boxes ends at \"{ends[0].Name}\", and another one goes on after them.", "After a function it always goes on. Take along what comes after, or put a box there.");
        }

        return (entries[0], leaving.FirstOrDefault(), ends);
    }

    private static string TypeOf(ScriptDocument script, string function, ScriptWire wire, ScriptReading reading)
    {
        var outputs = ScriptEdits.Find(script, function, wire.Box) is { } source ? reading.PinsOf(source)?.Outputs : null;
        var type = (wire.Output.Length == 0 ? outputs?.FirstOrDefault() : outputs?.FirstOrDefault(pin => pin.Name == wire.Output))?.Type;
        return type is null or ScriptInput.Any or ScriptInput.ListOfAny ? throw Refused($"It is not known yet what \"{wire.Box}\" gives.", "Take its mistake away first.") : type;
    }

    private static string Free(string wanted, IEnumerable<string> taken)
    {
        var known = taken.ToHashSet(StringComparer.Ordinal);
        return ScriptNames.Free(wanted, known.Contains);
    }

    private static LevelEditException Refused(string message, string hint)
    {
        return new LevelEditException("does_not_fit", message, hint);
    }
}
