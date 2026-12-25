//
// LineFormat.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;

namespace Fluint.Layer.Scripts;

/// <summary>Files with one JSON object in each line, as scripts are saved: reading them with messages that name the line, and writing them.</summary>
/// <param name="kind">What the file is, for the messages: <c>script</c>.</param>
public sealed class LineFormat(string kind)
{
    // What Git writes into a file that it could not merge, always at the start of a line.
    private static readonly string[] ConflictMarkers = ["<<<<<<<", "|||||||", "=======", ">>>>>>>"];

    // Names in other alphabets stay readable. The files are never put into a web page.
    private static readonly JsonWriterOptions Options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <exception cref="LevelEditException">It is not text, or has a merge conflict.</exception>
    public string[] Split(string path, byte[] content)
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
        return conflict < 0 ? lines : throw new LevelEditException("merge_conflict", $"\"{path}\" has an unresolved Git merge conflict at line {conflict + 1}.",
            "Choose one of the two versions in Git.");
    }

    /// <param name="path">For the message.</param>
    /// <param name="number">The number of the line, from 1.</param>
    /// <param name="line">The line.</param>
    /// <param name="read">Makes something of it. A <see cref="FormatException" /> says what is wrong. What it does not ask for is refused, because it is nearly always a typing mistake.</param>
    public T ReadLine<T>(string path, int number, string line, Func<LineFields, T> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        try
        {
            using var json = JsonDocument.Parse(line);
            var fields = new LineFields(json.RootElement);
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

    public LevelEditException Damaged(string path, int line, string reason)
    {
        return new LevelEditException("damaged_file", $"\"{path}\" is no {kind} that can be read. Line {line}: {reason}.",
            "Correct the line, or go back to an older version of the file.");
    }

    public static void AddLine(StringBuilder text, Action<Utf8JsonWriter> write)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(write);
        using var stream = new System.IO.MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, Options))
        {
            writer.WriteStartObject();
            write(writer);
            writer.WriteEndObject();
        }

        text.Append(Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length)).Append('\n');
    }

    public static void WriteNumbers(Utf8JsonWriter writer, string name, params ReadOnlySpan<float> numbers)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStartArray(name);
        foreach (var number in numbers)
        {
            writer.WriteNumberValue(number);
        }

        writer.WriteEndArray();
    }

    /// <summary>The size and the place of a grid. Its layers are read by whoever knows how they are written.</summary>
    public static CellGridInfo ReadGrid(LineFields fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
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

        fields.CheckAllRead();
        return new CellGridInfo((int)size[0], (int)size[1], (int)size[2], new Vector3((float)at[0], (float)at[1], (float)at[2]), (float)cell, edge == "wrap", []);
    }

    /// <summary>The same the other way round, into an object that was started.</summary>
    public static void WriteGrid(Utf8JsonWriter writer, CellGridInfo grid)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(grid);
        WriteNumbers(writer, "size", grid.East, grid.Up, grid.South);
        WriteNumbers(writer, "at", grid.At.X, grid.At.Y, grid.At.Z);
        writer.WriteNumber("cell", grid.CellSize);
        writer.WriteString("edge", grid.Wraps ? "wrap" : "empty");
    }

    /// <summary>A value that is JSON already. It may have been written on several lines.</summary>
    public static void WriteJson(Utf8JsonWriter writer, string name, string json)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WritePropertyName(name);
        using var value = JsonDocument.Parse(json);
        value.RootElement.WriteTo(writer);
    }

    /// <summary>Nothing at all when the map is empty.</summary>
    public static void WriteMap(Utf8JsonWriter writer, string name, PropertyMap map)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(map);
        if (map.Count == 0)
        {
            return;
        }

        writer.WriteStartObject(name);
        foreach (var (key, json) in map)
        {
            WriteJson(writer, key, json);
        }

        writer.WriteEndObject();
    }
}

/// <summary>The fields of a JSON object, and which of them nobody asked for.</summary>
public sealed class LineFields
{
    private readonly Dictionary<string, JsonElement> _values = new(StringComparer.Ordinal);
    private readonly HashSet<string> _read = [];

    public LineFields(JsonElement json)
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

    public LineFields? Object(string name)
    {
        return Find(name) is { } value ? new LineFields(value) : null;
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
