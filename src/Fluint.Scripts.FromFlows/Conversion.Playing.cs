//
// Conversion.Playing.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Properties;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.FromFlows;

/// <summary>Flows that ran on a level.</summary>
internal sealed partial class Conversion
{
    private const string AtOnce = "at once ";

    // Farther than any level.
    private const double Everywhere = 1e6;

    /// <summary>When a signal comes: once or again and again, and how long after the start for the first time.</summary>
    private readonly record struct Moment(Value? Every, Value First);

    private void Play()
    {
        var sources = _flow.Boxes.Where(box => box.Node is "find" or "cells" or "pattern").ToList();
        foreach (var box in sources)
        {
            var wires = _flow.Boxes.SelectMany(from => from.Wires.Where(wire => wire.To == box.Name && wire.ToPort == "when").Select(wire => (From: from, Wire: wire))).ToList();
            if (wires.Count == 0)
            {
                // Without a wire a pattern came once, and all others on every beat.
                All(box, box.Node == "pattern" ? new Moment(null, 0) : new Moment(0, 0), true);
            }

            foreach (var (from, wire) in wires)
            {
                if (MomentOf(from, []) is { } moment && (moment.First.Is(0) || moment.First == moment.Every))
                {
                    _onTime.Add((from.Name, wire));
                    Reach(from, []);
                    All(box, moment, false);
                }
            }
        }

        foreach (var box in _flow.Boxes.Where(box => box.Node is "start" or "clock"))
        {
            _reached.Add(box.Name);
            if (!Leads(box, "out", []))
            {
                continue;
            }

            if (box.Node == "clock")
            {
                Again(box, "beat", "start", Number(box, "seconds", 1), true, (part, _) => new Thing(ThingKind.Signal, default) { Number = Value.Of(part.Calculate("time", "time")) }, "out");
            }
            else
            {
                var part = AddEvent();
                part.GoOnAfter(part.Calculate(FirstName(box), "start"));
                Send(part, box, "out", new Thing(ThingKind.Signal, default) { Number = Number(box, "value", 0) });
            }
        }
    }

    /// <summary>
    ///     If two events want something different for the same cell, the one with the later name counts. What is drawn at the start
    ///     should not be lost to a clock that comes at the same moment.
    /// </summary>
    private static string FirstName(OldBox box)
    {
        return string.CompareOrdinal(box.Name, AtOnce) < 0 ? $"first {box.Name}" : box.Name;
    }

    // ---------------------------------------------------------------------------------------------------------
    // When something happens
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>When a box sends a signal, or null when that depends on more than the time.</summary>
    private Moment? MomentOf(OldBox box, HashSet<string> seen)
    {
        switch (box.Node)
        {
            case "start":
                return new Moment(null, 0);
            case "clock":
                return new Moment(Number(box, "seconds", 1), 0);
            case "wait" when seen.Add(box.Name) && Number(box, Spread, 0).Is(0):
                var before = _flow.Boxes.Where(from => from.Wires.Any(wire => wire.To == box.Name)).ToList();
                if (before.Count != 1 || MomentOf(before[0], seen) is not { } moment)
                {
                    return null;
                }

                var seconds = Number(box, "seconds", 1);
                return moment.First.Is(0) ? moment with { First = seconds }
                    : moment.First.IsTyped && seconds.IsTyped ? moment with { First = Math.Round(moment.First.Number + seconds.Number, 6) } : null;
            default:
                return null;
        }
    }

    /// <summary>Marks the boxes that a signal came through. They are only a time in the script.</summary>
    private void Reach(OldBox box, HashSet<string> seen)
    {
        _reached.Add(box.Name);
        foreach (var from in _flow.Boxes.Where(from => box.Node == "wait" && seen.Add(box.Name) && from.Wires.Any(wire => wire.To == box.Name)))
        {
            Reach(from, seen);
        }
    }

    /// <summary>Whether anything is left to do for what comes out of a box, beside what has become an event of its own.</summary>
    private bool Leads(OldBox box, string port, HashSet<string> seen)
    {
        return box.Wires.Where(wire => wire.Port == port && !_onTime.Contains((box.Name, wire)))
            .Any(wire => _boxes.TryGetValue(wire.To, out var next) && (next.Node != "wait" || (seen.Add(next.Name) && Leads(next, "out", seen))));
    }

    /// <summary>Every cell or object, as an event that happens for each.</summary>
    private void All(OldBox box, Moment moment, bool isBeat)
    {
        _reached.Add(box.Name);
        var (kind, output) = box.Node == "find" ? ("every-block", "block") : ("every-cell", "cell");
        if (moment.Every is not { } every)
        {
            var part = AddEvent();
            var begin = part.Calculate(FirstName(box), $"{kind}-at-start");
            part.GoOnAfter(begin);
            Those(part, box, new Thing(box.Node == "find" ? ThingKind.Block : ThingKind.Cell, Value.Of(begin, output)) { IsOwn = true });
            return;
        }

        // On a clock they also came at once. On the beat of the flow, one beat later is early enough.
        Again(box, kind, $"{kind}-at-start", every, !isBeat && moment.First.Is(0),
            (_, begin) => new Thing(box.Node == "find" ? ThingKind.Block : ThingKind.Cell, begin) { IsOwn = true }, output);
    }

    /// <summary>An event that happens again and again, and when it is wanted also at once. Then both call the same function.</summary>
    private void Again(OldBox box, string again, string once, Value every, bool atOnce, Func<Part, Value, Thing> thing, string output)
    {
        var part = AddEvent();
        var begin = part.Calculate(box.Name, again);
        if (!every.Is(0))
        {
            part.Put(begin, "every", every);
        }

        part.GoOnAfter(begin);
        if (!atOnce)
        {
            Go(part, thing(part, Value.Of(begin, output)));
            return;
        }

        var first = AddEvent();
        var start = first.Calculate(AtOnce + box.Name, once);
        first.GoOnAfter(start);
        var function = _drawing.AddFunction(box.Name);
        var inside = function.Act("begin", ScriptKinds.Function);
        var it = thing(function, Value.Of(inside, "It"));
        if (it.Kind != ThingKind.Signal)
        {
            function.Takes.Add(("It", it.Kind == ThingKind.Cell ? "cell" : "block"));
        }

        Go(function, it);
        foreach (var (from, source) in new[] { (part, begin), (first, start) })
        {
            var call = from.Call(box.Name, function);
            if (it.Kind != ThingKind.Signal)
            {
                from.Put(call, "It", Value.Of(source, output));
            }
        }

        void Go(Part where, Thing what)
        {
            if (what.Kind == ThingKind.Signal)
            {
                Send(where, box, "out", what);
            }
            else
            {
                Those(where, box, what);
            }
        }
    }

    /// <summary>Of all cells or objects, those that the box sent.</summary>
    private void Those(Part part, OldBox box, Thing thing)
    {
        switch (box.Node)
        {
            case "pattern":
                Pattern(part, box, thing);
                return;
            case "find":
                var conditions = new List<Value>();
                foreach (var part2 in new[] { "class", "material", "name", "group" })
                {
                    var wanted = Text(box, part2);
                    if (!IsEmpty(wanted))
                    {
                        var own = Get(part, $"{box.Name} {part2}", part2, Which(thing, "item"));
                        var isStart = wanted.Text?.EndsWith('*') == true;
                        conditions.Add(isStart ? part.Calculated($"{part2} fits", "begins-with", ("text", own), ("with", Value.Of(wanted.Text![..^1])))
                            : part.Calculated($"{part2} fits", "equal", ("a", own), ("b", wanted)));
                    }
                }

                var property = Choice(box, "property", "");
                var found = thing with { Number = property.Length == 0 ? 0 : Get(part, $"{box.Name} number", ItemCatalog.Own + property, Which(thing, "item")) };
                if (conditions.Count == 0)
                {
                    Send(part, box, "out", found);
                    return;
                }

                var fits = conditions.Count == 1 ? conditions[0] : part.Calculated("all fits", "all-of", [.. conditions.Select((condition, i) => ("abcd"[i].ToString(), condition))]);
                part.Choose($"{box.Name} fits", fits, () => Send(part, box, "out", found), () => { });
                return;
            default:
                Send(part, box, "out", thing);
                return;
        }
    }

    private void Pattern(Part part, OldBox box, Thing thing)
    {
        // A digit was the number of its cell, and every other letter was 1. So there is a drawing for every number.
        var rows = Text(box, "rows", "#");
        var numbers = rows.Text is { } text ? text.Where(letter => letter is not ('.' or ' ' or '/' or '\n')).Select(letter => IsNumber(letter) ? letter : '#').Distinct().Order().ToList() : ['#'];
        foreach (var number in numbers)
        {
            var drawing = rows.Text is { } all ? Value.Of(string.Concat(all.Select(letter => letter == '\n' ? '/' : letter is '.' or ' ' or '/' ? letter : (IsNumber(letter) ? letter : '#') == number ? '#' : '.'))) : rows;
            var isIn = part.Calculate($"is in {box.Name}", "is-in-pattern", [.. Which(thing, "cell"), ("rows", drawing), ("east", Number(box, "east", 0)), ("up", Number(box, "up", 0)), ("south", Number(box, "south", 0))]);
            part.Choose($"{box.Name} here", Value.Of(isIn), () => Send(part, box, "out", thing with { Number = number == '#' ? 1 : number - '0' }), () => { });
        }

        static bool IsNumber(char letter)
        {
            return char.IsAsciiDigit(letter) && letter != '1';
        }
    }

    /// <summary>The wire that says which cell or object is meant. The own one needs none.</summary>
    private static Value Get(Part part, string name, string property, params (string, Value)[] inputs)
    {
        return Value.Of(part.Calculate(name, ScriptKinds.GetProperty + property, inputs));
    }

    private static (string, Value)[] Which(Thing thing, string input)
    {
        return thing.IsOwn ? [] : [(input, thing.It)];
    }

    // ---------------------------------------------------------------------------------------------------------
    // Boxes
    // ---------------------------------------------------------------------------------------------------------

    /// <returns>Whether it is a box that can be turned over with this thing.</returns>
    private bool Handle(Part part, OldBox box, string port, Thing thing)
    {
        if (port == "when")
        {
            return When(part, box);
        }

        switch (box.Node)
        {
            case "wait":
                Wait(part, box, thing);
                return true;
            case "turn" when thing.Kind is not ThingKind.Signal:
                var around = part.Plus($"{box.Name} by", Number(box, "degrees", 90), part.About($"{box.Name} by chance", Number(box, Spread, 0)));
                Send(part, box, "out", thing with { Moved = Value.Of(part.Calculate(box.Name, "turn", ("from", thing.Place), ("around", around))) });
                return true;
            case "forward" when thing.Kind is not ThingKind.Signal:
                Send(part, box, "out", thing with { Moved = Value.Of(part.Calculate(box.Name, "go", ("from", thing.Place), ("ahead", Number(box, "distance", 1)), ("up", Number(box, "up", 0)))) });
                return true;
            case "place" when thing.Kind is not ThingKind.Signal && !IsSet(box, "point"):
                var high = Number(box, "height", 1);
                var foot = part.Minus($"{box.Name} up", Number(box, "up", 0), part.Times($"{box.Name} half", high, 0.5));
                part.Act(box.Name, "make-block", ("at", foot.Is(0) ? thing.Place : Value.Of(part.Calculate($"{box.Name} foot", "go", ("from", thing.Place), ("up", foot)))), ("long", high), ("thick", Number(box, "width", 1)),
                    ("deep", Number(box, "depth", 1)), ("material", Text(box, "material")), ("class", Text(box, "class")), ("needs_room", Value.OfTruth(IsSet(box, "needs_room", true))));
                return true;
            case "read-cells":
                InCell(part, box, thing, cell => Send(part, box, "out", thing with { Number = Value.Of(part.Calculate(box.Name, ScriptKinds.Get + LayerOf(box), Which(cell, "cell"))) }), () => Send(part, box, "outside", thing));
                return true;
            case "write-cells":
                InCell(part, box, thing, cell => part.Act(box.Name, ScriptKinds.Set + LayerOf(box), [("to", IsSet(box, "own") ? thing.Number : Number(box, "value", 1)), .. Which(cell, "cell")]), null);
                return true;
            case "cell-at" when thing.Kind is not ThingKind.Signal:
                InCell(part, box, thing, cell => Send(part, box, "out", cell with { Number = thing.Number }), () => { });
                return true;
            default:
                return thing.Kind == ThingKind.Cell ? HandleCell(part, box, thing) : thing.Kind == ThingKind.Block && HandleBlock(part, box, thing);
        }
    }

    private bool HandleCell(Part part, OldBox box, Thing cell)
    {
        switch (box.Node)
        {
            case "cells-around":
                var what = Choice(box, "what", "count");
                var isCount = what == "count";
                var around = part.Calculate(box.Name, isCount ? "count-cells-beside" : "cells-beside",
                    [(isCount ? "has" : "of", Value.Of(LayerOf(box))), .. Which(cell, "cell"), ("within", Number(box, "reach", 1)), ("which", Value.Of(Choice(box, "which", "all")))]);
                if (!isCount)
                {
                    around.Set["what"] = Value.Of(what).ToJson();
                }

                Send(part, box, "out", cell with { Number = Value.Of(around) });
                return true;
            case "cells-to-blocks":
                Show(part, box, cell);
                return true;
            default:
                return false;
        }
    }

    private void Show(Part part, OldBox box, Thing cell)
    {
        var material = Text(box, "material");
        if (material.Text is { } text && text.IndexOf("{value}", StringComparison.Ordinal) is var at and >= 0)
        {
            var number = part.Calculated("number as text", "text-of-number", ("number", cell.Number), ("digits", 15));
            var begin = part.Calculated("material so far", "join-texts", ("a", Value.Of(text[..at])), ("b", number));
            material = at + 7 == text.Length ? begin : part.Calculated("whole material", "join-texts", ("a", begin), ("b", Value.Of(text[(at + 7)..])));
        }

        var isThere = cell.Number.IsTyped ? Value.OfTruth(cell.Number.Number != 0) : part.Calculated($"{box.Name} is there", "not-equal", ("a", cell.Number), ("b", 0));
        part.Choose($"{box.Name} here", isThere, () =>
        {
            var show = part.Act(box.Name, "show-cell", [.. Which(cell, "cell"), ("material", material)]);
            if (_flow.Grid?.Up == 1 && Number(box, "height", 0) is var high && !high.Is(0))
            {
                part.Put(show, "high", high);
            }

            if (Text(box, "class") is var name && !IsEmpty(name))
            {
                part.Put(show, "class", name);
            }
        }, () => { });
    }

    private bool HandleBlock(Part part, OldBox box, Thing block)
    {
        var which = Which(block, "block");
        switch (box.Node)
        {
            case "neighbours":
                var beside = Value.Of(part.Calculate($"{box.Name} blocks", "blocks-beside", [.. which, ("within", Number(box, "distance", 1)), ("material", Text(box, "material"))]));
                Send(part, box, "out", block with { Number = part.Calculated(box.Name, "count-items", ("list", beside)) });
                if (box.Wires.Any(wire => wire.Port == "near"))
                {
                    var loop = part.Act($"{box.Name} each", "for-each", ("list", beside));
                    part.Loop(loop, () => Send(part, box, "near", new Thing(ThingKind.Block, Value.Of(loop, "item"))));
                }

                return true;
            case "property":
                Send(part, box, "out", block with { Number = Get(part, box.Name, ItemCatalog.Own + Choice(box, "name", ""), [.. Which(block, "item"), ("otherwise", Number(box, "otherwise", 0))]) });
                return true;
            case "move":
                part.Act(box.Name, "move-block", [.. which, ("to", block.Place), ("needs_room", Value.OfTruth(IsSet(box, "needs_room")))]);
                return true;
            case "remove":
                part.Act(box.Name, "remove-block", which);
                return true;
            case "change":
                foreach (var setting in (string[])["material", "class"])
                {
                    if (Text(box, setting) is var text && !IsEmpty(text))
                    {
                        part.Act($"{box.Name} {setting}", ScriptKinds.SetProperty + setting, [.. Which(block, "item"), ("to", text)]);
                    }
                }

                if (Choice(box, "property", "") is { Length: > 0 } property)
                {
                    part.Act($"{box.Name} property", ScriptKinds.SetProperty + ItemCatalog.Own + property, [.. Which(block, "item"), ("to", block.Number)]);
                }

                return true;
            default:
                return false;
        }
    }

    /// <summary>What happens with the cell that a thing is in, or without one outside of the grid.</summary>
    private static void InCell(Part part, OldBox box, Thing thing, Action<Thing> inside, Action? outside)
    {
        if (thing.Kind == ThingKind.Cell)
        {
            inside(thing);
            return;
        }

        var cell = new Thing(ThingKind.Cell, part.Calculated("its cell", "cell-at", ("at", thing.Place)));
        if (outside == null)
        {
            inside(cell); // Where there is no cell, nothing is written.
            return;
        }

        part.Choose($"{box.Name} inside", part.Calculated("is in the grid", "is-a-cell", ("cell", cell.It)), () => inside(cell), outside);
    }

    private string LayerOf(OldBox box)
    {
        var layer = Choice(box, "layer", "");
        if (layer.Length == 0 && _layers.Count == 1)
        {
            return _layers.Values.First();
        }

        if (!_layers.TryGetValue(layer, out var name))
        {
            Say(box, $"The flow has no layer \"{layer}\".");
        }

        return name ?? "?";
    }

    // ---------------------------------------------------------------------------------------------------------
    // Later
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>A script does not wait in the middle: it tells itself to go on later, about the same thing.</summary>
    private void Wait(Part part, OldBox box, Thing thing)
    {
        if (!_messages.TryGetValue((box.Name, thing.Kind), out var message))
        {
            _messages.Add((box.Name, thing.Kind), message = _messages.Keys.Any(key => key.Box == box.Name) ? $"{box.Name} {thing.Kind.ToString().ToLowerInvariant()}" : box.Name);
            _later.Enqueue(() => GoOn(box, thing.Kind, message));
        }

        var after = part.Plus($"{box.Name} seconds", Number(box, "seconds", 1), Number(box, Spread, 0) is var spread && !spread.Is(0) ? Value.Of(part.Calculate($"{box.Name} longer", "random", ("from", 0), ("to", spread))) : 0);
        var tell = part.Act(box.Name, "tell", ("message", Value.Of(message)), ("itself", Value.OfTruth(true)), ("after", after), ("number", thing.Number));
        if (thing.Kind == ThingKind.Block)
        {
            part.Put(tell, "about", thing.It);
        }
        else if (thing.Kind != ThingKind.Signal)
        {
            part.Put(tell, "place", thing.Kind == ThingKind.Cell ? thing.It : thing.Place);
        }
    }

    private void GoOn(OldBox box, ThingKind kind, string message)
    {
        var part = AddEvent();
        var told = part.Calculate($"after {message}", "told", ("message", Value.Of(message)));
        part.GoOnAfter(told);
        var place = Value.Of(told, "place");
        var thing = new Thing(kind, kind == ThingKind.Block ? Value.Of(told, "about") : place) { Number = Value.Of(told, "number") };
        if (kind == ThingKind.Cell)
        {
            thing = thing with { It = part.Calculated("its cell", "cell-at", ("at", place)) };
        }

        if (kind == ThingKind.Block)
        {
            // It may have been removed in the meantime.
            part.Choose("is still there", Get(part, "what it is", "exists", [("item", thing.It)]), () => Send(part, box, "out", thing), () => { });
        }
        else
        {
            Send(part, box, "out", thing);
        }
    }

    /// <summary>Goes through all cells or objects when a signal comes that is no clock.</summary>
    private bool When(Part part, OldBox box)
    {
        switch (box.Node)
        {
            case "find":
                var each = part.Act($"{box.Name} each", "for-each", ("list", Value.Of(part.Calculate("all blocks", "blocks-at", ("within", Everywhere)))));
                each.From.Clear();
                var all = part.Boxes[^2];
                all.Set["at"] = "[0,0,0]";
                each.From["list"] = Value.Of(all);
                part.Loop(each, () => Those(part, box, new Thing(ThingKind.Block, Value.Of(each, "item"))));
                return true;
            case "cells" or "pattern" when _flow.Grid is { } grid:
                var loop = part.Act($"{box.Name} each", "repeat", ("times", (double)grid.CellCount));
                part.Loop(loop, () =>
                {
                    var before = part.Minus("cells before", Value.Of(loop, "number"), 1);
                    var rows = part.Calculated("rows before", "round-down", ("a", part.DividedBy("part of the rows", before, grid.East)));
                    var first = part.Calculate("first cell", "cell-at");
                    var middle = grid.PoseOf(0).Position;
                    first.Set["at"] = string.Create(CultureInfo.InvariantCulture, $"[{middle.X},{middle.Y},{middle.Z}]");
                    var cell = part.Calculate("this cell", "cell-beside", ("cell", Value.Of(first)), ("east", part.Calculated("cells to the east", "remainder", ("a", before), ("b", grid.East))),
                        ("south", part.Calculated("cells to the south", "remainder", ("a", rows), ("b", grid.South))),
                        ("up", part.Calculated("cells up", "round-down", ("a", part.DividedBy("part of the floors", rows, grid.South)))));
                    Those(part, box, new Thing(ThingKind.Cell, Value.Of(cell)));
                });
                return true;
            case "cells-to-blocks":
                return true; // It is shown again whenever its cells come.
            default:
                return false;
        }
    }
}
