//
// ScriptSettings.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Fluint.Layer.Levels;
using Fluint.Layer.Properties;
using Fluint.Layer.Values;

namespace Fluint.Layer.Scripts;

/// <summary>What can be set in a script from outside, and whether a value fits: the same rules for a script that is started and for one that is a material.</summary>
public static class ScriptSettings
{
    /// <summary>The settings of a script, described as all other values are.</summary>
    /// <returns>Without those whose type cannot be typed in one field, such as a place.</returns>
    public static IReadOnlyList<ValueInfo> Of(ScriptDocument script)
    {
        ArgumentNullException.ThrowIfNull(script);
        return script.Variables.Where(variable => variable.IsSetting).Select(Describe).OfType<ValueInfo>().ToArray();
    }

    /// <summary>Checks a value before it is used.</summary>
    /// <param name="path">The script, for the message.</param>
    /// <param name="script">Its content.</param>
    /// <param name="name">The name of a setting.</param>
    /// <param name="json">Its value.</param>
    /// <returns>Null when it fits.</returns>
    public static LevelEditException? ProblemWith(string path, ScriptDocument script, string name, string json)
    {
        ArgumentNullException.ThrowIfNull(script);
        var known = script.Variables.Where(variable => variable.IsSetting).ToList();
        if (known.Find(setting => setting.Name == name) is not { } variable)
        {
            return new LevelEditException("no_setting", $"\"{path}\" has no setting \"{name}\".", known.Count == 0 ? "It has none." : $"It has {string.Join(", ", known.Select(setting => setting.Name))}.");
        }

        if (ScriptTypes.Find(variable.Type) is not { } type)
        {
            return null; // The check of the script says that.
        }

        if (type == ScriptTypes.Block)
        {
            return PointedItem.Read(json) != null ? null : new LevelEditException("invalid_setting", $"The setting \"{name}\" cannot be {json}.", "It has to be the name of something in the level.");
        }

        var value = ScriptTypes.Read(type, json);
        var number = value is double or int ? Convert.ToDouble(value, CultureInfo.InvariantCulture) : 0;
        if (value != null && !(number < variable.Min) && !(number > variable.Max))
        {
            return null;
        }

        var range = (variable.Min, variable.Max) switch
        {
            ({ } least, { } most) => string.Create(CultureInfo.InvariantCulture, $" from {least} to {most}"),
            ({ } least, null) => string.Create(CultureInfo.InvariantCulture, $" of at least {least}"),
            (null, { } most) => string.Create(CultureInfo.InvariantCulture, $" of at most {most}"),
            _ => ""
        };
        return new LevelEditException("invalid_setting", $"The setting \"{name}\" cannot be {json}.", $"It has to be {type.Expected}{range}.");
    }

    /// <summary>What somebody typed as JSON: <c>0,7</c>, <c>true</c> and <c>[1, 2, 3]</c> as what they are, and everything else as text, which a colour is too.</summary>
    public static string ToJson(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var word = text.Trim();
        if (double.TryParse(word.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number))
        {
            return number.ToString("R", CultureInfo.InvariantCulture);
        }

        if (bool.TryParse(word, out var truth))
        {
            return truth ? "true" : "false";
        }

        if (word.StartsWith('['))
        {
            try
            {
                using var list = JsonDocument.Parse(word);
                return list.RootElement.GetRawText();
            }
            catch (JsonException)
            {
                // Then it is a text.
            }
        }

        return JsonSerializer.Serialize(word);
    }

    /// <summary>One setting, described as all other values are.</summary>
    /// <returns>Null when its type cannot be typed in one field, such as a place.</returns>
    public static ValueInfo? Describe(ScriptVariable variable)
    {
        ArgumentNullException.ThrowIfNull(variable);
        var type = ScriptTypes.Find(variable.Type);
        ValueKind? kind = type == ScriptTypes.Number ? ValueKind.Number : type == ScriptTypes.Whole ? ValueKind.WholeNumber : type == ScriptTypes.Truth ? ValueKind.Truth
            : type == ScriptTypes.Color ? ValueKind.Color : type == ScriptTypes.Text ? ValueKind.Text : null;
        return kind is not { } known ? null
            : new ValueInfo(variable.Name, variable.Name, variable.About, known, variable.Default ?? ScriptTypes.Write(type!.Nothing)) { Min = variable.Min, Max = variable.Max, IsOptional = true };
    }
}
