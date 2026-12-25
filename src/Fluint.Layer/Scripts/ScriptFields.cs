//
// ScriptFields.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Fluint.Layer.UI.Panels;
using Fluint.Layer.Values;

namespace Fluint.Layer.Scripts;

/// <summary>How values of scripts are shown in the fields that every panel has, on a pin as well as in the Details.</summary>
/// <remarks>A field knows numbers, truths, colours and texts. A place and a list are a text in it: <c>2, 0, -3</c>.</remarks>
public static class ScriptFields
{
    /// <summary>What can be typed into an input, or null when only a wire can lead there.</summary>
    /// <param name="input">The input, with the type that it has where it is.</param>
    /// <param name="title">Its name for the screen.</param>
    /// <param name="variables">Those of the script, for an input that names one that every cell has.</param>
    public static ValueInfo? Of(ScriptInput input, string title, IEnumerable<ScriptVariable> variables)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Type == ScriptInput.CellVariable)
        {
            return new ValueInfo(input.Name, title, input.About, ValueKind.Choice, null) { Choices = [.. variables.Where(variable => variable.Per == ScriptPer.Cell).Select(variable => variable.Name)] };
        }

        if (input.Choices is { } choices)
        {
            return new ValueInfo(input.Name, title, input.About, ValueKind.Choice, input.Default) { Choices = choices };
        }

        return Of(input.Type, input.Name, title, input.About, input.Default) is { } info ? info with { Min = input.Min, Max = input.Max, Unit = input.Unit, Step = input.Step } : null;
    }

    /// <summary>The field for a value of a type, or null when it cannot be typed.</summary>
    /// <param name="type">See <see cref="ScriptTypes" />, or <see cref="ScriptInput.Any" />.</param>
    /// <param name="name">As in files.</param>
    /// <param name="title">For the screen.</param>
    /// <param name="about">What it is for.</param>
    /// <param name="standard">Its default, as JSON.</param>
    public static ValueInfo? Of(string type, string name, string title, string about, string? standard)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (type == ScriptInput.Any)
        {
            return new ValueInfo(name, title, about, ValueKind.Text, standard);
        }

        if (ScriptTypes.Find(type) is not { CanBeTyped: true } known)
        {
            return null;
        }

        var kind = known == ScriptTypes.Truth ? ValueKind.Truth
            : known == ScriptTypes.Whole ? ValueKind.WholeNumber
            : known == ScriptTypes.Number ? ValueKind.Number
            : known == ScriptTypes.Color ? ValueKind.Color : ValueKind.Text;
        return new ValueInfo(name, title, about, kind, Shown(type, standard));
    }

    /// <summary>A value as a field has it.</summary>
    public static string? Shown(string type, string? json)
    {
        return json != null && IsWritten(type) && json.StartsWith('[') && json.EndsWith(']') ? JsonSerializer.Serialize(json[1..^1].Replace(",", ", ", StringComparison.Ordinal).Replace("  ", " ", StringComparison.Ordinal)) : json;
    }

    /// <summary>What was typed into a field, as the file has it. Whether it is allowed is for <see cref="IScriptEditor" /> to say.</summary>
    public static string Read(string type, string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (type != ScriptInput.Any && !IsWritten(type))
        {
            return json;
        }

        var text = PanelValues.TextOf(json).Trim();
        if (type == ScriptInput.Any)
        {
            // Nobody has said yet what goes through it, so what it looks like counts.
            return IsJson(text) ? text : json;
        }

        var list = text.StartsWith('[') ? text : $"[{text}]";
        return IsJson(list) ? list : json;
    }

    private static bool IsWritten(string type)
    {
        return type == ScriptTypes.Place.Name || ScriptTypes.Find(type)?.Item != null;
    }

    private static bool IsJson(string text)
    {
        try
        {
            using var document = JsonDocument.Parse(text);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
