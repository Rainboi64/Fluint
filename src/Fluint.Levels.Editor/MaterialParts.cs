//
// MaterialParts.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Values;

namespace Fluint.Levels.Editor;

/// <summary>The parts that the loaded modules offer. Made for one question and thrown away, because it holds their types.</summary>
internal sealed class MaterialParts
{
    private readonly SortedDictionary<string, Part> _parts = new(StringComparer.Ordinal);

    public MaterialParts()
    {
        foreach (var (component, type) in ComponentTypes.WithPrefix(MaterialPartAttribute.Prefix))
        {
            var name = component[MaterialPartAttribute.Prefix.Length..];
            var mark = type.GetCustomAttribute<MaterialPartAttribute>();
            DescribedValues? values = null;
            string? problem = null;
            try
            {
                values = name == MaterialSettings.Name ? null : DescribedValues.Of(type);
            }
            catch (ValueException exception)
            {
                problem = exception.Message;
            }

            if (name.Length == 0 || !char.IsAsciiLetterLower(name[0]) || name.Any(letter => !char.IsAsciiLetterLower(letter) && !char.IsAsciiDigit(letter) && letter != '_'))
            {
                problem = $"The name of the part \"{name}\" may only have small letters, digits and _, and starts with a letter.";
            }

            var title = mark?.Title ?? (name.Length == 0 ? "" : char.ToUpperInvariant(name[0]) + name[1..].Replace('_', ' '));
            _parts.Add(name, new Part(component, values, new MaterialPartInfo(name, title, mark?.Description ?? "", type.Assembly.GetName().Name!, values?.Values ?? [], problem)));
        }
    }

    public IReadOnlyList<MaterialPartInfo> Infos => [.. _parts.Values.Select(part => part.Info).OrderBy(info => info.Name != MaterialSurface.Name)];

    /// <summary>Reads a part of a file into its component.</summary>
    /// <param name="name">The part.</param>
    /// <param name="json">What the file says.</param>
    /// <param name="problems">Gets what is wrong with it, or only worth knowing.</param>
    /// <param name="checkFile">Looks for a file of the project: what is wrong, and whether the part cannot be used because of it.</param>
    /// <returns>The stable name and the component, or null when no module knows the part or it cannot be used.</returns>
    public (string Name, object Value)? Read(string name, string json, List<string> problems, Func<string, (string? Problem, bool IsFatal)> checkFile)
    {
        if (!_parts.TryGetValue(name, out var part))
        {
            return null; // Of a module that is not there. Nothing is wrong with the file.
        }

        if (name == MaterialSettings.Name)
        {
            try
            {
                return (part.Component, new MaterialSettings(SettingsIn(json).Aggregate(PropertyMap.Empty, (all, setting) => all.With(setting.Key, setting.Value))));
            }
            catch (LevelEditException exception)
            {
                problems.Add(exception.Message);
                return null;
            }
        }

        if (part.Values is not { } values || part.Info.Problem != null)
        {
            problems.Add($"The part \"{name}\" cannot be used: {part.Info.Problem}");
            return null;
        }

        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            problems.Add($"The part \"{name}\" is not a group of values, so it is not used.");
            return null;
        }

        try
        {
            var value = values.CreateDefault();
            var unknown = new List<string>();
            var isUsable = true;
            foreach (var item in MaterialText.Values(document.RootElement))
            {
                if (values.Find(item.Name) is not { } info)
                {
                    unknown.Add(item.Name);
                    continue;
                }

                var (problem, isFatal) = (values.Set(value, item.Name, item.Value) is { } reason ? $"{name}.{reason}" : null, true);
                if (problem == null && info.Kind == ValueKind.File && item.Value.ValueKind == JsonValueKind.String && item.Value.GetString() is { Length: > 0 } path)
                {
                    (problem, isFatal) = checkFile(path);
                    problem = problem == null ? null : $"{name}.{item.Name}: {problem}";
                }

                if (problem != null)
                {
                    isUsable &= !isFatal;
                    problems.Add($"{problem}{(isFatal ? $" The part \"{name}\" is not used." : "")}");
                }
            }

            if (unknown.Count > 0)
            {
                problems.Add($"The part \"{name}\" does not know {string.Join(", ", unknown.Take(3).Select(other => $"\"{(other.Length > 40 ? other[..40] : other)}\""))}{(unknown.Count > 3 ? $" and {unknown.Count - 3} more" : "")}. It stays in the file.");
            }

            return isUsable ? (part.Component, value) : null;
        }
        catch (Exception exception) when (exception is FormatException or ValueException)
        {
            problems.Add($"The part \"{name}\" is not used: {exception.Message.TrimEnd('.')}.");
            return null;
        }
    }

    /// <summary>The values in the part <c>settings</c>, whatever they are called. Only a script knows whether they are right.</summary>
    /// <exception cref="LevelEditException">It is not a group of values.</exception>
    public static Dictionary<string, string> SettingsIn(string? json)
    {
        using var document = JsonDocument.Parse(json ?? "{}");
        try
        {
            return document.RootElement.ValueKind == JsonValueKind.Object ? MaterialText.Values(document.RootElement).ToDictionary(item => item.Name, item => item.Value.GetRawText(), StringComparer.Ordinal)
                : throw new FormatException("it is not a group of values");
        }
        catch (FormatException exception)
        {
            throw new LevelEditException("damaged_part", $"The part \"{MaterialSettings.Name}\" is not used: {exception.Message.TrimEnd('.')}.", "Correct it in the file, or remove the part.");
        }
    }

    /// <summary>The script that a file names, or null.</summary>
    public static string? ScriptIn(PropertyMap parts)
    {
        using var surface = JsonDocument.Parse(parts[MaterialSurface.Name] ?? "{}");
        return surface.RootElement.ValueKind == JsonValueKind.Object && surface.RootElement.TryGetProperty("script", out var script) && script.ValueKind == JsonValueKind.String && script.GetString() is { Length: > 0 } path
            ? path : null;
    }

    /// <summary>Changes a part of a file.</summary>
    /// <param name="name">The part.</param>
    /// <param name="json">What the file says now, or null when it does not have the part.</param>
    /// <param name="changes">Values as a person types them.</param>
    /// <param name="checkFile">As in <see cref="Read" />.</param>
    /// <returns>The new text. Values that were not changed are in it as they were written.</returns>
    /// <exception cref="LevelEditException">There is no such part or value, or it is not allowed.</exception>
    public string Change(string name, string? json, IReadOnlyList<KeyValuePair<string, string>> changes, Func<string, (string? Problem, bool IsFatal)> checkFile)
    {
        if (!_parts.TryGetValue(name, out var part))
        {
            throw new LevelEditException("unknown_part", $"No loaded module has a part \"{name}\", so its values cannot be checked.",
                $"There are: {string.Join(", ", Infos.Select(info => info.Name))}. material-parts shows their values.");
        }

        if (part.Values is not { } values || part.Info.Problem != null)
        {
            throw new LevelEditException("unusable_part", $"The part \"{name}\" cannot be used: {part.Info.Problem}");
        }

        try
        {
            var texts = new Dictionary<string, string>(StringComparer.Ordinal);
            if (json == null)
            {
                foreach (var info in values.Values.Where(value => value.Default != null))
                {
                    texts[info.Name] = info.Default!;
                }
            }
            else
            {
                using var document = JsonDocument.Parse(json);
                if (document.RootElement.ValueKind == JsonValueKind.Object) // Otherwise there is nothing in it to keep.
                {
                    foreach (var item in MaterialText.Values(document.RootElement))
                    {
                        texts[item.Name] = item.Value.GetRawText();
                    }
                }
            }

            var hasChanged = json == null;
            foreach (var (value, text) in changes)
            {
                var info = values.Find(value) ?? throw new LevelEditException("unknown_value", $"The part \"{name}\" has no value \"{value}\".",
                    values.Values.Count == 0 ? "It has none." : $"It has: {string.Join(", ", values.Values.Select(other => other.Name))}.");
                var parsed = values.Parse(value, text);
                if (info.Kind == ValueKind.File && parsed != "null" && JsonSerializer.Deserialize<string>(parsed) is { Length: > 0 } path
                    && checkFile(path).Problem is { } problem)
                {
                    throw new ValueException($"{value}: {problem}");
                }

                if (parsed == "null")
                {
                    hasChanged |= texts.Remove(value);
                }
                else if (!texts.TryGetValue(value, out var old) || !IsSame(old, parsed))
                {
                    texts[value] = parsed;
                    hasChanged = true;
                }
            }

            if (!hasChanged)
            {
                return json!;
            }

            var order = values.Values.Select((info, index) => (info.Name, index)).ToDictionary(item => item.Name, item => item.index);
            return MaterialText.WritePart(texts.OrderBy(item => order.GetValueOrDefault(item.Key, int.MaxValue)).ThenBy(item => item.Key, StringComparer.Ordinal));
        }
        catch (ValueException exception)
        {
            throw new LevelEditException("invalid_value", $"{name}.{exception.Message}");
        }
        catch (FormatException exception)
        {
            throw new LevelEditException("damaged_part", $"The part \"{name}\" cannot be changed: {exception.Message}.", "Correct it in the file, or remove the part.");
        }
    }

    // 0.70 and 0.7 are the same number, so the text that is there can stay.
    private static bool IsSame(string old, string parsed)
    {
        if (old == parsed)
        {
            return true;
        }

        using var a = JsonDocument.Parse(old);
        using var b = JsonDocument.Parse(parsed);
        return (a.RootElement.ValueKind, b.RootElement.ValueKind) switch
        {
            (JsonValueKind.Number, JsonValueKind.Number) => a.RootElement.TryGetDouble(out var x) && b.RootElement.TryGetDouble(out var y) && x.Equals(y),
            (JsonValueKind.String, JsonValueKind.String) => a.RootElement.ValueEquals(b.RootElement.GetString()),
            _ => false
        };
    }

    private sealed record Part(string Component, DescribedValues? Values, MaterialPartInfo Info);
}
