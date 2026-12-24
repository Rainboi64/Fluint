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
using System.Text.Encodings.Web;
using System.Text.Json;
using Fluint.Layer.Flows;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;

namespace Fluint.Flows.Engine;

/// <summary>The form of a <c>.flow</c> file: lines of JSON, first one about the flow and then one for each box.</summary>
/// <remarks>
///     Made for Git, like the form of levels: a changed box is a changed line, the boxes are sorted by name, and what is the
///     default is left out. A word that is not known is refused, because it is nearly always a typing mistake.
/// </remarks>
public sealed class FlowFormat : IFlowFormat
{
    private const int Version = 1;
    private const string Header = "fluint_flow";

    // What Git writes into a file that it could not merge, always at the start of a line.
    private static readonly string[] ConflictMarkers = ["<<<<<<<", "|||||||", "=======", ">>>>>>>"];

    // Names in other alphabets stay readable. The files are never put into a web page.
    private static readonly JsonWriterOptions Options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public FlowDocument Read(string path, byte[] content)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(content);
        string[] lines;
        try
        {
            lines = new UTF8Encoding(false, true).GetString(content).TrimStart('\uFEFF').Split('\n');
        }
        catch (DecoderFallbackException)
        {
            throw Damaged(path, 1, "it is not text in UTF-8");
        }

        // Before anything else: a file with a conflict has other mistakes as well, but this is the one to correct.
        var conflict = Array.FindIndex(lines, line => ConflictMarkers.Any(marker => line.StartsWith(marker, StringComparison.Ordinal)));
        if (conflict >= 0)
        {
            throw new LevelEditException("merge_conflict", $"\"{path}\" has an unresolved Git merge conflict at line {conflict + 1}.",
                "Choose one of the two versions in Git.");
        }

        var flow = ReadLine(path, 1, lines[0], ReadHeader);
        var boxes = new List<FlowBox>();
        var names = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 1; i < lines.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(lines[i]))
            {
                continue;
            }

            var box = ReadLine(path, i + 1, lines[i], ReadBox);
            if (!names.TryAdd(box.Name, i + 1))
            {
                throw Damaged(path, i + 1, $"the box \"{box.Name}\" is already in line {names[box.Name]}");
            }

            boxes.Add(box);
        }

        return flow with { Boxes = [.. boxes] };
    }

    public byte[] Write(FlowDocument flow)
    {
        ArgumentNullException.ThrowIfNull(flow);
        var text = new StringBuilder();
        AddLine(text, writer => WriteHeader(writer, flow));
        foreach (var box in flow.Boxes)
        {
            AddLine(text, writer => WriteBox(writer, box));
        }

        return new UTF8Encoding(false).GetBytes(text.ToString());
    }

    private static T ReadLine<T>(string path, int number, string line, Func<Fields, T> read)
    {
        try
        {
            using var json = JsonDocument.Parse(line);
            var fields = new Fields(json.RootElement);
            var value = read(fields);
            fields.CheckAllRead();
            return value;
        }
        catch (JsonException exception)
        {
            throw Damaged(path, number, $"it is not complete JSON, at character {exception.BytePositionInLine + 1}");
        }
        catch (FormatException exception)
        {
            throw Damaged(path, number, exception.Message);
        }
    }

    private static FlowDocument ReadHeader(Fields fields)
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

    private static FlowGridInfo ReadGrid(Fields fields)
    {
        var size = fields.Numbers("size", 3) ?? throw new FormatException("the grid needs a \"size\" like [64, 1, 64]: cells to the east, up and south");
        var at = fields.Numbers("at", 3) ?? [0, 0, 0];
        var cell = fields.Number("cell", 1);
        if (size.Any(count => count is < 1 or > int.MaxValue || count != Math.Floor(count)) || cell is not (>= 0.001 and <= 1000))
        {
            throw new FormatException("the size of a grid is three whole numbers of at least 1, and \"cell\" is the length of a side in metres");
        }

        var edge = fields.Text("edge") ?? "empty";
        if (edge is not ("empty" or "wrap"))
        {
            throw new FormatException("\"edge\" is \"empty\" or \"wrap\"");
        }

        var layers = ImmutableArray.CreateBuilder<FlowLayerInfo>();
        foreach (var (name, json) in fields.Map("layers"))
        {
            layers.Add(new FlowLayerInfo(name, Enum.GetValues<FlowLayerType>().Cast<FlowLayerType?>().FirstOrDefault(type => $"\"{WordFor(type!.Value)}\"" == json)
                                               ?? throw new FormatException($"the layer \"{name}\" is {json} and should be \"small\" (0 to 255), \"whole\" or \"number\"")));
        }

        fields.CheckAllRead();
        return new FlowGridInfo((int)size[0], (int)size[1], (int)size[2], new Vector3((float)at[0], (float)at[1], (float)at[2]), (float)cell,
            edge == "wrap", layers.ToImmutable());
    }

    private static FlowBox ReadBox(Fields fields)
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

    // A dot separates the box from the port, a stroke a box from what is inside, and neither may be in a name.
    private static void CheckName(string name)
    {
        if (name.Length is 0 or > 100 || !name.All(letter => char.IsLetterOrDigit(letter) || letter is '-' or '_' or ' '))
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
            WriteNumbers(writer, "size", grid.East, grid.Up, grid.South);
            WriteNumbers(writer, "at", grid.At.X, grid.At.Y, grid.At.Z);
            writer.WriteNumber("cell", grid.CellSize);
            writer.WriteString("edge", grid.Wraps ? "wrap" : "empty");
            writer.WriteStartObject("layers");
            foreach (var layer in grid.Layers.OrderBy(layer => layer.Name, StringComparer.Ordinal))
            {
                writer.WriteString(layer.Name, WordFor(layer.Type));
            }

            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        WriteMap(writer, "settings", flow.Settings);
    }

    private static void WriteBox(Utf8JsonWriter writer, FlowBox box)
    {
        writer.WriteString("name", box.Name);
        writer.WriteString("box", box.Node);
        WriteMap(writer, "set", box.Settings);
        WriteNumbers(writer, "at", box.Position.X, box.Position.Y);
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

    private static void WriteNumbers(Utf8JsonWriter writer, string name, params ReadOnlySpan<float> numbers)
    {
        writer.WriteStartArray(name);
        foreach (var number in numbers)
        {
            writer.WriteNumberValue(number);
        }

        writer.WriteEndArray();
    }

    private static void WriteMap(Utf8JsonWriter writer, string name, PropertyMap map)
    {
        if (map.Count == 0)
        {
            return;
        }

        writer.WriteStartObject(name);
        foreach (var (key, json) in map)
        {
            writer.WritePropertyName(key);
            using var value = JsonDocument.Parse(json); // It may have been written on several lines.
            value.RootElement.WriteTo(writer);
        }

        writer.WriteEndObject();
    }

    private static void AddLine(StringBuilder text, Action<Utf8JsonWriter> write)
    {
        using var stream = new System.IO.MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, Options))
        {
            writer.WriteStartObject();
            write(writer);
            writer.WriteEndObject();
        }

        text.Append(Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length)).Append('\n');
    }

    private static LevelEditException Damaged(string path, int line, string reason)
    {
        return new LevelEditException("damaged_file", $"\"{path}\" is no flow that can be read. Line {line}: {reason}.",
            "Correct the line, or go back to an older version of the file.");
    }

    /// <summary>The fields of a JSON object, and which of them nobody asked for.</summary>
    private sealed class Fields
    {
        private readonly Dictionary<string, JsonElement> _values = new(StringComparer.Ordinal);
        private readonly HashSet<string> _read = [];

        public Fields(JsonElement json)
        {
            if (json.ValueKind != JsonValueKind.Object)
            {
                throw new FormatException("it is not { ... }");
            }

            foreach (var property in json.EnumerateObject())
            {
                if (!_values.TryAdd(property.Name, property.Value))
                {
                    throw new FormatException($"\"{property.Name}\" is in it twice");
                }
            }
        }

        public IEnumerable<string> Names => _values.Keys;

        public void CheckAllRead()
        {
            if (_values.Keys.FirstOrDefault(name => !_read.Contains(name)) is { } unknown)
            {
                throw new FormatException($"\"{unknown}\" is not known here; known are {string.Join(", ", _read)}");
            }
        }

        public JsonElement? Find(string name)
        {
            _read.Add(name);
            return _values.TryGetValue(name, out var value) ? value : null;
        }

        public string? Text(string name)
        {
            return Find(name) switch
            {
                null => null,
                { ValueKind: JsonValueKind.String } value => value.GetString(),
                _ => throw new FormatException($"\"{name}\" should be a text")
            };
        }

        public double Number(string name, double otherwise)
        {
            return Find(name) switch
            {
                null => otherwise,
                { ValueKind: JsonValueKind.Number } value => value.GetDouble(),
                _ => throw new FormatException($"\"{name}\" should be a number")
            };
        }

        public double[]? Numbers(string name, int count)
        {
            if (Find(name) is not { } value)
            {
                return null;
            }

            return value.ValueKind == JsonValueKind.Array && value.GetArrayLength() == count
                                                          && value.EnumerateArray().All(number => number.ValueKind == JsonValueKind.Number)
                ? [.. value.EnumerateArray().Select(number => number.GetDouble())]
                : throw new FormatException($"\"{name}\" should be {count} numbers in [ ]");
        }

        /// <summary>A list of texts. One alone may stand without the brackets.</summary>
        public IEnumerable<string> Texts(string name)
        {
            var value = Find(name)!.Value;
            var items = value.ValueKind == JsonValueKind.Array ? [.. value.EnumerateArray()] : new[] { value };
            return items.All(item => item.ValueKind == JsonValueKind.String)
                ? items.Select(item => item.GetString()!)
                : throw new FormatException($"\"{name}\" should be a list of texts in [ ]");
        }

        public Fields? Object(string name)
        {
            return Find(name) is { } value ? new Fields(value) : null;
        }

        public PropertyMap Map(string name)
        {
            var map = PropertyMap.Empty;
            if (Object(name) is { } fields)
            {
                foreach (var (key, value) in fields._values)
                {
                    map = string.IsNullOrWhiteSpace(key) ? throw new FormatException($"\"{name}\" has a value without a name") : map.With(key, value);
                }
            }

            return map;
        }
    }
}
