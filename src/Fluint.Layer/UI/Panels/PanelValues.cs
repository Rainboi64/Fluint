//
// PanelValues.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Globalization;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using Fluint.Layer.Values;

namespace Fluint.Layer.UI.Panels;

/// <summary>Controls for values that are described with <see cref="ValueAttribute" />, the same in every panel.</summary>
public static class PanelValues
{
    private static readonly JsonSerializerOptions Readable = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Shows the control that suits a value: a number with its limits, a box to tick, a choice, a colour or a text.</summary>
    /// <param name="ui">The panel.</param>
    /// <param name="id">Unique in the panel.</param>
    /// <param name="info">What the value is.</param>
    /// <param name="json">The value as JSON, or null when none is set and the default counts. Gets the new one.</param>
    /// <param name="label">What is written beside it, or null for its title.</param>
    /// <returns>True when it was changed, as for the control itself; see <see cref="IPanelUi.IsContinuing" />.</returns>
    public static bool Value(this IPanelUi ui, string id, ValueInfo info, ref string? json, string? label = null)
    {
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentNullException.ThrowIfNull(info);
        label ??= info.Title;
        var hint = info.Description.Length > 0 ? info.Description : null;
        var now = json ?? info.Default;
        var text = now is null or "null" ? "" : TextOf(now);
        switch (info.Kind)
        {
            case ValueKind.Number when double.TryParse(now, NumberStyles.Float, CultureInfo.InvariantCulture, out var number):
                if (!ui.Number(id, ref number, info.Min, info.Max, label, hint, StepOf(info, number), info.Unit))
                {
                    return false;
                }

                json = Math.Round(number, 6).ToString(CultureInfo.InvariantCulture);
                return true;
            case ValueKind.WholeNumber when long.TryParse(now, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var whole):
                if (!ui.Number(id, ref whole, (long?)info.Min, (long?)info.Max, label, hint, Math.Max((long)(info.Step ?? 1), 1), info.Unit))
                {
                    return false;
                }

                json = whole.ToString(CultureInfo.InvariantCulture);
                return true;
            case ValueKind.Truth when now is "true" or "false":
                var isOn = now == "true";
                if (!ui.Checkbox(id, ref isOn, label, hint))
                {
                    return false;
                }

                json = isOn ? "true" : "false";
                return true;
            case ValueKind.Color when text.Length == 7 && uint.TryParse(text.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var color):
                if (!ui.Color(id, ref color, label, hint))
                {
                    return false;
                }

                json = $"\"#{color:x6}\"";
                return true;
            case ValueKind.Choice or ValueKind.Text when info.Choices is { } choices:
                if (!ui.Choice(id, ref text, choices, label, info.Kind == ValueKind.Text, hint: hint))
                {
                    return false;
                }

                json = JsonOf(info, text);
                return true;
            default:
                // Also for a number that is not one now: a value that refers to another one, or none at all.
                if (!ui.TextField(id, ref text, label, info.IsOptional ? "–" : null, hint: hint))
                {
                    return false;
                }

                json = JsonOf(info, text);
                return true;
        }
    }

    /// <summary>How much one point of a drag changes a number: what the value says itself, or what suits its size.</summary>
    public static double StepOf(ValueInfo info, double value)
    {
        if (info.Step is { } step)
        {
            return step;
        }

        if (info.Kind == ValueKind.WholeNumber)
        {
            return 1;
        }

        var size = info is { Min: { } least, Max: { } most } && most - least < 1e6 ? (most - least) / 200 : Math.Max(Math.Abs(value), 0.1) / 50;
        return Math.Pow(10, Math.Round(Math.Log10(Math.Max(size, 1e-6))));
    }

    /// <summary>A value as a person reads it: a text without its quotes.</summary>
    public static string TextOf(string json)
    {
        try
        {
            return json.StartsWith('"') ? JsonSerializer.Deserialize<string>(json) ?? "" : json;
        }
        catch (JsonException)
        {
            return json;
        }
    }

    /// <summary>What a person typed, as JSON. Whether it is allowed is for whoever has the value to say.</summary>
    public static string? JsonOf(ValueInfo info, string text)
    {
        var word = text.Trim();
        if (word.Length == 0 && (info.IsOptional || info.Kind != ValueKind.Text))
        {
            return null;
        }

        if (info.Kind is ValueKind.Number or ValueKind.WholeNumber)
        {
            // A comma is what a German or Arabic keyboard has beside the zero.
            var plain = word.Replace(',', '.');
            if (info.Unit is { Length: > 0 } unit && plain.EndsWith(unit, StringComparison.OrdinalIgnoreCase))
            {
                plain = plain[..^unit.Length].TrimEnd();
            }

            if (double.TryParse(plain, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number))
            {
                return number.ToString("R", CultureInfo.InvariantCulture);
            }
        }

        return info.Kind == ValueKind.Truth && word is "true" or "false" ? word : JsonSerializer.Serialize(info.Kind == ValueKind.Text ? text : word, Readable);
    }
}
