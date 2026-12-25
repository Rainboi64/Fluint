//
// Conversion.Growing.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.FromFlows;

/// <summary>Flows that grow something.</summary>
/// <remarks>
///     Every piece keeps its name, so that what a person has changed on a living thing by hand stays on it. A box that gave a name
///     becomes a function that is called by that name, because that is how names come about in a script.
/// </remarks>
internal sealed partial class Conversion
{
    private const string PlaceNow = "Place";
    private const string PointsNow = "Points";
    private const string ClosedNow = "Closed";
    private const string HeightNow = "Height above";

    private readonly Dictionary<string, Part> _functions = new(StringComparer.Ordinal);

    private void Grow(ImmutableArray<StrokeKind> grownFrom)
    {
        foreach (var box in _flow.Boxes.Where(box => box.Node is "grown-from" or "along" or "scatter"))
        {
            _reached.Add(box.Name);
            ImmutableArray<StrokeKind> kinds = [.. _flow.Takes.Concat(grownFrom).Distinct().Order()];
            kinds = kinds.IsEmpty ? box.Node == "along" ? [StrokeKind.Line, StrokeKind.Area] : box.Node == "scatter" ? [StrokeKind.Area] : [StrokeKind.Point] : kinds;
            kinds = [.. kinds.Where(kind => box.Node == "grown-from" || (kind != StrokeKind.Point && (box.Node == "along" || kind != StrokeKind.Line)))];
            var parts = Begin(box, kinds);
            foreach (var (part, from) in parts)
            {
                switch (box.Node)
                {
                    case "along":
                        Along(part, box, from);
                        break;
                    case "scatter":
                        Scatter(part, box, from);
                        break;
                    default:
                        Send(part, box, "out", new Thing(ThingKind.Space, from.Place) { Wide = from.Wide, High = from.Height, Deep = from.Deep });
                        break;
                }
            }
        }
    }

    /// <summary>What a living thing grows from.</summary>
    private readonly record struct From(Value Place, Value Points, Value IsClosed, Value Wide, Value Height, Value Deep);

    /// <summary>
    ///     An event for every kind of stroke. When there are several, they keep what they have in variables and go on with the same
    ///     boxes, so that a piece has the same name whatever the thing grows from.
    /// </summary>
    private List<(Part Part, From From)> Begin(OldBox box, ImmutableArray<StrokeKind> kinds)
    {
        var parts = new List<(Part, From)>();
        if (kinds.IsEmpty)
        {
            Say(box, "What the flow says that it grows from does not fit to this box.");
            return parts;
        }

        var needsBox = box.Node == "grown-from";
        var isAlone = kinds.Length == 1;
        var part = AddEvent();
        var starts = new List<(Drawn Box, string Output)>();
        From from = default;
        foreach (var kind in kinds)
        {
            var begin = part.Calculate(isAlone ? box.Name : $"{box.Name} from {kind.ToString().ToLowerInvariant()}", $"grow-from-{kind.ToString().ToLowerInvariant()}");
            part.GoOnAfter(begin);
            var points = Value.Of(begin, "points");
            Value height = kind == StrokeKind.Volume ? Value.Of(begin, "height") : 0;
            if (needsBox && kind == StrokeKind.Point)
            {
                from = new From(Value.Of(begin, "place"), default, default, 0, 0, 0);
            }
            else if (needsBox)
            {
                var around = part.Calculate("what it covers", "box-around", ("places", points));
                from = new From(Value.Of(around, "place"), default, default, Value.Of(around, "wide"), part.Plus("how high it may become", Value.Of(around, "high"), height), Value.Of(around, "deep"));
            }
            else
            {
                from = new From(default, points, Truth(kind != StrokeKind.Line), default, height, default);
            }

            if (!isAlone)
            {
                Keep(part, needsBox, from);
                starts.AddRange(part.Ends);
            }
        }

        if (!isAlone)
        {
            part.GoOnAfter(starts);
            from = needsBox ? new From(Value.OfVariable(PlaceNow), default, default, Value.OfVariable("Wide"), Value.OfVariable(HeightNow), Value.OfVariable("Deep"))
                : new From(default, Value.OfVariable(PointsNow), Value.OfVariable(ClosedNow), default, Value.OfVariable(HeightNow), default);
        }

        parts.Add((part, from));
        return parts;
    }

    private void Keep(Part part, bool needsBox, From from)
    {
        var kept = needsBox ? new[] { (PlaceNow, "place", from.Place), ("Wide", "number", from.Wide), (HeightNow, "number", from.Height), ("Deep", "number", from.Deep) }
            : [(PointsNow, "list of place", from.Points), (ClosedNow, "truth", from.IsClosed), (HeightNow, "number", from.Height)];
        foreach (var (name, type, value) in kept)
        {
            if (!_drawing.Variables.Exists(variable => variable.Name == name))
            {
                _drawing.Variables.Add(new ScriptVariable(name, type, ScriptPer.Run));
            }

            part.Act(name, ScriptKinds.Set + name, ("to", value));
        }
    }

    private static Value Truth(bool value)
    {
        return Value.OfTruth(value);
    }

    // ---------------------------------------------------------------------------------------------------------

    private void Along(Part part, OldBox box, From from)
    {
        var name = NameOf(box, "name", "step");
        var every = Number(box, "every", 1);
        var places = Value.Of(part.Calculate($"{box.Name} places", "points-along", ("points", from.Points), ("every", every), ("closed", from.IsClosed), ("corners", Truth(true))));
        var count = part.Calculated("how many places", "count-items", ("list", places));
        if (box.Wires.Any(wire => wire.Port == "out"))
        {
            part.Loop(part.Act(box.Name, "repeat", ("times", count)), () =>
            {
                var loop = part.Last;
                var at = OnGround(part, $"{name} place", places, Value.Of(loop, "number"));
                Name(part, box, "out", name, new Thing(ThingKind.Space, Turned(part, $"{name} direction", at, 90)) { Wide = every, High = from.Height, Deep = every });
            });
        }

        if (box.Wires.Any(wire => wire.Port == "between"))
        {
            var gaps = from.IsClosed.IsTyped ? from.IsClosed == Truth(true) ? count : part.Minus("how many gaps", count, 1)
                : Value.Of(part.Calculate("how many gaps", "choose", ("is", from.IsClosed), ("yes", count), ("no", part.Minus("one less", count, 1))));
            part.Loop(part.Act("between", "repeat", ("times", gaps)), () =>
            {
                var number = Value.Of(part.Last, "number");
                var a = OnGround(part, "one end", places, number);
                var b = OnGround(part, "other end", places, part.Plus("next number", number, 1));
                var length = part.Calculated("length", "distance", ("a", a), ("b", b));
                var middle = Value.Of(part.Calculate("middle", "mix", ("a", a), ("b", b)));
                var looking = Value.Of(part.Calculate("looking along", "look-at", ("from", middle), ("to", b)));
                Name(part, box, "between", "between", new Thing(ThingKind.Space, Turned(part, "across", looking, 90)) { Wide = length, High = from.Height, Deep = length });
            });
        }
    }

    /// <summary>One of the places, on what the thing grows on. After the last one comes the first.</summary>
    private static Value OnGround(Part part, string called, Value places, Value number)
    {
        var first = Value.Of(part.Calculate("first place", "item", ("list", places), ("number", 1)));
        var one = Value.Of(part.Calculate($"{called} drawn", "item", ("list", places), ("number", number), ("otherwise", first)));
        return Value.Of(part.Calculate(called, "on-surface", ("at", one), ("turn", Truth(false)), ("upright", Truth(true))), "place");
    }

    private void Scatter(Part part, OldBox box, From from)
    {
        var name = NameOf(box, "name", "spot");
        var every = Number(box, "every", 1);
        var scattered = part.Calculate($"{box.Name} places", "points-in-area", ("points", from.Points), ("every", every), ("chance", Number(box, "chance", 1)), ("turn", Truth(IsSet(box, "turn", true))));
        var loop = part.Act(box.Name, "for-each", ("list", Value.Of(scattered, "places")));
        part.Put(loop, "called", Value.Of(part.Calculate("its square", "item", ("list", Value.Of(scattered, "names")), ("number", Value.Of(loop, "number")), ("otherwise", Value.Of("")))));
        part.Loop(loop, () =>
        {
            var ground = part.Calculate("on the ground", "on-surface", ("at", Value.Of(loop, "item")), ("turn", Truth(false)), ("upright", Truth(true)));
            part.Choose("is there ground", Value.Of(ground, "found"),
                () => Name(part, box, "out", name, new Thing(ThingKind.Space, Value.Of(ground, "place")) { Wide = every, High = from.Height, Deep = every }), () => { });
        });
    }

    private string NameOf(OldBox box, string setting, string otherwise)
    {
        var name = Choice(box, setting, otherwise);
        return name.Length == 0 ? otherwise : name;
    }

    private static Value Turned(Part part, string called, Value place, Value around)
    {
        return Value.Of(part.Calculate(called, "turn", ("from", place), ("around", around)));
    }

    // ---------------------------------------------------------------------------------------------------------

    /// <summary>The boxes for spaces.</summary>
    /// <returns>Whether it is one of them.</returns>
    private bool Shape(Part part, OldBox box, Thing space)
    {
        switch (box.Node)
        {
            case "wait":
                // While something grows nobody waits. It was only there so that wires could lead in a circle.
                Send(part, box, "out", space);
                return true;
            case "size":
                Size(part, box, space);
                return true;
            case "split":
                Split(part, box, space);
                return true;
            case "on":
                var turn = Choice(box, "turn", "as_before");
                var on = part.Calculate(box.Name, "on-surface", ("at", space.It), ("turn", Truth(turn == "away")), ("lie", Truth(turn == "along")), ("lift", Number(box, "lift", 0)));
                Send(part, box, "out", space with { It = Value.Of(on, "place") });
                return true;
            case "piece":
                Piece(part, box, space);
                return true;
            default:
                return false;
        }
    }

    private void Size(Part part, OldBox box, Thing space)
    {
        var isTimes = IsSet(box, "times");
        var sized = space with { Wide = Of("wide", space.Wide, "width"), High = Of("high", space.High, "height"), Deep = Of("deep", space.Deep, "depth") };
        if (Choice(box, "name", "") is { Length: > 0 } name)
        {
            Name(part, box, "out", name, sized);
        }
        else
        {
            Send(part, box, "out", sized);
        }

        Value Of(string called, Value old, string setting)
        {
            var wanted = Number(box, setting, 0);
            return wanted.Is(0) ? old : isTimes ? part.Times($"{box.Name} {called}", old, wanted) : wanted;
        }
    }

    private void Split(Part part, OldBox box, Thing space)
    {
        var name = NameOf(box, "name", "part");
        var (count, from, to) = (Number(box, "count", 2), Number(box, "from", 1), Number(box, "to", 1));
        part.Loop(part.Act(box.Name, "repeat", ("times", count)), () =>
        {
            var before = count.Is(1) ? 0 : part.Minus($"{name} before", Value.Of(part.Last, "number"), 1);
            var way = part.DividedBy($"{name} part of the way", before, part.Minus($"{name} others", count, 1));
            var along = part.Plus($"{name} how far", from, part.Times($"{name} on the way", part.Minus($"{name} way", to, from), way));
            var at = part.Times($"{name} metres up", space.High, along);
            var place = at.Is(0) ? space.It : Value.Of(part.Calculate($"{name} foot", "go", ("from", space.It), ("up", at)));
            var around = part.Plus($"{name} turn", part.Plus($"{name} side", Number(box, "turn", 0), part.Times($"{name} around", before, part.DividedBy($"{name} apart", Number(box, "around", 360), count))),
                part.About($"{name} aside", Number(box, "turn_by_chance", 0)));
            var lean = part.Plus($"{name} lean", Number(box, "lean", 45), part.About($"{name} steeper", Number(box, "lean_by_chance", 0)));
            place = Value.Of(part.Calculate($"{name} place", "turn", ("from", place), ("around", around), ("tilt", lean)));
            var length = part.Times($"{name} length", Number(box, "length", 0.7), part.Plus($"{name} longer", 1, part.About($"{name} longer by chance", Number(box, "length_by_chance", 0))));
            var thick = Number(box, "thickness", 0.7);
            Name(part, box, "out", name, space with
            {
                It = place, High = part.Times($"{name} high", space.High, length), Wide = part.Times($"{name} wide", space.Wide, thick), Deep = part.Times($"{name} deep", space.Deep, thick)
            });
        });
    }

    private void Piece(Part part, OldBox box, Thing space)
    {
        // The first piece in a function is called like the function, all others like their box.
        var name = Choice(box, "name", "");
        var isFirst = part.Name.Length > 0 && !part.HasPiece;
        var made = part.Act(isFirst || name.Length == 0 ? isFirst ? box.Name : "piece" : name, "make-block", ("at", space.It), ("long", space.High), ("thick", space.Wide), ("material", Text(box, "material")));
        if (space.Deep != space.Wide)
        {
            part.Put(made, "deep", space.Deep);
        }

        if (Text(box, "prefab") is var prefab && !IsEmpty(prefab))
        {
            part.Put(made, "prefab", prefab);
        }

        if (isFirst && name.Length > 0)
        {
            made.Set["called"] = Value.Of(name).ToJson();
        }
        else if (!isFirst && made.Name != (name.Length == 0 ? "piece" : name))
        {
            SayRenamed(box, made);
        }

        part.HasPiece = true;
    }

    private void SayRenamed(OldBox box, Drawn made)
    {
        Say(box, $"What it makes is called \"{made.Name}\" now, because there is another one of its name. What was changed by hand on it does not find it again.");
    }

    /// <summary>Goes on in a function that is called by a name: that of the pieces that come next.</summary>
    private void Name(Part part, OldBox box, string port, string name, Thing space)
    {
        // Where the wires lead to, without what only waits. The same places are the same function, so it calls itself where a circle was.
        var targets = Targets(box, port, []).Order(StringComparer.Ordinal).ToList();
        if (targets.Count == 0)
        {
            return;
        }

        var isSquare = space.Wide == space.Deep;
        var key = $"{string.Join('|', targets)} {isSquare}";
        if (!_functions.TryGetValue(key, out var function))
        {
            _functions.Add(key, function = _drawing.AddFunction(name));
            function.Takes.AddRange([("Place", "place"), ("Length", "number"), .. isSquare ? new[] { ("Thick", "number") } : [("Wide", "number"), ("Deep", "number")], ("Number", "number")]);
            var begin = function.Act("begin", ScriptKinds.Function);
            var wide = Value.Of(begin, isSquare ? "Thick" : "Wide");
            Send(function, box, port, new Thing(ThingKind.Space, Value.Of(begin, "Place")) { High = Value.Of(begin, "Length"), Wide = wide, Deep = isSquare ? wide : Value.Of(begin, "Deep"), Number = Value.Of(begin, "Number") });
        }

        var call = part.Call(name, function, ("Place", space.It), ("Length", space.High), ("Number", space.Number));
        if (call.Name != name)
        {
            SayRenamed(box, call);
        }

        part.Put(call, isSquare ? "Thick" : "Wide", space.Wide);
        if (!isSquare)
        {
            part.Put(call, "Deep", space.Deep);
        }
    }

    private HashSet<string> Targets(OldBox box, string port, HashSet<string> found)
    {
        foreach (var wire in box.Wires.Where(wire => wire.Port == port))
        {
            if (_boxes.TryGetValue(wire.To, out var next) && next.Node == "wait")
            {
                _reached.Add(next.Name);
                if (found.Add($"{wire.To}."))
                {
                    Targets(next, "out", found);
                    found.Remove($"{wire.To}.");
                }
            }
            else
            {
                found.Add($"{wire.To}.{wire.ToPort}");
            }
        }

        return found;
    }
}
