//
// ScriptWords.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Localization;
using Fluint.Layer.Properties;
using Fluint.Layer.Values;

namespace Fluint.Layer.Scripts;

/// <summary>The words that a person reads for what files call boxes, pins and types. The same in the drawing, in lists and in the Details.</summary>
public static class ScriptWords
{
    /// <summary>What a box is, in words: <c>is-a-cell</c> is "Is a cell", and <c>set:Fire</c> is "Set Fire".</summary>
    /// <param name="texts">The translations.</param>
    /// <param name="kind">See <see cref="ScriptKinds" />.</param>
    /// <param name="english">See <see cref="ScriptBoxInfo.Title" />.</param>
    public static string TitleOf(ILocalizationManager? texts, string kind, string? english = null)
    {
        ArgumentNullException.ThrowIfNull(kind);
        if (ScriptKinds.VariableOf(kind) is { } variable)
        {
            return kind.StartsWith(ScriptKinds.Get, StringComparison.Ordinal) ? variable
                : kind.StartsWith(ScriptKinds.Set, StringComparison.Ordinal) ? Fetch(texts, "title.set", "Set {0}", variable) : Fetch(texts, "title.increase", "Increase {0}", variable);
        }

        if (ScriptKinds.PropertyOf(kind) is { } property)
        {
            return kind.StartsWith(ScriptKinds.GetProperty, StringComparison.Ordinal) ? PropertyOf(texts, property, false) : Fetch(texts, "title.set", "Set {0}", PropertyOf(texts, property, true));
        }

        return kind.StartsWith(ScriptKinds.Call, StringComparison.Ordinal) ? kind[ScriptKinds.Call.Length..]
            : ScriptFiles.IsFunctionElsewhere(kind, out _, out var function) ? function
            : kind == ScriptKinds.Return ? Fetch(texts, "title.return", "Give back")
            : kind == ScriptKinds.Function ? Fetch(texts, "title.function", "Function")
            : Fetch(texts, $"box.{kind}", english ?? ValueInfo.InWords(kind.Replace('-', ' ')));
    }

    /// <summary>What a property is called: <c>motor.speed</c> is "Motor speed", and a value that something has for itself has its own name.</summary>
    /// <param name="texts">The translations.</param>
    /// <param name="name">The name of the property.</param>
    /// <param name="isInside">Whether it stands in the middle of a sentence.</param>
    public static string PropertyOf(ILocalizationManager? texts, string name, bool isInside = false)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.StartsWith(ItemCatalog.Own, StringComparison.Ordinal))
        {
            var end = name.LastIndexOf(':');
            return end < 0 ? name[ItemCatalog.Own.Length..] : name[ItemCatalog.Own.Length..end];
        }

        var english = ValueInfo.InWords(name.Replace('.', ' ').Replace('_', ' '));
        var text = Fetch(texts, $"property.{name}", english);
        return isInside && text == english ? char.ToLowerInvariant(text[0]) + text[1..] : text;
    }

    /// <summary>What is written beside a pin.</summary>
    public static string PinOf(ILocalizationManager? texts, string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        // Those of functions were typed by somebody, and stay as they are.
        return name.Any(letter => char.IsUpper(letter) || letter == ' ') ? name : Fetch(texts, $"pin.{name}", name.Replace('_', ' ').Replace('-', ' '));
    }

    public static string TypeOf(ILocalizationManager? texts, string type)
    {
        return Fetch(texts, $"type.{type}", type == ScriptInput.Any ? "anything" : type);
    }

    /// <summary>What a box of a variable or a function is about, or empty for those that somebody else has to describe.</summary>
    public static string AboutOf(ILocalizationManager? texts, ScriptDocument script, string kind)
    {
        ArgumentNullException.ThrowIfNull(script);
        return ScriptKinds.VariableOf(kind) is { } variable
            ? script.Variables.FirstOrDefault(known => known.Name == variable)?.About ?? ""
            : kind.StartsWith(ScriptKinds.Call, StringComparison.Ordinal) ? script.Functions.FirstOrDefault(known => known.Name == kind[ScriptKinds.Call.Length..])?.About ?? "" : "";
    }

    public static string Fetch(ILocalizationManager? texts, string name, string english, params object[] parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        var text = texts?.Fetch($"script.{name}", english) ?? english;
        return parts.Length == 0 ? text : string.Format(CultureInfo.CurrentCulture, text, parts);
    }
}
