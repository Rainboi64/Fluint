//
// ScriptFormat.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using System.Text.Json;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Engine;

/// <summary>The form of a <c>.script</c> file: lines of JSON, first one about the script, then variables, functions and boxes.</summary>
/// <remarks>All words of the file are in here. Whether they make sense is up to <see cref="ScriptChecker" />.</remarks>
public sealed class ScriptFormat : IScriptFormat
{
    private const int Version = 1;
    private const string Header = "fluint_script";

    private static readonly LineFormat File = new("script");

    public ScriptDocument Read(string path, byte[] content)
    {
        var lines = File.Split(path, content);
        var script = File.ReadLine(path, 1, lines[0], ReadHeader);
        var variables = new List<ScriptVariable>();
        var functions = new List<ScriptFunction>();
        var boxes = new List<ScriptBox>();
        var notes = new List<ScriptNote>();
        var known = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 1; i < lines.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(lines[i]))
            {
                continue;
            }

            var name = File.ReadLine(path, i + 1, lines[i], fields =>
            {
                if (fields.Names.Contains("variable"))
                {
                    variables.Add(ReadVariable(fields));
                    return $"the variable \"{variables[^1].Name}\"";
                }

                if (fields.Names.Contains("function"))
                {
                    functions.Add(ReadFunction(fields));
                    return $"the function \"{functions[^1].Name}\"";
                }

                if (fields.Names.Contains("comment"))
                {
                    notes.Add(ReadNote(fields));
                    return $"the comment \"{notes[^1].Name}\"{(notes[^1].In.Length == 0 ? "" : $" in \"{notes[^1].In}\"")}";
                }

                boxes.Add(ReadBox(fields));
                return $"the box \"{boxes[^1].Name}\"{(boxes[^1].In.Length == 0 ? "" : $" in \"{boxes[^1].In}\"")}";
            });
            if (!known.TryAdd(name, i + 1))
            {
                throw File.Damaged(path, i + 1, $"{name} is already in line {known[name]}");
            }
        }

        return OldBoxes.Turn(script with { Variables = [.. variables], Functions = [.. functions], Boxes = [.. boxes], Notes = [.. notes] });
    }

    public byte[] Write(ScriptDocument script)
    {
        ArgumentNullException.ThrowIfNull(script);
        var text = new StringBuilder();
        LineFormat.AddLine(text, writer => WriteHeader(writer, script));
        foreach (var variable in script.Variables)
        {
            LineFormat.AddLine(text, writer => WriteVariable(writer, variable));
        }

        foreach (var function in script.Functions)
        {
            LineFormat.AddLine(text, writer => WriteFunction(writer, function));
        }

        foreach (var box in script.Boxes)
        {
            LineFormat.AddLine(text, writer => WriteBox(writer, box));
        }

        foreach (var note in script.Notes)
        {
            LineFormat.AddLine(text, writer => WriteNote(writer, note));
        }

        return new UTF8Encoding(false).GetBytes(text.ToString());
    }

    private static ScriptDocument ReadHeader(LineFields fields)
    {
        if (fields.Find(Header) is not { ValueKind: JsonValueKind.Number } version || !version.TryGetInt32(out var number))
        {
            throw new FormatException($"a script starts with {{\"{Header}\":{Version}");
        }

        if (number != Version)
        {
            throw new FormatException($"it has version {number} of the format, and this Fluint knows version {Version}");
        }

        var beat = fields.Number("beat", ScriptDocument.DefaultBeat);
        var grid = fields.Object("grid");
        var gridName = grid?.Text("name") is { } name ? Named(name, "the grid") : "";
        var hasSize = gridName.Length == 0 || grid!.Names.Contains("size");
        if (!hasSize && grid != null)
        {
            grid.CheckAllRead(); // Somebody else brings it.
        }

        return new ScriptDocument
        {
            About = fields.Text("about") ?? "",
            Beat = beat is >= 0.000001 and <= 1e6 ? beat : throw new FormatException("\"beat\" is the time between two beats in seconds, more than 0"),
            Grid = grid != null && hasSize ? LineFormat.ReadGrid(grid) : null, GridName = gridName
        };
    }

    private static ScriptVariable ReadVariable(LineFields fields)
    {
        var name = Named(fields.Text("variable"), "a variable");
        var type = fields.Text("type") ?? throw new FormatException($"\"type\" says what the variable is, such as {string.Join(", ", ScriptTypes.All.Take(4).Select(known => $"\"{known.Name}\""))}");
        var per = fields.Text("per") switch
        {
            null or "script" => ScriptPer.Script,
            "cell" => ScriptPer.Cell,
            "run" => ScriptPer.Run,
            var word => throw new FormatException($"\"per\" is \"{word}\" and should be \"cell\", \"run\", or left out")
        };
        return new ScriptVariable(name, type, per, fields.Find("default")?.GetRawText())
        {
            IsShared = fields.Text("of") switch
            {
                null or "script" => false,
                "level" => true,
                var word => throw new FormatException($"\"of\" is \"{word}\" and should be \"level\", or left out")
            },
            IsSetting = fields.Find("setting") switch
            {
                null => false,
                { ValueKind: JsonValueKind.True or JsonValueKind.False } truth => truth.GetBoolean(),
                _ => throw new FormatException("\"setting\" should be true or false")
            },
            Min = OrNull(fields.Number("min", double.NaN)), Max = OrNull(fields.Number("max", double.NaN)), About = fields.Text("about") ?? ""
        };

        static double? OrNull(double number)
        {
            return double.IsNaN(number) ? null : number;
        }
    }

    private static ScriptFunction ReadFunction(LineFields fields)
    {
        return new ScriptFunction(Named(fields.Text("function"), "a function"), ReadPins(fields, "takes"), ReadPins(fields, "gives")) { About = fields.Text("about") ?? "" };
    }

    private static ImmutableArray<ScriptPin> ReadPins(LineFields fields, string list)
    {
        if (fields.Find(list) is not { } json)
        {
            return [];
        }

        if (json.ValueKind != JsonValueKind.Array)
        {
            throw new FormatException($"\"{list}\" should be a list like [{{\"name\":\"Length\",\"type\":\"number\"}}]");
        }

        var pins = ImmutableArray.CreateBuilder<ScriptPin>();
        foreach (var item in json.EnumerateArray())
        {
            var pin = new LineFields(item);
            var name = Named(pin.Text("name"), $"each of \"{list}\"");
            if (pins.Any(other => other.Name == name))
            {
                throw new FormatException($"\"{name}\" is in \"{list}\" twice");
            }

            pins.Add(new ScriptPin(name, pin.Text("type") ?? throw new FormatException($"\"{name}\" in \"{list}\" needs a \"type\""), pin.Find("default")?.GetRawText(), pin.Text("about") ?? ""));
            pin.CheckAllRead();
        }

        return pins.ToImmutable();
    }

    private static ScriptBox ReadBox(LineFields fields)
    {
        var name = Named(fields.Text("name"), "a box");
        var kind = fields.Text("box") ?? throw new FormatException("\"box\" says what it is, such as \"if\", \"set:Fire\" or \"call:Branch\"");
        var at = fields.Numbers("at", 2) ?? [0, 0];
        var from = new List<ScriptWire>();
        if (fields.Object("from") is { } inputs)
        {
            foreach (var input in inputs.Names)
            {
                var (box, output) = Split(inputs.Text(input)!);
                from.Add(new ScriptWire(input, box, output));
                inputs.Find(input);
            }
        }

        var then = new List<ScriptStep>();
        if (fields.Find("then") is { ValueKind: JsonValueKind.String } only)
        {
            then.Add(new ScriptStep("", only.GetString()!));
        }
        else if (fields.Object("then") is { } outputs)
        {
            then.AddRange(outputs.Names.Select(output => new ScriptStep(output, outputs.Text(output)!)));
        }

        return new ScriptBox(name, fields.Text("in") ?? "", kind, fields.Map("set"), [.. from.OrderBy(wire => wire.Input, StringComparer.Ordinal)],
            [.. then.OrderBy(step => step.Output, StringComparer.Ordinal)], new Vector2((float)at[0], (float)at[1]));
    }

    /// <summary>Names have no dots, so the first one ends the box.</summary>
    private static (string Box, string Output) Split(string source)
    {
        var dot = source.IndexOf('.');
        return dot < 0 ? (source, "") : (source[..dot], source[(dot + 1)..]);
    }

    private static string Named(string? name, string what)
    {
        return name == null ? throw new FormatException($"{what} needs a name")
            : ScriptBox.IsName(name) ? name : throw new FormatException($"\"{name}\" is no name for {what}; it may have letters, digits, spaces, - and _");
    }

    private static void WriteHeader(Utf8JsonWriter writer, ScriptDocument script)
    {
        writer.WriteNumber(Header, Version);
        WriteText(writer, "about", script.About);
        if (script.Beat != ScriptDocument.DefaultBeat)
        {
            writer.WriteNumber("beat", script.Beat);
        }

        if (script.HasGrid)
        {
            writer.WriteStartObject("grid");
            WriteText(writer, "name", script.GridName);
            if (script.Grid is { } grid)
            {
                LineFormat.WriteGrid(writer, grid);
            }

            writer.WriteEndObject();
        }
    }

    private static void WriteVariable(Utf8JsonWriter writer, ScriptVariable variable)
    {
        writer.WriteString("variable", variable.Name);
        writer.WriteString("type", variable.Type);
        if (variable.Per != ScriptPer.Script)
        {
            writer.WriteString("per", variable.Per == ScriptPer.Cell ? "cell" : "run");
        }

        if (variable.IsShared)
        {
            writer.WriteString("of", "level");
        }

        if (variable.Default is { } json)
        {
            LineFormat.WriteJson(writer, "default", json);
        }

        if (variable.IsSetting)
        {
            writer.WriteBoolean("setting", true);
        }

        if (variable.Min is { } least)
        {
            writer.WriteNumber("min", least);
        }

        if (variable.Max is { } most)
        {
            writer.WriteNumber("max", most);
        }

        WriteText(writer, "about", variable.About);
    }

    private static void WriteFunction(Utf8JsonWriter writer, ScriptFunction function)
    {
        writer.WriteString("function", function.Name);
        WriteText(writer, "about", function.About);
        WritePins(writer, "takes", function.Takes);
        WritePins(writer, "gives", function.Gives);
    }

    private static void WritePins(Utf8JsonWriter writer, string list, ImmutableArray<ScriptPin> pins)
    {
        if (pins.IsDefaultOrEmpty)
        {
            return;
        }

        writer.WriteStartArray(list);
        foreach (var pin in pins)
        {
            writer.WriteStartObject();
            writer.WriteString("name", pin.Name);
            writer.WriteString("type", pin.Type);
            if (pin.Default is { } json)
            {
                LineFormat.WriteJson(writer, "default", json);
            }

            WriteText(writer, "about", pin.About);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private static void WriteBox(Utf8JsonWriter writer, ScriptBox box)
    {
        WriteText(writer, "in", box.In);
        writer.WriteString("name", box.Name);
        writer.WriteString("box", box.Kind);
        LineFormat.WriteMap(writer, "set", box.Set);
        if (!box.From.IsDefaultOrEmpty)
        {
            writer.WriteStartObject("from");
            foreach (var wire in box.From)
            {
                writer.WriteString(wire.Input, wire.Output.Length == 0 ? wire.Box : $"{wire.Box}.{wire.Output}");
            }

            writer.WriteEndObject();
        }

        LineFormat.WriteNumbers(writer, "at", box.Position.X, box.Position.Y);
        if (box.Then.IsDefaultOrEmpty)
        {
            return;
        }

        if (box.Then is [{ Output: "" } only])
        {
            writer.WriteString("then", only.Box);
            return;
        }

        writer.WriteStartObject("then");
        foreach (var step in box.Then)
        {
            writer.WriteString(step.Output, step.Box);
        }

        writer.WriteEndObject();
    }

    private static ScriptNote ReadNote(LineFields fields)
    {
        var (at, size) = (fields.Numbers("at", 2) ?? [0, 0], fields.Numbers("size", 2) ?? [200, 100]);
        return new ScriptNote(Named(fields.Text("comment"), "a comment"), fields.Text("in") ?? "", fields.Text("text") ?? "", new Vector2((float)at[0], (float)at[1]),
            size[0] > 0 && size[1] > 0 ? new Vector2((float)size[0], (float)size[1]) : throw new FormatException("the \"size\" of a comment is two numbers of more than 0"));
    }

    private static void WriteNote(Utf8JsonWriter writer, ScriptNote note)
    {
        WriteText(writer, "in", note.In);
        writer.WriteString("comment", note.Name);
        WriteText(writer, "text", note.Text);
        LineFormat.WriteNumbers(writer, "at", note.Position.X, note.Position.Y);
        LineFormat.WriteNumbers(writer, "size", note.Size.X, note.Size.Y);
    }

    private static void WriteText(Utf8JsonWriter writer, string name, string text)
    {
        if (text.Length > 0)
        {
            writer.WriteString(name, text);
        }
    }
}
