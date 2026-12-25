//
// FlowFormat.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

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

namespace Fluint.Scripts.Playing;

/// <summary>The form of a <c>.flow</c> file: lines of JSON, first one about the flow and then one for each box.</summary>
/// <remarks>
///     Made for Git, like the form of levels: a changed box is a changed line, the boxes are sorted by name, and what is the
///     default is left out. A word that is not known is refused, because it is nearly always a typing mistake.
/// </remarks>
public sealed class FlowFormat : IFlowFormat
{
    private const int Version = 1;
    private const string Header = "fluint_flow";

    private static readonly LineFormat File = new("flow");

    public FlowDocument Read(string path, byte[] content)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(content);
        var lines = File.Split(path, content);
        var flow = File.ReadLine(path, 1, lines[0], ReadHeader);
        var boxes = new List<FlowBox>();
        var names = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 1; i < lines.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(lines[i]))
            {
                continue;
            }

            var box = File.ReadLine(path, i + 1, lines[i], ReadBox);
            if (!names.TryAdd(box.Name, i + 1))
            {
                throw File.Damaged(path, i + 1, $"the box \"{box.Name}\" is already in line {names[box.Name]}");
            }

            boxes.Add(box);
        }

        return flow with { Boxes = [.. boxes] };
    }

    public byte[] Write(FlowDocument flow)
    {
        ArgumentNullException.ThrowIfNull(flow);
        var text = new StringBuilder();
        LineFormat.AddLine(text, writer => WriteHeader(writer, flow));
        foreach (var box in flow.Boxes)
        {
            LineFormat.AddLine(text, writer => WriteBox(writer, box));
        }

        return new UTF8Encoding(false).GetBytes(text.ToString());
    }

    private static FlowDocument ReadHeader(LineFields fields)
    {
        if (fields.Find(Header) is not { ValueKind: JsonValueKind.Number } version || !version.TryGetInt32(out var number))
        {
            throw new FormatException($"a flow starts with {{\"{Header}\":{Version}");
        }

        if (number != Version)
        {
            throw new FormatException($"it has version {number} of the format, and this Fluint knows version {Version}");
        }

        var beat = fields.Number("beat", FlowDocument.DefaultBeat);
        if (beat is not (>= 0.000001 and <= 1e6))
        {
            throw new FormatException("\"beat\" is the time between two beats in seconds, more than 0");
        }

        return new FlowDocument
        {
            About = fields.Text("about") ?? "",
            Takes = fields.Find("takes") == null ? [] : [.. fields.Texts("takes").Select(ReadKind)],
            Beat = beat,
            Grid = fields.Object("grid") is { } grid ? ReadGrid(grid) : null,
            Settings = fields.Map("settings")
        };
    }

    private static StrokeKind ReadKind(string word)
    {
        return Enum.GetValues<StrokeKind>().Cast<StrokeKind?>().FirstOrDefault(kind => WordFor(kind!.Value) == word)
               ?? throw new FormatException($"\"{word}\" in \"takes\" is not known; known are {string.Join(", ", Enum.GetValues<StrokeKind>().Select(kind => WordFor(kind)))}");
    }

    private static CellGridInfo ReadGrid(LineFields fields)
    {
        var layers = ImmutableArray.CreateBuilder<GridLayerInfo>();
        foreach (var (name, json) in fields.Map("layers"))
        {
            layers.Add(new GridLayerInfo(name, Enum.GetValues<GridLayerType>().Cast<GridLayerType?>().FirstOrDefault(type => $"\"{WordFor(type!.Value)}\"" == json)
                                               ?? throw new FormatException($"the layer \"{name}\" is {json} and should be \"small\" (0 to 255), \"whole\" or \"number\"")));
        }

        return LineFormat.ReadGrid(fields) with { Layers = layers.ToImmutable() };
    }

    private static FlowBox ReadBox(LineFields fields)
    {
        var name = fields.Text("name") ?? throw new FormatException("a box needs a \"name\"");
        CheckName(name);
        var node = fields.Text("box") ?? throw new FormatException("\"box\" says what is in it, such as \"count\" or \"flows/spread.flow\"");
        var at = fields.Numbers("at", 2) ?? [0, 0];
        var wires = ImmutableArray.CreateBuilder<FlowWire>();
        if (fields.Object("to") is { } outputs)
        {
            foreach (var port in outputs.Names)
            {
                foreach (var target in outputs.Texts(port))
                {
                    var dot = target.LastIndexOf('.');
                    wires.Add(new FlowWire(port, dot < 0 ? target : target[..dot], dot < 0 ? "in" : target[(dot + 1)..]));
                }
            }

            outputs.CheckAllRead();
        }

        return new FlowBox(name, node, fields.Map("set"), new Vector2((float)at[0], (float)at[1]), wires.ToImmutable());
    }

    private static void CheckName(string name)
    {
        if (!FlowFiles.IsBoxName(name))
        {
            throw new FormatException($"\"{name}\" is no name for a box; it may have letters, digits, spaces, - and _");
        }
    }

    private static void WriteHeader(Utf8JsonWriter writer, FlowDocument flow)
    {
        writer.WriteNumber(Header, Version);
        if (flow.About.Length > 0)
        {
            writer.WriteString("about", flow.About);
        }

        // Only when it says so, also because what is written decides whether something has to grow again.
        if (flow.Takes.Length > 0)
        {
            writer.WriteStartArray("takes");
            foreach (var kind in flow.Takes)
            {
                writer.WriteStringValue(WordFor(kind));
            }

            writer.WriteEndArray();
        }

        writer.WriteNumber("beat", flow.Beat);
        if (flow.Grid is { } grid)
        {
            writer.WriteStartObject("grid");
            LineFormat.WriteGrid(writer, grid);
            writer.WriteStartObject("layers");
            foreach (var layer in grid.Layers.OrderBy(layer => layer.Name, StringComparer.Ordinal))
            {
                writer.WriteString(layer.Name, WordFor(layer.Type));
            }

            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        LineFormat.WriteMap(writer, "settings", flow.Settings);
    }

    private static void WriteBox(Utf8JsonWriter writer, FlowBox box)
    {
        writer.WriteString("name", box.Name);
        writer.WriteString("box", box.Node);
        LineFormat.WriteMap(writer, "set", box.Settings);
        LineFormat.WriteNumbers(writer, "at", box.Position.X, box.Position.Y);
        if (box.Wires.IsDefaultOrEmpty)
        {
            return;
        }

        writer.WriteStartObject("to");
        foreach (var port in box.Wires.GroupBy(wire => wire.Port).OrderBy(port => port.Key, StringComparer.Ordinal))
        {
            writer.WriteStartArray(port.Key);
            foreach (var target in port.Select(wire => $"{wire.To}.{wire.ToPort}").Distinct().Order(StringComparer.Ordinal))
            {
                writer.WriteStringValue(target);
            }

            writer.WriteEndArray();
        }

        writer.WriteEndObject();
    }

    private static string WordFor(Enum type)
    {
        return JsonNamingPolicy.SnakeCaseLower.ConvertName(type.ToString());
    }
}
