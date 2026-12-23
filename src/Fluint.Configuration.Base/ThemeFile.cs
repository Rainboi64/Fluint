//
// ThemeFile.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Fluint.Layer.UI;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Fluint.Configuration.Base;

/// <summary>The theme as JSON: <c>{ "Colors": { "Accent": "#F2B155" }, "Sizes": { "FrameRounding": 4, "FramePadding": "8 4" } }</c>.</summary>
/// <remarks>
///     It is changed value by value and not written from an object, so that whatever a person wrote into it stays, also a
///     value that cannot be read. Only comments are lost, which Newtonsoft does not keep.
/// </remarks>
internal sealed class ThemeFile(string path)
{
    private const string Colors = "Colors", Sizes = "Sizes";

    /// <summary>
    ///     What the file held before there were roles: a colour for each part of ImGui, sizes beside them, and the colours of the
    ///     map editor under "Map". The program wrote all of them by itself, so only a value that is not the old default was
    ///     changed by a person. When several mean the same role, the first one that was changed counts.
    /// </summary>
    private static readonly (string Name, string Role, float[] Default)[] Old =
    [
        ("Text", "Text", [0.80f, 0.80f, 0.80f]), ("TextDisabled", "Muted", [0.58f, 0.58f, 0.58f]),
        ("WindowBg", "Panel", [0.16f, 0.16f, 0.16f]), ("ChildBg", "Panel", [0.14f, 0.14f, 0.14f]), ("MenuBarBg", "Panel", [0.20f, 0.20f, 0.20f]),
        ("Button", "Raised", [0.20f, 0.20f, 0.20f]), ("PopupBg", "Raised", [0.25f, 0.25f, 0.25f]),
        ("Header", "Raised", [0.21f, 0.21f, 0.21f]), ("TitleBg", "Raised", [0.19f, 0.19f, 0.19f]),
        ("FrameBg", "Backdrop", [0.20f, 0.20f, 0.20f]),
        ("ButtonHovered", "Hover", [0.32f, 0.32f, 0.32f]), ("HeaderHovered", "Hover", [0.56f, 0.56f, 0.58f]),
        ("ButtonActive", "Pressed", [0.56f, 0.56f, 0.58f]), ("HeaderActive", "Pressed", [0.06f, 0.05f, 0.07f]),
        ("Border", "Border", [0.23f, 0.23f, 0.23f]), ("Separator", "Border", [0.34f, 0.34f, 0.34f]),
        ("CheckMark", "Accent", [0.80f, 0.80f, 0.83f]), ("SliderGrab", "Accent", [0.80f, 0.80f, 0.83f]),
        ("Error", "Problem", [1, 0.35f, 0.36f]), ("Success", "Success", [0.54f, 0.78f, 0.15f]),
        ("Warning", "Warning", [1, 0.70f, 0.20f]), ("Information", "Information", [0.40f, 0.72f, 0.95f]), ("Debug", "Debug", [1, 0.8f, 0.22f]),
        ("WindowPadding", "WindowPadding", [6, 6]), ("WindowRounding", "WindowRounding", [0]), ("FramePadding", "FramePadding", [4, 4]),
        ("FrameRounding", "FrameRounding", [0]), ("ItemSpacing", "ItemSpacing", [8, 8]), ("ItemInnerSpacing", "ItemInnerSpacing", [4, 4]),
        ("TabRounding", "TabRounding", [0]), ("IndentSpacing", "IndentSpacing", [16]), ("ScrollbarSize", "ScrollbarSize", [14]),
        ("ScrollbarRounding", "ScrollbarRounding", [0]), ("GrabMinSize", "GrabMinSize", [12]), ("GrabRounding", "GrabRounding", [0])
    ];

    /// <summary>Another value when the file was changed. Null when there is no file.</summary>
    public object? Stamp()
    {
        var file = new FileInfo(path);
        return file.Exists ? (file.LastWriteTimeUtc, file.Length) : null;
    }

    /// <summary>
    ///     Reads the file at the start of the program, and writes it when it is missing, in the old form or without a role
    ///     that was added since. An old file is kept beside the new one.
    /// </summary>
    /// <exception cref="ThemeException">It cannot be read.</exception>
    public ThemeValues Start(ThemeValues defaults, int version, Action<string> warn)
    {
        var json = Load();
        var values = json == null ? defaults.With([], version) : Read(json, defaults, version, warn);
        try
        {
            if (json != null && IsOld(json))
            {
                File.Copy(path, Path.ChangeExtension(path, ".old.json"), true);
                warn($"The theme file has a new form. What was changed in it is kept as far as it has a place there; the old one is {Path.ChangeExtension(path, ".old.json")}.");
            }

            if (json == null || IsOld(json) || ThemeRole.All.Any(role => Find(json[SectionOf(role)], role.Name) == null))
            {
                Write(values, []);
            }
        }
        catch (Exception exception) when (exception is ThemeException or IOException or UnauthorizedAccessException)
        {
            // A folder that cannot be written is no reason not to start.
            warn(exception.Message);
        }

        return values;
    }

    /// <param name="fallback">Stands in for values that cannot be used.</param>
    /// <param name="version">The version of the result.</param>
    /// <param name="warn">Told about every value that cannot be used.</param>
    /// <exception cref="ThemeException">It is not JSON.</exception>
    public ThemeValues Read(ThemeValues fallback, int version, Action<string> warn)
    {
        return Load() is { } json ? Read(json, fallback, version, warn) : fallback;
    }

    /// <summary>Puts the values of some roles into the file, and of all that are missing there.</summary>
    /// <exception cref="ThemeException">It cannot be written. The old file is still there.</exception>
    public void Write(ThemeValues values, IReadOnlyCollection<ThemeRole> roles)
    {
        var json = Load() is { } existing && !IsOld(existing) ? existing : [];
        foreach (var role in ThemeRole.All)
        {
            var section = SectionOf(role);
            if (json[section] is not JObject entries)
            {
                json[section] = entries = [];
            }

            var known = Find(entries, role.Name);
            if (known == null || roles.Contains(role))
            {
                entries[known?.Name ?? role.Name] = ToToken(role, values[role]);
            }
        }

        try
        {
            ConfigurationManager.WriteFile(json.ToString(Formatting.Indented), path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new ThemeException($"The theme cannot be saved in {path}: {exception.Message}");
        }
    }

    private JObject? Load()
    {
        try
        {
            return File.Exists(path) ? JObject.Parse(File.ReadAllText(path)) : null;
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            throw new ThemeException($"The theme file {path} cannot be read: {exception.Message}");
        }
    }

    private static ThemeValues Read(JObject json, ThemeValues fallback, int version, Action<string> warn)
    {
        var texts = new Dictionary<ThemeRole, string>();
        if (IsOld(json))
        {
            ReadOld(json, texts);
        }

        foreach (var section in new[] { Colors, Sizes })
        {
            if (json[section] is { } token and not JObject)
            {
                warn($"\"{section}\" in the theme file is not an object with names and values, so it is ignored: {TextOf(token)}");
            }

            foreach (var entry in (json[section] as JObject)?.Properties() ?? [])
            {
                if (ThemeRole.Find(entry.Name) is { } role && SectionOf(role) == section)
                {
                    texts[role] = TextOf(entry.Value);
                }
                else
                {
                    warn($"There is no \"{entry.Name}\" under \"{section}\" in the theme, so it is ignored.");
                }
            }
        }

        // One by one, so that a wrong value does not take the others with it. What was left out has its default.
        var result = new ThemeValues().With([], version);
        foreach (var (role, text) in texts)
        {
            try
            {
                result = result.With([new(role, text)], version);
            }
            catch (ThemeException exception)
            {
                result = result.With([new(role, fallback[role])], version);
                warn($"In the theme file, {exception.Message} {fallback[role]} is used.");
            }
        }

        return result;
    }

    private static bool IsOld(JObject json)
    {
        return json["Map"] is JObject || Old.Any(old => json[old.Name] != null);
    }

    private static void ReadOld(JObject json, Dictionary<ThemeRole, string> texts)
    {
        foreach (var entry in (json["Map"] as JObject)?.Properties() ?? [])
        {
            // A value the program wrote by itself says nothing; the classic colours below may.
            if (ThemeRole.Find(entry.Name) is { IsColor: true } role && !TextOf(entry.Value).Equals(role.Default, StringComparison.OrdinalIgnoreCase))
            {
                texts[role] = TextOf(entry.Value);
            }
        }

        foreach (var (name, target, usual) in Old)
        {
            var role = ThemeRole.Find(target)!;
            var numbers = json[name] switch
            {
                JObject parts => [.. new[] { "X", "Y", "Z", "W" }.Select(part => NumberOf(parts[part])).OfType<float>()],
                { } single when NumberOf(single) is { } number => new[] { number },
                _ => []
            };
            var isTransparent = role.IsColor && numbers is [_, _, _, 0];
            if (numbers.Length < usual.Length || isTransparent || usual.Zip(numbers).All(pair => Math.Abs(pair.First - pair.Second) < 0.002f))
            {
                continue;
            }

            texts.TryAdd(role, role.IsColor
                ? "#" + string.Concat(numbers.Take(3).Select(number => ((int)MathF.Round(Math.Clamp(number, 0, 1) * 255)).ToString("X2")))
                : string.Join(' ', numbers.Take(usual.Length).Select(number => number.ToString(CultureInfo.InvariantCulture))));
        }
    }

    private static float? NumberOf(JToken? token)
    {
        return token is JValue { Type: JTokenType.Integer or JTokenType.Float } value && float.IsFinite(value.Value<float>()) ? value.Value<float>() : null;
    }

    private static string SectionOf(ThemeRole role)
    {
        return role.IsColor ? Colors : Sizes;
    }

    private static JProperty? Find(JToken? section, string name)
    {
        return (section as JObject)?.Properties().FirstOrDefault(entry => ThemeRole.Find(entry.Name)?.Name == name);
    }

    private static JToken ToToken(ThemeRole role, string text)
    {
        return role.IsColor ? text
            : long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var whole) ? whole
            : double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number
            : text;
    }

    // A pair may also be written as a list, or with X and Y.
    private static string TextOf(JToken token)
    {
        return token switch
        {
            JArray list => string.Join(' ', list.Select(TextOf)),
            JObject parts => string.Join(' ', parts.PropertyValues().Select(TextOf)),
            _ => Convert.ToString(((JValue)token).Value, CultureInfo.InvariantCulture) ?? ""
        };
    }
}
