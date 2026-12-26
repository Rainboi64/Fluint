//
// OldBoxes.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Properties;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Engine;

/// <summary>
///     Turns the boxes of files from before there was one way to get and set a property into those there are now. This is the only place that still knows
///     their names. Whoever saves such a script saves it with the new ones.
/// </summary>
internal static class OldBoxes
{
    // Which property an old box sets, how its two inputs are called, and whether the first one is the name of a joint.
    private static (string Property, string Of, string To, bool IsNamed)? SetterOf(string kind)
    {
        return kind switch
        {
            "set-material" => ("material", "block", "material", false),
            "set-class" => ("class", "block", "class", false),
            "set-motor-speed" => ("motor.speed", "joint", "speed", true),
            "set-motor-place" => ("motor_place.to", "joint", "place", true),
            "set-joint-friction" => ("joint_resistance.friction", "joint", "friction", true),
            _ => null
        };
    }

    // Which property each output of an old box was, and how its input is called.
    private static (string Of, bool IsNamed, (string Output, string Property)[] Outputs)? ReaderOf(string kind)
    {
        return kind switch
        {
            "about-block" => ("block", false, [("exists", "exists"), ("name", "name"), ("material", "material"), ("class", "class"), ("group", "group")]),
            "joint" => ("name", true, [("exists", "exists"), ("value", "joint.at"), ("speed", "joint.speed")]),
            "speed-of" => ("block", false, [("speed", "going.speed"), ("along", "going.along"), ("turning", "going.turning"), ("loose", "loose"), ("rests", "going.rests")]),
            _ => null
        };
    }

    /// <summary>Whether there was a box of this name that is another one now.</summary>
    public static bool Knows(string kind)
    {
        return SetterOf(kind) != null || ReaderOf(kind) != null || kind is "set-property" or "property-of" or "set-loose";
    }

    public static ScriptDocument Turn(ScriptDocument script)
    {
        return script.Boxes.Any(box => Knows(box.Kind)) ? script with { Boxes = [.. script.Boxes.GroupBy(box => box.In, StringComparer.Ordinal).SelectMany(part => new Drawing([.. part], script.Notes).Turn())] } : script;
    }

    /// <summary>The boxes of one function, or those outside of all.</summary>
    private sealed class Drawing(List<ScriptBox> boxes, ImmutableArray<ScriptNote> notes)
    {
        private readonly HashSet<string> _names = [.. boxes.Select(box => box.Name), .. notes.Where(note => note.In == boxes[0].In).Select(note => note.Name)];
        private readonly Dictionary<string, string> _items = new(StringComparer.Ordinal);
        private readonly Dictionary<(string, string), ScriptWire> _moved = [];
        private readonly List<ScriptBox> _now = [];

        public IEnumerable<ScriptBox> Turn()
        {
            foreach (var box in boxes)
            {
                if (SetterOf(box.Kind) is { } setter)
                {
                    TurnSetter(box, setter.Property, setter.Of, setter.To, setter.IsNamed);
                }
                else if (ReaderOf(box.Kind) is { } reader)
                {
                    TurnReader(box, reader.Of, reader.IsNamed, reader.Outputs);
                }
                else if (box.Kind is "set-property" or "property-of")
                {
                    TurnOwn(box);
                }
                else if (box.Kind == "set-loose")
                {
                    TurnLoose(box);
                }
                else
                {
                    _now.Add(box);
                }
            }

            return _now.Select(box => box.From.Any(wire => _moved.ContainsKey((wire.Box, wire.Output)))
                ? box with { From = [.. box.From.Select(wire => _moved.TryGetValue((wire.Box, wire.Output), out var other) ? other with { Input = wire.Input } : wire)] } : box);
        }

        private void TurnSetter(ScriptBox box, string property, string of, string to, bool isNamed)
        {
            _now.Add(Renamed(box, of, to, isNamed) with { Kind = ScriptKinds.SetProperty + property });
        }

        // Every output becomes a box of its own, and the first of them keeps the name.
        private void TurnReader(ScriptBox box, string of, bool isNamed, (string Output, string Property)[] all)
        {
            var outputs = all.ToDictionary(pair => pair.Output, pair => pair.Property, StringComparer.Ordinal);
            var used = boxes.SelectMany(other => other.From).Where(wire => wire.Box == box.Name).Select(wire => wire.Output).Where(outputs.ContainsKey).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            used = used.Count == 0 ? [all[0].Output] : used;
            var pointing = Renamed(box, of, "", isNamed);
            for (var i = 0; i < used.Count; i++)
            {
                var one = pointing with { Name = i == 0 ? box.Name : Free($"{box.Name} {used[i]}"), Kind = ScriptKinds.GetProperty + outputs[used[i]], Position = box.Position + new Vector2(0, i * 90) };
                _now.Add(one);
                _moved[(box.Name, used[i])] = new ScriptWire("", one.Name, "value");
                if (outputs[used[i]] == "going.turning")
                {
                    // It was turns in a second, and everything else counts them in a minute.
                    var less = new ScriptBox(Free($"{box.Name} in a second"), box.In, "divided-by", PropertyMap.Empty.With("b", "60"), [new ScriptWire("a", one.Name, "value")], [], one.Position + new Vector2(0, 90));
                    _now.Add(less);
                    _moved[(box.Name, used[i])] = new ScriptWire("", less.Name, "");
                }
            }
        }

        private void TurnOwn(ScriptBox box)
        {
            // A name that only comes about while it runs is no property. The box stays then, and the checker says so.
            if (box.From.Any(wire => wire.Input == "property") || box.Set["property"] is not { } json || ScriptTypes.Read(ScriptTypes.Text, json) is not string { Length: > 0 } property)
            {
                _now.Add(box);
                return;
            }

            var isSet = box.Kind == "set-property";
            _now.Add(Renamed(box with { Set = box.Set.Without("property") }, "block", "", false) with { Kind = (isSet ? ScriptKinds.SetProperty : ScriptKinds.GetProperty) + ItemCatalog.Own + property });
            if (!isSet)
            {
                _moved[(box.Name, "value")] = _moved[(box.Name, "")] = new ScriptWire("", box.Name, "value");
            }
        }

        private void TurnLoose(ScriptBox box)
        {
            var isLoose = box.From.FirstOrDefault(wire => wire.Input == "loose");
            var isHeld = isLoose == null && box.Set["loose"] == "false";
            var isApart = box.From.FirstOrDefault(wire => wire.Input == "apart");
            if (isHeld || (isApart == null && box.Set["apart"] != "true"))
            {
                var plain = box with { Set = box.Set.Without("apart"), From = [.. box.From.Where(wire => wire.Input != "apart")] };
                _now.Add(Renamed(plain with { Set = isLoose == null && plain.Set["loose"] == null ? plain.Set.With("loose", "true") : plain.Set }, "block", "loose", false) with { Kind = $"{ScriptKinds.SetProperty}loose" });
                return;
            }

            // Whether each piece falls for itself also says that it is loose.
            var apart = box with { Name = isLoose == null ? box.Name : Free($"{box.Name} apart"), Set = box.Set.Without("loose"), From = [.. box.From.Where(wire => wire.Input != "loose")] };
            _now.Add(Renamed(apart, "block", "apart", false) with { Kind = $"{ScriptKinds.SetProperty}loose.apart" });
            if (isLoose == null)
            {
                return;
            }

            var hold = Renamed(box with { Name = Free($"{box.Name} held"), Set = box.Set.Without("apart").With("loose", "false"), From = [.. box.From.Where(wire => wire.Input is not ("apart" or "loose"))], Position = box.Position + new Vector2(0, 90) }, "block", "loose", false);
            _now.Add(hold with { Kind = $"{ScriptKinds.SetProperty}loose" });
            _now.Add(new ScriptBox(box.Name, box.In, "if", PropertyMap.Empty, [new ScriptWire("is", isLoose.Box, isLoose.Output)], [new ScriptStep("no", hold.Name), new ScriptStep("yes", apart.Name)], box.Position - new Vector2(180, 0)));
        }

        // The same box with the names that the pins have now.
        private ScriptBox Renamed(ScriptBox box, string of, string to, bool isNamed)
        {
            var wires = box.From.Select(wire => wire with { Input = wire.Input == of ? "item" : wire.Input == to ? "to" : wire.Input }).ToList();
            var set = box.Set[to] is { } value ? box.Set.Without(to).With("to", value) : box.Set;
            if (isNamed)
            {
                set = set.Without(of);
                wires.RemoveAll(wire => wire.Input == "item");
                if (Pointer(box, of) is { } item)
                {
                    wires.Add(new ScriptWire("item", item, ""));
                }
            }

            return box with { Set = set, From = [.. wires.OrderBy(wire => wire.Input, StringComparer.Ordinal)] };
        }

        // The box that points at a joint, for a box that had its name.
        private string? Pointer(ScriptBox box, string of)
        {
            var place = box.Position + new Vector2(-180, 110);
            if (box.From.FirstOrDefault(wire => wire.Input == of) is { } called)
            {
                var finder = new ScriptBox(Free($"{box.Name} joint"), box.In, "find-block", PropertyMap.Empty, [called with { Input = "name" }], [], place);
                _now.Add(finder);
                return finder.Name;
            }

            if (box.Set[of] is not { } json || ScriptTypes.Read(ScriptTypes.Text, json) is not string { Length: > 0 } name)
            {
                return null;
            }

            if (!_items.TryGetValue(name, out var known))
            {
                known = Free(ScriptBox.IsName(name) ? name : "joint");
                _items.Add(name, known);
                _now.Add(new ScriptBox(known, box.In, ScriptKinds.Item, PropertyMap.Empty.With("name", json), [], [], place));
            }

            return known;
        }

        private string Free(string name)
        {
            name = name.Length > 90 ? name[..90] : name;
            var free = name;
            for (var i = 2; !_names.Add(free); i++)
            {
                free = $"{name} {i}";
            }

            return free;
        }
    }
}
