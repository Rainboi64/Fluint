//
// ThemeRole.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Fluint.Layer.Commands;

namespace Fluint.Layer.UI;

/// <summary>The default and the meaning of a <see cref="ThemeColor" /> or <see cref="ThemeSize" />, written next to it.</summary>
/// <param name="value"><c>#RRGGBB</c>, one number, or two numbers. It also decides which of these the role takes.</param>
/// <param name="description">What it is for, for people and agents.</param>
[AttributeUsage(AttributeTargets.Field)]
public sealed class ThemeRoleAttribute(string value, string description) : Attribute
{
    public string Value => value;

    public string Description => description;

    public float Minimum
    {
        get;
        init;
    }

    public float Maximum
    {
        get;
        init;
    }
}

/// <summary>One thing in the theme that can be changed: a colour or a size.</summary>
public sealed class ThemeRole
{
    private readonly ThemeRoleAttribute _about;

    private ThemeRole(string name, int index, bool isColor, ThemeRoleAttribute about)
    {
        (Name, Index, IsColor, _about) = (name, index, isColor, about);
    }

    /// <summary>All of them, colours first.</summary>
    public static IReadOnlyList<ThemeRole> All
    {
        get;
    } = [.. Of<ThemeColor>(true), .. Of<ThemeSize>(false)];

    public string Name
    {
        get;
    }

    public bool IsColor
    {
        get;
    }

    public string Default => _about.Value;

    public string Description => _about.Description;

    /// <summary>The lowest a size can be.</summary>
    public float Minimum => _about.Minimum;

    /// <summary>The highest a size can be.</summary>
    public float Maximum => _about.Maximum;

    /// <summary>Whether it is two numbers, across and down.</summary>
    public bool IsPair => Default.Contains(' ');

    internal int Index
    {
        get;
    }

    /// <summary>Finds a role by its name: <c>AccentHover</c>, <c>accent_hover</c> and <c>accent-hover</c> are the same.</summary>
    public static ThemeRole? Find(string name)
    {
        var wanted = CommandNaming.Normalize(name).Replace("_", "");
        return All.FirstOrDefault(role => role.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase));
    }

    internal uint ReadColor(string text)
    {
        var digits = text.Trim();
        digits = digits.StartsWith('#') ? digits[1..] : digits;
        return digits.Length == 6 && uint.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var color)
            ? color
            : throw Refuse(text, "is not a colour. Write it as #RRGGBB, for example #ED6AFF");
    }

    internal Vector2 ReadSize(string text)
    {
        var words = text.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var numbers = new float[words.Length];
        if (words.Length != (IsPair ? 2 : 1)
            || !words.Select((word, i) => float.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[i])).All(isNumber => isNumber))
        {
            throw Refuse(text, IsPair ? "is not two numbers, across and down, for example 12 8" : "is not one number, for example 4");
        }

        // Not "outside of the limits", because that is also false for NaN.
        return numbers.All(number => number >= _about.Minimum && number <= _about.Maximum)
            ? new Vector2(numbers[0], numbers[^1])
            : throw Refuse(text, string.Create(CultureInfo.InvariantCulture, $"is outside of {_about.Minimum} to {_about.Maximum}"));
    }

    internal string Write(Vector2 size)
    {
        return IsPair
            ? string.Create(CultureInfo.InvariantCulture, $"{size.X} {size.Y}")
            : size.X.ToString(CultureInfo.InvariantCulture);
    }

    private ThemeException Refuse(string text, string problem)
    {
        return new ThemeException($"{Name}: \"{text}\" {problem}.");
    }

    private static IEnumerable<ThemeRole> Of<T>(bool isColor) where T : struct, Enum
    {
        return Enum.GetValues<T>().Select((role, i) => new ThemeRole(role.ToString(), i, isColor,
            typeof(T).GetField(role.ToString())!.GetCustomAttribute<ThemeRoleAttribute>()!));
    }
}

/// <summary>A change to the theme was refused. The message says why, in words a person or an agent can act on.</summary>
public sealed class ThemeException(string message) : Exception(message);
