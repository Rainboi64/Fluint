//
// OldFlow.cs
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

/// <summary>A wire of an old flow, seen from the box it starts at.</summary>
internal sealed record OldWire(string Port, string To, string ToPort);

/// <summary>A box of an old flow.</summary>
internal sealed record OldBox(string Name, string Node, PropertyMap Set, ImmutableArray<OldWire> Wires)
{
    public const string Extension = ".flow";

    /// <summary>Whether another flow is in it.</summary>
    public bool IsFlow => Node.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);

    /// <summary>A setting as it is written, or null.</summary>
    public string? this[string setting] => Set[setting];
}

/// <summary>A <c>.flow</c> file, as Fluint had them before there were scripts: boxes that send things along wires.</summary>
internal sealed record OldFlow
{
    private const int DeepestInside = 16;

    private static readonly LineFormat File = new("flow");

    public string About { get; init; } = "";

    /// <summary>What it says that it grows from. Empty when it says nothing.</summary>
    public ImmutableArray<StrokeKind> Takes { get; init; } = [];

    public double Beat { get; init; } = 1;

    /// <summary>With its layers.</summary>
    public CellGridInfo? Grid { get; init; }

    public PropertyMap Settings { get; init; } = PropertyMap.Empty;

    public ImmutableArray<OldBox> Boxes { get; init; } = [];

    /// <exception cref="LevelEditException">It is damaged; says in which line.</exception>
    public static OldFlow Read(string path, byte[] content)
    {
        var lines = File.Split(path, content);
        var flow = File.ReadLine(path, 1, lines[0], ReadHeader);
        var boxes = lines.Index().Skip(1).Where(line => !string.IsNullOrWhiteSpace(line.Item)).Select(line => File.ReadLine(path, line.Index + 1, line.Item, ReadBox)).ToImmutableArray();
        return boxes.GroupBy(box => box.Name).FirstOrDefault(same => same.Count() > 1) is { } twice
            ? throw File.Damaged(path, 1, $"there are two boxes \"{twice.Key}\"")
            : flow with { Boxes = boxes };
    }

    private static OldFlow ReadHeader(LineFields fields)
    {
        if (fields.Number("fluint_flow", 0) != 1)
        {
            throw new FormatException("a flow starts with {\"fluint_flow\":1");
        }

        return new OldFlow
        {
            About = fields.Text("about") ?? "", Beat = fields.Number("beat", 1), Settings = fields.Map("settings"),
            Takes = fields.Find("takes") == null ? [] : [.. fields.Texts("takes").Select(word => Enum.Parse<StrokeKind>(word, true)).Distinct().Order()],
            Grid = fields.Object("grid") is { } grid ? ReadGrid(grid) : null
        };
    }

    private static CellGridInfo ReadGrid(LineFields fields)
    {
        var layers = fields.Map("layers").Select(layer => new GridLayerInfo(layer.Key, layer.Value switch
        {
            "\"small\"" => GridLayerType.Small,
            "\"whole\"" => GridLayerType.Whole,
            _ => GridLayerType.Number
        })).ToImmutableArray();
        return LineFormat.ReadGrid(fields) with { Layers = layers };
    }

    private static OldBox ReadBox(LineFields fields)
    {
        _ = fields.Find("at"); // The script is drawn anew.
        var wires = ImmutableArray.CreateBuilder<OldWire>();
        if (fields.Object("to") is { } outputs)
        {
            foreach (var port in outputs.Names)
            {
                foreach (var target in outputs.Texts(port))
                {
                    var dot = target.LastIndexOf('.');
                    wires.Add(new OldWire(port, dot < 0 ? target : target[..dot], dot < 0 ? "in" : target[(dot + 1)..]));
                }
            }
        }

        return new OldBox(fields.Text("name") ?? throw new FormatException("a box needs a \"name\""), fields.Text("box") ?? throw new FormatException("a box needs \"box\", which says what is in it"),
            fields.Map("set"), wires.ToImmutable());
    }

    /// <summary>The same flow without other flows in it: their boxes take the place of the box that they were in.</summary>
    /// <param name="read">Reads another flow, or gives null.</param>
    /// <param name="say">Gets what is wrong with a box.</param>
    public OldFlow Flat(Func<string, OldFlow?> read, Action<string, string> say)
    {
        return Flat(read, say, 0);
    }

    private OldFlow Flat(Func<string, OldFlow?> read, Action<string, string> say, int depth)
    {
        var boxes = Boxes.ToDictionary(box => box.Name);
        foreach (var outer in Boxes.Where(box => box.IsFlow))
        {
            boxes.Remove(outer.Name);
            if (depth >= DeepestInside || read(outer.Node) is not { } inner)
            {
                say(outer.Name, depth >= DeepestInside ? "Its flow is inside of itself." : $"There is no flow \"{outer.Node}\".");
                continue;
            }

            inner = inner.Flat(read, (box, text) => say(NameIn(outer, box), text), depth + 1);
            foreach (var box in inner.Boxes)
            {
                // A setting of the inner flow is what the outer box says, or what the inner flow says itself.
                var set = box.Set.Aggregate(PropertyMap.Empty, (map, setting) => map.With(setting.Key, SettingOf(setting.Value) is { } name ? outer[name] ?? inner.Settings[name] ?? "0" : setting.Value));
                var wires = box.Node == "output"
                    ? [.. outer.Wires.Where(wire => wire.Port == box.Name).Select(wire => wire with { Port = "out" })]
                    : box.Wires.Select(wire => wire with { To = NameIn(outer, wire.To) }).ToImmutableArray();
                boxes[NameIn(outer, box.Name)] = new OldBox(NameIn(outer, box.Name), box.Node, set, wires);
            }

            foreach (var box in boxes.Values.ToList())
            {
                // Only what was outside leads into it by the name of an input.
                boxes[box.Name] = box with { Wires = [.. box.Wires.Select(wire => wire.To == outer.Name ? new OldWire(wire.Port, NameIn(outer, wire.ToPort), "in") : wire)] };
            }
        }

        return this with { Boxes = [.. boxes.Values.OrderBy(box => box.Name, StringComparer.Ordinal)] };

        static string NameIn(OldBox outer, string name)
        {
            return $"{outer.Name} - {name}";
        }
    }

    /// <summary>The name of the setting of the flow that <c>"$name"</c> stands for, or null for anything else.</summary>
    public static string? SettingOf(string? json)
    {
        return json != null && json.StartsWith("\"$", StringComparison.Ordinal) ? JsonSerializer.Deserialize<string>(json)![1..] : null;
    }
}

/// <summary>A number or a text in the script: typed, or from a wire.</summary>
internal readonly record struct Value
{
    private readonly string? _output;
    private readonly string? _variable;

    private Value(double number, string? text, Drawn? box, string output, string variable)
    {
        (Number, Text, Box, _output, _variable) = (number, text, box, output, variable);
    }

    public double Number { get; }

    public string? Text { get; }

    /// <summary>The box it comes from, or null.</summary>
    public Drawn? Box { get; }

    public string Output => _output ?? "";

    /// <summary>The variable it is, or empty.</summary>
    public string Variable => _variable ?? "";

    public bool IsTyped => Box == null && Variable.Length == 0;

    public static implicit operator Value(double number)
    {
        return new Value(number, null, null, "", "");
    }

    public static Value Of(string text)
    {
        return new Value(0, text, null, "", "");
    }

    public static Value OfTruth(bool value)
    {
        return new Value(value ? 1 : 0, null, null, "truth", "");
    }

    public static Value Of(Drawn box, string output = "")
    {
        return new Value(0, null, box, output, "");
    }

    public static Value OfVariable(string name)
    {
        return new Value(0, null, null, "", name);
    }

    public bool Is(double number)
    {
        return IsTyped && Text == null && Number == number;
    }

    public string ToJson()
    {
        return Output == "truth" && Box == null ? Number != 0 ? "true" : "false" : Text != null ? JsonSerializer.Serialize(Text) : Number.ToString("R", CultureInfo.InvariantCulture);
    }
}
