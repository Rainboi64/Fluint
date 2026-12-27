//
// ScriptTypes.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Values;

namespace Fluint.Layer.Scripts;

/// <summary>A type of values in scripts. See <see cref="ScriptTypes" /> for all of them.</summary>
public sealed class ScriptType
{
    internal ScriptType(string name, Type clr, string color, string expected, object nothing)
    {
        Name = name;
        Clr = clr;
        Color = color;
        Expected = expected;
        Nothing = nothing;
    }

    /// <summary>What files call it.</summary>
    public string Name
    {
        get;
    }

    /// <summary>What it is in C#.</summary>
    public Type Clr
    {
        get;
    }

    /// <summary>The colour of its pins and wires, as <c>#rrggbb</c>.</summary>
    public string Color
    {
        get;
    }

    /// <summary>What can be typed, in words that fit after "It has to be".</summary>
    public string Expected
    {
        get;
    }

    /// <summary>What it is when nobody has said anything.</summary>
    public object Nothing
    {
        get;
    }

    public bool IsNumber => Clr == typeof(double) || Clr == typeof(int);

    public override string ToString()
    {
        return Name;
    }
}

/// <summary>All types there are, with their names, their colours, and how they are written. This is the only place that has them.</summary>
public static class ScriptTypes
{
    /// <summary>The colour of white wires, which are no values but the order.</summary>
    public const string OrderColor = "#f2f2f4";

    public static ScriptType Truth
    {
        get;
    } = new("truth", typeof(bool), "#e58b8b", "true or false", false);

    public static ScriptType Number
    {
        get;
    } = new("number", typeof(double), "#8ecf9f", "a number", 0.0);

    public static ScriptType Whole
    {
        get;
    } = new("whole", typeof(int), "#7fc7c0", "a whole number", 0);

    public static ScriptType Text
    {
        get;
    } = new("text", typeof(string), "#c9c27d", $"a text of up to {DescribedValues.LongestText} characters", "");

    public static ScriptType Color
    {
        get;
    } = new("color", typeof(ScriptColor), "#d08fd6", "a colour like \"#7fa650\"", new ScriptColor());

    public static ScriptType Place
    {
        get;
    } = new("place", typeof(Vector3), "#e6b766", "a place like [2, 0, -3]", Vector3.Zero);

    public static ImmutableArray<ScriptType> All
    {
        get;
    } = [Truth, Number, Whole, Text, Color, Place];

    /// <summary>The type with this name, or null.</summary>
    public static ScriptType? Find(string name)
    {
        return All.FirstOrDefault(type => type.Name == name);
    }

    /// <summary>Whether a wire can lead from one type to the other. What has to be changed on the way is written down as <see cref="CheckedValue.Converted" />.</summary>
    public static bool Fits(ScriptType from, ScriptType to)
    {
        return from == to || (from.IsNumber && to.IsNumber);
    }

    /// <summary>Reads a typed value.</summary>
    /// <returns>Null when it is none of this type.</returns>
    public static object? Read(ScriptType type, string json)
    {
        using var document = JsonDocument.Parse(json);
        return Read(type, document.RootElement);
    }

    /// <summary>Writes a value as JSON. The opposite of <see cref="Read(ScriptType, string)" />.</summary>
    public static string Write(object value)
    {
        return value switch
        {
            bool truth => truth ? "true" : "false",
            double number => double.IsFinite(number) ? number.ToString("R", CultureInfo.InvariantCulture) : "null",
            int whole => whole.ToString(CultureInfo.InvariantCulture),
            string text => JsonSerializer.Serialize(text),
            ScriptColor color => $"\"{color}\"",
            Vector3 place => $"[{Write((double)place.X)},{Write((double)place.Y)},{Write((double)place.Z)}]",
            _ => throw new ArgumentException($"{value?.GetType().Name} is no type of a script.", nameof(value))
        };
    }

    private static object? Read(ScriptType type, JsonElement json)
    {
        return json.ValueKind switch
        {
            JsonValueKind.True or JsonValueKind.False when type == Truth => json.GetBoolean(),
            JsonValueKind.Number when type == Number => json.TryGetDouble(out var number) && double.IsFinite(number) ? number : null,
            JsonValueKind.Number when type == Whole => json.TryGetDouble(out var whole) && double.IsInteger(whole) && Math.Abs(whole) <= int.MaxValue ? (int)whole : null,
            JsonValueKind.String when type == Text => json.GetString() is { Length: <= DescribedValues.LongestText } text ? text : null,
            JsonValueKind.String when type == Color => MaterialColor.TryParse(json.GetString(), out var color) ? ScriptColor.From(color) : null,
            JsonValueKind.Array when type == Place => ReadPlace(json),
            _ => null
        };
    }

    private static object? ReadPlace(JsonElement json)
    {
        var numbers = json.EnumerateArray().Select(item => item.ValueKind == JsonValueKind.Number && item.TryGetSingle(out var number) ? number : float.NaN).ToArray();
        return numbers.Length == 3 && numbers.All(float.IsFinite) ? new Vector3(numbers[0], numbers[1], numbers[2]) : null;
    }
}
