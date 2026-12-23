//
// MaterialText.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Materials;

namespace Fluint.Levels.Editor;

/// <summary>The form of a <c>.material</c> file: JSON with a version, then a group for each part.</summary>
/// <remarks>
///     Made for Git: every value has its own line, and the order is fixed (<c>surface</c>, then the others by name). What nobody
///     changed keeps the text that somebody wrote, down to the digits.
/// </remarks>
internal static class MaterialText
{
    private const int Version = 1;
    private const string Header = "fluint_material";

    // Deep enough for any value, and not deep enough to be a problem for whoever reads it.
    private static readonly JsonDocumentOptions Strict = new() { MaxDepth = 16 };

    /// <param name="path">For the messages.</param>
    /// <param name="bytes">The content of the file.</param>
    /// <returns>The parts as they are written, by name.</returns>
    /// <exception cref="LevelEditException">It is no material, or is damaged.</exception>
    public static PropertyMap Read(string path, byte[] bytes)
    {
        var lines = LevelText.Lines(path, bytes);
        if (LevelText.ConflictIn(lines) is { } conflict)
        {
            throw new LevelEditException("merge_conflict", $"\"{path}\" cannot be read: it has an unresolved Git merge conflict at line {conflict}.",
                "Choose one of the two versions in Git.");
        }

        try
        {
            using var json = JsonDocument.Parse(string.Join('\n', lines), Strict);
            if (json.RootElement.ValueKind != JsonValueKind.Object || !json.RootElement.TryGetProperty(Header, out var version)
                                                                   || version.ValueKind != JsonValueKind.Number)
            {
                throw new LevelEditException("damaged_file", $"\"{path}\" is not a material: it does not have \"{Header}\": {Version}.");
            }

            if (!version.TryGetInt32(out var number) || number is < 1 or > Version)
            {
                throw new LevelEditException("newer_version", $"\"{path}\" was written by another version of Fluint.", "Update Fluint to read it.");
            }

            var parts = PropertyMap.Empty;
            foreach (var part in Values(json.RootElement))
            {
                if (part.Name != Header)
                {
                    parts = parts.With(part.Name, part.Value);
                }
            }

            return parts;
        }
        catch (JsonException exception)
        {
            throw LevelText.Damaged(path, (int)(exception.LineNumber ?? 0) + 1, LevelText.ReasonOf(exception));
        }
        catch (FormatException exception)
        {
            throw LevelText.Damaged(path, 1, exception.Message.TrimEnd('.'));
        }
    }

    public static byte[] Write(PropertyMap parts)
    {
        var text = new StringBuilder($"{{\n  \"{Header}\": {Version}");
        foreach (var (name, json) in parts.OrderBy(part => part.Key != MaterialSurface.Name).ThenBy(part => part.Key, StringComparer.Ordinal))
        {
            text.Append($",\n  {LevelJson.Serialize(name)}: {json.ReplaceLineEndings("\n")}");
        }

        return new UTF8Encoding(false).GetBytes(text.Append("\n}\n").ToString());
    }

    /// <summary>A part with one value in each line.</summary>
    /// <param name="values">Names, and values as JSON.</param>
    public static string WritePart(IEnumerable<KeyValuePair<string, string>> values)
    {
        var lines = string.Join(",\n", values.Select(value => $"    {LevelJson.Serialize(value.Key)}: {value.Value}"));
        return lines == "" ? "{}" : $"{{\n{lines}\n  }}";
    }

    /// <summary>The names and values of a group.</summary>
    /// <exception cref="FormatException">A name is empty or there twice, so it is not clear what is meant.</exception>
    public static IEnumerable<JsonProperty> Values(JsonElement group)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var value in group.EnumerateObject())
        {
            string name;
            try
            {
                name = value.Name;
            }
            catch (InvalidOperationException)
            {
                throw new FormatException("a name is not text");
            }

            if (string.IsNullOrWhiteSpace(name))
            {
                throw new FormatException("a name is empty");
            }

            if (!names.Add(name))
            {
                throw new FormatException($"\"{(name.Length > 40 ? name[..40] : name)}\" is there twice");
            }

            yield return value;
        }
    }
}
