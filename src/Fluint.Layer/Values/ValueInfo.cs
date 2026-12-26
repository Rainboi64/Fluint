//
// ValueInfo.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Fluint.Layer.Values;

/// <summary>What sort of value it is, and so which control a panel uses for it.</summary>
public enum ValueKind
{
    Number,
    WholeNumber,
    Truth,
    Text,

    /// <summary>One of <see cref="ValueInfo.Choices" />.</summary>
    Choice,

    /// <summary>Written as <c>#rrggbb</c>.</summary>
    Color,

    /// <summary>The path of a file in the project.</summary>
    File,

    /// <summary>A place and how something is turned there, as in <c>[2, 0, -3, 0, 90, 0]</c>. Only properties of a level have it, and no component.</summary>
    Place
}

/// <summary>A value as <see cref="ValueAttribute" /> and the code describe it. Only text and numbers, so it can be kept: nothing of the module is in it.</summary>
/// <param name="Name">In <c>snake_case</c>, as in files and commands.</param>
/// <param name="Title">For the screen.</param>
/// <param name="Description">What it means.</param>
/// <param name="Kind">What sort of value it is.</param>
/// <param name="Default">As JSON, such as <c>0.5</c> or <c>"red"</c>. Null when it is missing by default.</param>
public sealed record ValueInfo(string Name, string Title, string Description, ValueKind Kind, string? Default)
{
    /// <summary>Whether there may be no value at all.</summary>
    public bool IsOptional
    {
        get;
        init;
    }

    public double? Min
    {
        get;
        init;
    }

    public double? Max
    {
        get;
        init;
    }

    /// <summary>See <see cref="ValueAttribute.Step" />.</summary>
    public double? Step
    {
        get;
        init;
    }

    public string? Unit
    {
        get;
        init;
    }

    /// <summary>What can be chosen. Null when anything can be, or when <see cref="ChoicesFrom" /> says who knows it and nobody has asked them.</summary>
    public IReadOnlyList<string>? Choices
    {
        get;
        init;
    }

    /// <summary>See <see cref="ValueAttribute.ChoicesFrom" />.</summary>
    public string? ChoicesFrom
    {
        get;
        init;
    }

    /// <summary>For a text: how many characters it may have.</summary>
    public int Longest
    {
        get;
        init;
    } = DescribedValues.LongestText;

    /// <summary>For a file: the endings it may have. Null for any.</summary>
    public IReadOnlyList<string>? Endings
    {
        get;
        init;
    }

    /// <summary>A name as a title: <c>max_heat</c> is "Max heat".</summary>
    public static string InWords(string name)
    {
        var words = name.Replace('_', ' ');
        return words.Length == 0 ? words : char.ToUpperInvariant(words[0]) + words[1..];
    }

    /// <summary>What is allowed, in words that fit after "It has to be": <c>a number from 0 to 1</c>.</summary>
    public string Expected
    {
        get
        {
            var what = Kind switch
            {
                ValueKind.Number => "a number",
                ValueKind.WholeNumber => "a whole number",
                ValueKind.Truth => "true or false",
                ValueKind.Place => "a place like [2, 0, -3], or with degrees [2, 0, -3, 0, 90, 0]",
                ValueKind.Color => "a colour like \"#7fa650\"",
                ValueKind.File => $"the path of a file in the project{(Endings == null ? "" : $" that ends in {string.Join(" or ", Endings)}")}",
                _ when Choices != null => Choices.Count == 0 ? $"a {ChoicesFrom ?? "choice"}, but there is none" : $"one of {string.Join(", ", Choices.Select(choice => $"\"{choice}\""))}",
                _ => $"a text of up to {Longest} characters"
            };
            return string.Create(CultureInfo.InvariantCulture, $"{what}{(Min, Max) switch
            {
                ({ } least, { } most) => string.Create(CultureInfo.InvariantCulture, $" from {least} to {most}"),
                ({ } least, null) => string.Create(CultureInfo.InvariantCulture, $" of at least {least}"),
                (null, { } most) => string.Create(CultureInfo.InvariantCulture, $" of at most {most}"),
                _ => ""
            }}");
        }
    }
}
