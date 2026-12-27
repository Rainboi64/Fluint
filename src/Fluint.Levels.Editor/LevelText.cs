//
// LevelText.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;

namespace Fluint.Levels.Editor;

/// <summary>The form of a <c>.level</c> or <c>.prefab</c> file: lines of JSON, first one about the file and then one for each object.</summary>
/// <remarks>
///     Made for Git: a changed object is a changed line, and the same level always gives the same bytes. So the order is fixed
///     (objects by id; in a line the id, the name, then the other components by name), and nothing that changes by itself, such
///     as a date or a count, is written. Reading accepts any order, because a merge may leave another one.
/// </remarks>
internal static class LevelText
{
    private const int Version = 1;
    private const string Header = "fluint_level", PrefabHeader = "fluint_prefab", Id = "id", Name = "fluint.name";
    private const string Unit = "metre", Axes = "right-handed, x east, y up, z south";

    private static readonly UTF8Encoding Utf8 = new(false, true);

    // What Git writes into a file that it could not merge, always at the start of a line.
    private static readonly string[] ConflictMarkers = ["<<<<<<<", "|||||||", "=======", ">>>>>>>"];

    public static byte[] Write(LevelFile content, bool isPrefab = false)
    {
        var components = content.Components.ToLookup(component => component.ObjectId);
        var text = new StringBuilder(FirstLine(isPrefab));
        foreach (var id in content.Objects.Order())
        {
            AddLine(text, id, components[id]);
        }

        return Utf8.GetBytes(text.ToString());
    }

    /// <summary>The line about the file.</summary>
    public static byte[] Begin(bool isPrefab)
    {
        return Utf8.GetBytes(FirstLine(isPrefab));
    }

    /// <summary>The line of one object.</summary>
    /// <param name="id">The object.</param>
    /// <param name="components">All of it.</param>
    /// <param name="text">To write with. What was in it is gone.</param>
    public static byte[] Line(StableId id, IEnumerable<LevelFileComponent> components, StringBuilder text)
    {
        AddLine(text.Clear(), id, components);
        return Utf8.GetBytes(text.ToString());
    }

    private static string FirstLine(bool isPrefab)
    {
        return $$"""{"{{(isPrefab ? PrefabHeader : Header)}}":{{Version}},"unit":"{{Unit}}","axes":"{{Axes}}"}""" + "\n";
    }

    private static void AddLine(StringBuilder text, StableId id, IEnumerable<LevelFileComponent> components)
    {
        text.Append($"{{\"{Id}\":\"{id}\"");
        foreach (var component in components.OrderBy(component => component.TypeName != Name)
                     .ThenBy(component => component.TypeName, StringComparer.Ordinal))
        {
            // Values are kept as somebody wrote them, maybe on several lines. In JSON those line ends mean nothing: in a
            // text they are written as \n.
            text.Append(',').Append(LevelJson.Serialize(component.TypeName)).Append(':')
                .Append(component.Json.Replace("\r", "").Replace("\n", ""));
        }

        text.Append("}\n");
    }

    /// <param name="path">For the messages.</param>
    /// <param name="bytes">The content of the file.</param>
    /// <param name="isPrefab">What it has to be.</param>
    /// <param name="lines">The line of every object, to say where a problem is.</param>
    /// <exception cref="LevelEditException">It is no level, or is damaged.</exception>
    public static LevelFile Read(string path, byte[] bytes, bool isPrefab, out IReadOnlyDictionary<StableId, int> lines)
    {
        var found = new Dictionary<StableId, int>();
        var components = new List<LevelFileComponent>();
        var texts = Lines(path, bytes);

        // Before anything else: a file with a conflict has other mistakes as well, but this is the one to correct.
        if (ConflictIn(texts) is { } conflict)
        {
            throw new LevelEditException("merge_conflict", $"\"{path}\" cannot be opened: this file has an unresolved Git merge conflict at line {conflict}.",
                "Choose one of the two versions in Git, then open the level again.");
        }

        CheckHeader(path, texts[0], isPrefab);
        for (var i = 1; i < texts.Count; i++)
        {
            if (!string.IsNullOrWhiteSpace(texts[i]))
            {
                ReadObject(path, texts[i], i + 1, found, components);
            }
        }

        lines = found;
        return new LevelFile([.. found.Keys], components);
    }

    /// <summary>The first line, counted from 1, that Git wrote because it could not merge the file, or null.</summary>
    public static int? ConflictIn(IReadOnlyList<string> lines)
    {
        for (var i = 0; i < lines.Count; i++)
        {
            if (ConflictMarkers.Any(marker => lines[i].StartsWith(marker, StringComparison.Ordinal)))
            {
                return i + 1;
            }
        }

        return null;
    }

    public static LevelEditException Damaged(string path, int line, string reason)
    {
        return new LevelEditException("damaged_file", $"\"{path}\" is damaged in line {line}: {reason}.",
            "Correct the line, or go back to an older version of the file.");
    }

    /// <summary>The message without the position, which counts from the start of a piece of the line and would mislead.</summary>
    public static string ReasonOf(Exception exception)
    {
        return exception.Message.Split(" Path: ")[0].Split(" LineNumber: ")[0].TrimEnd('.');
    }

    /// <exception cref="LevelEditException">It is not text.</exception>
    public static List<string> Lines(string path, byte[] bytes)
    {
        var lines = new List<string>();
        var rest = bytes.AsSpan();
        if (rest.StartsWith(Encoding.UTF8.Preamble))
        {
            rest = rest[3..]; // Some editors on Windows put it there.
        }

        while (true)
        {
            var end = rest.IndexOf((byte)'\n');
            try
            {
                // Git may have been told to use the line ends of Windows.
                lines.Add(Utf8.GetString(end < 0 ? rest : rest[..end]).TrimEnd('\r'));
            }
            catch (DecoderFallbackException)
            {
                throw Damaged(path, lines.Count + 1, "it is not text in UTF-8");
            }

            if (end < 0)
            {
                return lines;
            }

            rest = rest[(end + 1)..];
        }
    }

    /// <summary>Whether the first line says that it is a prefab. Whether the rest is right is another question.</summary>
    public static bool IsPrefab(ReadOnlySpan<byte> bytes)
    {
        return bytes.StartsWith(Encoding.UTF8.GetBytes($"{{\"{PrefabHeader}\""));
    }

    private static void CheckHeader(string path, string line, bool isPrefab)
    {
        var (key, kind) = isPrefab ? (PrefabHeader, "prefab") : (Header, "level");
        JsonElement header;
        try
        {
            using var json = JsonDocument.Parse(line);
            header = json.RootElement.Clone();
        }
        catch (JsonException)
        {
            header = default;
        }

        if (header.ValueKind != JsonValueKind.Object || !header.TryGetProperty(key, out var version)
                                                     || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var number))
        {
            throw new LevelEditException("not_a_level", $"\"{path}\" is not a {kind}: line 1 should start with {{\"{key}\":{Version}.");
        }

        if (number != Version)
        {
            throw new LevelEditException("not_a_level", $"\"{path}\" has version {number} of the {kind} format. This Fluint knows version {Version}.",
                "Use a newer Fluint.");
        }

        // Read as metres, a level in another unit would be wrong without anybody noticing.
        foreach (var (name, expected) in new[] { ("unit", Unit), ("axes", Axes) })
        {
            if (!header.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String || value.GetString() != expected)
            {
                throw Damaged(path, 1, $"\"{name}\" should be \"{expected}\"");
            }
        }
    }

    private static void ReadObject(string path, string line, int number, Dictionary<StableId, int> lines, List<LevelFileComponent> components)
    {
        JsonDocument json;
        try
        {
            json = JsonDocument.Parse(line);
        }
        catch (JsonException exception)
        {
            throw Damaged(path, number, $"it is not complete JSON, at character {exception.BytePositionInLine + 1}. {ReasonOf(exception)}");
        }

        using (json)
        {
            if (json.RootElement.ValueKind != JsonValueKind.Object || !json.RootElement.TryGetProperty(Id, out var value)
                                                                   || value.ValueKind != JsonValueKind.String || !StableId.TryParse(value.GetString(), out var id))
            {
                throw Damaged(path, number, "it has no \"id\" like \"9f3a61c2d4e5b701-2a\"");
            }

            if (!lines.TryAdd(id, number))
            {
                throw Damaged(path, number, $"the object {id} is already in line {lines[id]}");
            }

            var names = new HashSet<string>();
            foreach (var property in json.RootElement.EnumerateObject())
            {
                if (!names.Add(property.Name) || string.IsNullOrWhiteSpace(property.Name))
                {
                    throw Damaged(path, number, $"\"{property.Name}\" is in it twice or has no name");
                }

                if (property.Name != Id)
                {
                    components.Add(new LevelFileComponent(id, property.Name, property.Value.GetRawText()));
                }
            }
        }
    }
}
