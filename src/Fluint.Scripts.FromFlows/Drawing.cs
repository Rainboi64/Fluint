//
// Drawing.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.FromFlows;

/// <summary>A box of the script while it is being drawn.</summary>
/// <param name="called">What it should be called, as long as no other box has the name.</param>
/// <param name="kind">What is in it.</param>
/// <param name="acts">Whether it is in the order of white wires. Others only calculate.</param>
internal sealed class Drawn(string called, string kind, bool acts)
{
    public string Called => called;

    /// <summary>Empty until everything is drawn, except for boxes that pieces are called after.</summary>
    public string Name { get; set; } = "";

    public string Kind => kind;

    public bool Acts => acts;

    public Dictionary<string, string> Set { get; } = [];

    public Dictionary<string, Value> From { get; } = [];

    public Dictionary<string, Drawn> Then { get; } = [];

    /// <summary>For a box that calls it.</summary>
    public Part? Calls { get; init; }
}

/// <summary>What comes after one event, or what is in a function.</summary>
/// <param name="name">The function, or empty.</param>
/// <param name="drawing">All of it.</param>
internal sealed class Part(string name, Drawing drawing)
{
    private readonly Dictionary<string, Value> _known = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Drawn> _variables = new(StringComparer.Ordinal);

    /// <summary>White wires that lead nowhere yet. The next box that acts comes after all of them.</summary>
    private List<(Drawn Box, string Output)> _open = [];

    public string Name => name;

    public List<Drawn> Boxes { get; } = [];

    /// <summary>What a function takes, with the types.</summary>
    public List<(string Name, string Type)> Takes { get; } = [];

    /// <summary>The old boxes that things are in right now, to notice a circle.</summary>
    public HashSet<string> Open { get; } = [];

    /// <summary>Whether a piece was made. The first one in a function is called like the function was called.</summary>
    public bool HasPiece { get; set; }

    /// <summary>What a loop or an event does comes after this.</summary>
    public void GoOnAfter(Drawn box, string output = "")
    {
        _open = [(box, output)];
    }

    public void GoOnAfter(IEnumerable<(Drawn Box, string Output)> ends)
    {
        _open = [.. ends];
    }

    /// <summary>What the next box comes after.</summary>
    public IReadOnlyList<(Drawn Box, string Output)> Ends => _open;

    /// <summary>The loop whose inside is being drawn, right at its beginning.</summary>
    public Drawn Last => _open[^1].Box;

    /// <summary>A box that calculates.</summary>
    public Drawn Calculate(string called, string kind, params ReadOnlySpan<(string Input, Value Value)> inputs)
    {
        return Add(called, kind, false, null, inputs);
    }

    /// <summary>The same calculation is only drawn once.</summary>
    public Value Calculated(string called, string kind, params (string Input, Value Value)[] inputs)
    {
        var key = $"{kind}({string.Join(",", inputs.Select(input => $"{input.Input}={(input.Value.Box is { } box ? Boxes.IndexOf(box) : -1)}.{input.Value.Output}.{input.Value.Variable}.{(input.Value.IsTyped ? input.Value.ToJson() : "")}"))})";
        if (!_known.TryGetValue(key, out var known))
        {
            _known.Add(key, known = Value.Of(Calculate(called, kind, inputs)));
        }

        return known;
    }

    /// <summary>A box that does something, after what was there before.</summary>
    public Drawn Act(string called, string kind, params ReadOnlySpan<(string Input, Value Value)> inputs)
    {
        return Act(called, kind, null, inputs);
    }

    public Drawn Call(string called, Part function, params ReadOnlySpan<(string Input, Value Value)> inputs)
    {
        return Act(called, ScriptKinds.Call + function.Name, function, inputs);
    }

    private Drawn Act(string called, string kind, Part? calls, ReadOnlySpan<(string Input, Value Value)> inputs)
    {
        var box = Add(called, kind, true, calls, inputs);
        foreach (var (before, output) in _open)
        {
            before.Then[output] = box;
        }

        GoOnAfter(box);
        return box;
    }

    /// <summary>Goes both ways, and goes on after both.</summary>
    public void Choose(string called, Value condition, Action yes, Action no)
    {
        var box = Act(called, "if", ("is", condition));
        GoOnAfter(box, "yes");
        yes();
        var ends = _open;
        GoOnAfter(box, "no");
        no();
        _open = [.. ends, .. _open];
    }

    public void Loop(Drawn loop, Action each)
    {
        GoOnAfter(loop, "each");
        each();
        GoOnAfter(loop, "after");
    }

    /// <summary>What a variable or setting has.</summary>
    public Value Get(string variable)
    {
        if (!_variables.TryGetValue(variable, out var box))
        {
            _variables.Add(variable, box = Add(variable, ScriptKinds.Get + variable, false, null, []));
        }

        return Value.Of(box);
    }

    private Drawn Add(string called, string kind, bool acts, Part? calls, ReadOnlySpan<(string Input, Value Value)> inputs)
    {
        var box = new Drawn(called, kind, acts) { Calls = calls };
        if (calls != null || (kind == "make-block" && (name.Length == 0 || HasPiece)))
        {
            // Pieces are called after it, so it comes before all others. Only the first piece in a function is called after the function.
            box.Name = drawing.NameFor(called, name);
        }

        foreach (var (input, value) in inputs)
        {
            Put(box, input, value);
        }

        Boxes.Add(box);
        drawing.CheckSize();
        return box;
    }

    public void Put(Drawn box, string input, Value value)
    {
        if (value.Variable.Length > 0)
        {
            box.From[input] = Get(value.Variable);
        }
        else if (value.IsTyped)
        {
            box.Set[input] = value.ToJson();
        }
        else
        {
            box.From[input] = value;
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Sums. What is known already is not drawn.
    // ---------------------------------------------------------------------------------------------------------

    public Value Plus(string called, Value a, Value b)
    {
        return a.IsTyped && b.IsTyped ? a.Number + b.Number : a.Is(0) ? b : b.Is(0) ? a : Calculated(called, "plus", ("a", a), ("b", b));
    }

    public Value Minus(string called, Value a, Value b)
    {
        return a.IsTyped && b.IsTyped ? a.Number - b.Number : b.Is(0) ? a : a == b ? 0 : Calculated(called, "minus", ("a", a), ("b", b));
    }

    public Value Times(string called, Value a, Value b)
    {
        return a.IsTyped && b.IsTyped ? a.Number * b.Number : a.Is(0) || b.Is(0) ? 0 : a.Is(1) ? b : b.Is(1) ? a : Calculated(called, "times", ("a", a), ("b", b));
    }

    public Value DividedBy(string called, Value a, Value b)
    {
        return a.IsTyped && b.IsTyped ? b.Number == 0 ? 0 : a.Number / b.Number : a.Is(0) || b.Is(0) ? 0 : b.Is(1) ? a : Calculated(called, "divided-by", ("a", a), ("b", b));
    }

    /// <summary>A number from this much less to this much more than 0, by chance.</summary>
    public Value About(string called, Value most)
    {
        return most.Is(0) ? 0 : Value.Of(Calculate(called, "random", ("from", Times($"{called} less", most, -1)), ("to", most)));
    }
}

/// <summary>A script while it is being drawn.</summary>
internal sealed class Drawing
{
    private const int MostBoxes = 2000;

    private readonly HashSet<(string In, string Name)> _names = [];

    /// <summary>What is used of what functions take.</summary>
    private readonly HashSet<(Part Function, string Input)> _needed = [];

    /// <summary>One for every event.</summary>
    public List<Part> Events { get; } = [];

    public List<Part> Functions { get; } = [];

    public List<ScriptVariable> Variables { get; } = [];

    /// <summary>A name that no other box there has.</summary>
    public string NameFor(string called, string function)
    {
        for (var number = 1;; number++)
        {
            var name = number == 1 ? called : string.Create(CultureInfo.InvariantCulture, $"{called} {number}");
            if (_names.Add((function, name)))
            {
                return name;
            }
        }
    }

    public Part AddFunction(string called)
    {
        // Functions and boxes have names of their own, so a stroke that no function has keeps them apart.
        var part = new Part(NameFor(char.ToUpperInvariant(called[0]) + called[1..], "/"), this);
        Functions.Add(part);
        return part;
    }

    public void CheckSize()
    {
        if (Events.Concat(Functions).Sum(part => part.Boxes.Count) > MostBoxes)
        {
            throw new LevelEditException("too_large", $"The script would have more than {MostBoxes} boxes, because many wires lead to the same boxes.", "Draw it anew with functions.");
        }
    }

    public ScriptDocument Finish(ScriptDocument script)
    {
        foreach (var part in Events.Concat(Functions))
        {
            TakeUselessChoicesAway(part);
        }

        var used = FindUsed();
        foreach (var part in Events.Concat(Functions))
        {
            foreach (var box in part.Boxes.Where(box => box.Name.Length == 0 && used.Contains(box)))
            {
                box.Name = NameFor(box.Called, part.Name);
            }
        }

        var boxes = Events.Concat(Functions).SelectMany(part => part.Boxes.Where(used.Contains).Select(box => new ScriptBox(box.Name, part.Name, box.Kind,
            box.Set.Where(value => IsTaken(box, value.Key)).Aggregate(PropertyMap.Empty, (map, value) => map.With(value.Key, value.Value)),
            [.. box.From.Where(wire => IsTaken(box, wire.Key)).OrderBy(wire => wire.Key, StringComparer.Ordinal).Select(wire => new ScriptWire(wire.Key, wire.Value.Box!.Name, wire.Value.Output))],
            [.. box.Then.OrderBy(step => step.Key, StringComparer.Ordinal).Select(step => new ScriptStep(step.Key, step.Value.Name))], Vector2.Zero)));
        return script with
        {
            Boxes = [.. boxes], Variables = [.. Variables],
            Functions = [.. Functions.Select(part => new ScriptFunction(part.Name, [.. part.Takes.Where(pin => _needed.Contains((part, pin.Name))).Select(pin => new ScriptPin(pin.Name, pin.Type))], []))]
        };

        bool IsTaken(Drawn box, string input)
        {
            return box.Calls is not { } function || _needed.Contains((function, input));
        }
    }

    /// <summary>Everything that does something, and what that needs.</summary>
    private HashSet<Drawn> FindUsed()
    {
        var used = new HashSet<Drawn>();
        var waiting = new Queue<Drawn>(Events.Concat(Functions).SelectMany(part => part.Boxes).Where(box => box.Acts || box.Then.Count > 0)); // Or something begins there.
        var partOf = Functions.SelectMany(part => part.Boxes.Select(box => (box, part))).ToDictionary(pair => pair.box, pair => pair.part);
        while (waiting.TryDequeue(out var box))
        {
            if (!used.Add(box))
            {
                continue;
            }

            foreach (var (input, value) in box.From)
            {
                if (box.Calls == null || _needed.Contains((box.Calls, input)))
                {
                    Need(value);
                }
            }
        }

        return used;

        void Need(Value value)
        {
            var source = value.Box!;
            waiting.Enqueue(source);
            if (source.Kind == ScriptKinds.Function && _needed.Add((partOf[source], value.Output)))
            {
                // Whoever has called it already has to give it that as well.
                foreach (var call in used.Where(box => box.Calls == partOf[source]).ToList())
                {
                    if (call.From.TryGetValue(value.Output, out var given))
                    {
                        Need(given);
                    }
                }
            }
        }
    }

    /// <summary>When both ways lead to the same box, or to none, nothing depends on the choice.</summary>
    private static void TakeUselessChoicesAway(Part part)
    {
        while (part.Boxes.Find(box => box.Kind == "if" && box.Then.GetValueOrDefault("yes") == box.Then.GetValueOrDefault("no")) is { } choice)
        {
            var next = choice.Then.GetValueOrDefault("yes");
            part.Boxes.Remove(choice);
            foreach (var box in part.Boxes)
            {
                foreach (var output in box.Then.Where(step => step.Value == choice).Select(step => step.Key).ToList())
                {
                    if (next == null)
                    {
                        box.Then.Remove(output);
                    }
                    else
                    {
                        box.Then[output] = next;
                    }
                }
            }
        }
    }
}
