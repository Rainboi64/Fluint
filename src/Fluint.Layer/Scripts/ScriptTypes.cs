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
public sealed class ScriptType : IEquatable<ScriptType>
{
    internal ScriptType(string name, Type clr, string color, string expected, object nothing, ScriptType? item = null)
    {
        Name = name;
        Clr = clr;
        Color = color;
        Expected = expected;
        Nothing = nothing;
        Item = item;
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

    /// <summary>Of a list: what is in it.</summary>
    public ScriptType? Item
    {
        get;
    }

    /// <summary>Whether a cell can have one.</summary>
    public bool FitsInCell => Clr == typeof(bool) || IsNumber;

    public bool IsNumber => Clr == typeof(double) || Clr == typeof(int);

    /// <summary>Whether it can be typed. An object or a cell can only come over a wire.</summary>
    public bool CanBeTyped => Item?.CanBeTyped ?? (Clr != typeof(ScriptBlock) && Clr != typeof(ScriptCell));

    public bool Equals(ScriptType? other)
    {
        return other?.Name == Name;
    }

    public override bool Equals(object? other)
    {
        return Equals(other as ScriptType);
    }

    public override int GetHashCode()
    {
        return Name.GetHashCode(StringComparison.Ordinal);
    }

    public override string ToString()
    {
        return Name;
    }

    public static bool operator ==(ScriptType? a, ScriptType? b)
    {
        return a is null ? b is null : a.Equals(b);
    }

    public static bool operator !=(ScriptType? a, ScriptType? b)
    {
        return !(a == b);
    }
}

/// <summary>All types there are, with their names, their colours, and how they are written. This is the only place that has them.</summary>
public static class ScriptTypes
{
    /// <summary>The colour of white wires, which are no values but the order.</summary>
    public const string OrderColor = "#f2f2f4";

    private const string ListOfWord = "list of ";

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
    } = new("place", typeof(Pose), "#e6b766", "a place like [2, 0, -3], or with degrees [2, 0, -3, 0, 90, 0]", Pose.Identity);

    public static ScriptType Block
    {
        get;
    } = new("block", typeof(ScriptBlock), "#7fb0e6", "a block that comes over a wire", ScriptBlock.None);

    public static ScriptType Cell
    {
        get;
    } = new("cell", typeof(ScriptCell), "#a8a2e8", "a cell that comes over a wire", ScriptCell.None);

    /// <summary>All but the lists.</summary>
    public static ImmutableArray<ScriptType> All
    {
        get;
    } = [Truth, Number, Whole, Text, Color, Place, Block, Cell];

    public static ScriptType ListOf(ScriptType item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Item != null)
        {
            throw new ArgumentException("There are no lists of lists.", nameof(item));
        }

        var clr = typeof(ScriptList<>).MakeGenericType(item.Clr);
        return new ScriptType(ListOfWord + item.Name, clr, item.Color, $"a list in [ ], each of it {item.Expected}", clr.GetProperty(nameof(ScriptList<int>.Empty))!.GetValue(null)!, item);
    }

    /// <summary>The type with this name, or null.</summary>
    public static ScriptType? Find(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return name.StartsWith(ListOfWord, StringComparison.Ordinal)
            ? Simple(name[ListOfWord.Length..]) is { } item ? ListOf(item) : null
            : Simple(name);

        static ScriptType? Simple(string name)
        {
            return All.FirstOrDefault(type => type.Name == name);
        }
    }

    /// <summary>The type for a type in C#, or null.</summary>
    public static ScriptType? Of(Type clr)
    {
        ArgumentNullException.ThrowIfNull(clr);
        return clr.IsGenericType && clr.GetGenericTypeDefinition() == typeof(ScriptList<>)
            ? Of(clr.GetGenericArguments()[0]) is { Item: null } item ? ListOf(item) : null
            : All.FirstOrDefault(type => type.Clr == clr);
    }

    /// <summary>Whether a wire can lead from one type to the other. What has to be changed on the way is written down as <see cref="CheckedValue.Converted" />.</summary>
    public static bool Fits(ScriptType from, ScriptType to)
    {
        return from == to || (from.IsNumber && to.IsNumber) || (to == Place && (from == Cell || from == Block));
    }

    /// <summary>Reads a typed value.</summary>
    /// <returns>Null when it is none of this type.</returns>
    public static object? Read(ScriptType type, string json)
    {
        using var document = JsonDocument.Parse(json);
        return Read(type, document.RootElement);
    }

    /// <summary>Writes a value as JSON. The opposite of <see cref="Read(ScriptType, string)" />, and for a block or a cell its number.</summary>
    public static string Write(object value)
    {
        return value switch
        {
            bool truth => truth ? "true" : "false",
            double number => double.IsFinite(number) ? number.ToString("R", CultureInfo.InvariantCulture) : "null",
            int whole => whole.ToString(CultureInfo.InvariantCulture),
            string text => JsonSerializer.Serialize(text),
            ScriptColor color => $"\"{color}\"",
            Pose place => Write(place),
            ScriptBlock block => block.Number.ToString(CultureInfo.InvariantCulture),
            ScriptCell cell => cell.Number.ToString(CultureInfo.InvariantCulture),
            System.Collections.IEnumerable list => $"[{string.Join(',', list.Cast<object>().Select(Write))}]",
            _ => throw new ArgumentException($"{value?.GetType().Name} is no type of a script.", nameof(value))
        };
    }

    private static string Write(Pose place)
    {
        var turn = Pose.RotationToDegrees(place.Rotation);
        var isTurned = turn.X != 0 || turn.Y != 0 || turn.Z != 0;
        IEnumerable<float> numbers = [place.Position.X, place.Position.Y, place.Position.Z];
        return $"[{string.Join(',', (isTurned ? [.. numbers, turn.X, turn.Y, turn.Z] : numbers).Select(number => Write((double)number)))}]";
    }

    private static object? Read(ScriptType type, JsonElement json)
    {
        if (type.Item is { } item)
        {
            return json.ValueKind == JsonValueKind.Array ? ReadList(type, item, json) : null;
        }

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
        return numbers.Length is not (3 or 6) || numbers.Any(number => !float.IsFinite(number)) ? null
            : new Pose(new Vector3(numbers[0], numbers[1], numbers[2]), numbers.Length == 3 ? Quaternion.Identity : Pose.RotationFromDegrees(new Vector3(numbers[3], numbers[4], numbers[5])));
    }

    private static object? ReadList(ScriptType type, ScriptType item, JsonElement json)
    {
        var items = Array.CreateInstance(item.Clr, json.GetArrayLength());
        for (var i = 0; i < items.Length; i++)
        {
            if (Read(item, json[i]) is not { } value)
            {
                return null;
            }

            items.SetValue(value, i);
        }

        return Activator.CreateInstance(type.Clr, items);
    }
}
