//
// ItemProperty.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Scripts;
using Fluint.Layer.Values;

namespace Fluint.Layer.Properties;

/// <summary>One property that something in a level can have: what it is, and how it is read and changed. The same for Details, scripts, operations and agents.</summary>
/// <remarks>It never changes. It knows types of modules, so whoever keeps it lets go of it when modules are replaced.</remarks>
public sealed class ItemProperty
{
    private readonly Func<IItem, PropertyValue, ItemChange?>? _change;
    private readonly Func<IItem, ValueInfo>? _describe;
    private readonly Func<IItem, PropertyValue?> _read;

    internal ItemProperty(string name, string part, ValueInfo value, Func<IItem, bool> fits, Func<IItem, PropertyValue?> read, Func<IItem, PropertyValue, ItemChange?>? change, Func<IItem, ValueInfo>? describe = null)
    {
        (Name, Part, Value, Fits, _read, _change, _describe) = (name, part, value, fits, read, change, describe);
    }

    /// <summary>With the part of the item that it belongs to in front: <c>motor.speed</c>. What everything has is a word alone: <c>place</c>.</summary>
    public string Name
    {
        get;
    }

    /// <summary>What it belongs to, as a title in English. Empty for what everything has.</summary>
    public string Part
    {
        get;
    }

    /// <summary>Its kind, unit and range, as far as they are the same for all items.</summary>
    public ValueInfo Value
    {
        get;
    }

    /// <summary>Whether an item can have it.</summary>
    public Func<IItem, bool> Fits
    {
        get;
    }

    /// <summary>Whether it only tells something, and nobody can set it.</summary>
    public bool IsMeasured => _change == null;

    /// <summary>Why a script cannot set it while the level plays, as a sentence, or null when it can.</summary>
    public string? WhyFixed
    {
        get;
        init;
    }

    /// <summary>For a setting of a script that the item has: its name. Null for everything else.</summary>
    /// <remarks>While the level plays, every script has its own value of it, and whoever runs them knows it.</remarks>
    public string? Setting
    {
        get;
        init;
    }

    /// <summary>The type that a script has for it.</summary>
    public ScriptType Type => Value.Kind switch
    {
        ValueKind.Number => ScriptTypes.Number,
        ValueKind.WholeNumber => ScriptTypes.Whole,
        ValueKind.Truth => ScriptTypes.Truth,
        ValueKind.Color => ScriptTypes.Color,
        ValueKind.Place => ScriptTypes.Place,
        _ => ScriptTypes.Text
    };

    /// <summary>The same as <see cref="Value" />, with the unit that it has for this item.</summary>
    public ValueInfo Of(IItem item)
    {
        return _describe?.Invoke(item) ?? Value;
    }

    /// <summary>What it is, or null when the item does not have it.</summary>
    public PropertyValue? Read(IItem item)
    {
        return _read(item);
    }

    /// <summary>What setting it does, or null when that cannot be done to this item.</summary>
    /// <param name="item">How it is now.</param>
    /// <param name="value">What it should be. It has to be allowed, see <see cref="Problem" />.</param>
    public ItemChange? Change(IItem item, PropertyValue value)
    {
        return _change?.Invoke(item, value);
    }

    /// <summary>The nearest value that is allowed. Only numbers have a nearest one.</summary>
    public PropertyValue Within(PropertyValue value)
    {
        return Value.Min == null && Value.Max == null ? value
            : value with { Number = Math.Clamp(value.Number, Value.Min ?? double.NegativeInfinity, Value.Max ?? double.PositiveInfinity) };
    }

    /// <summary>Why a value is not allowed, as a sentence, or null.</summary>
    public string? Problem(PropertyValue value)
    {
        var isRight = Value.Kind switch
        {
            ValueKind.Number or ValueKind.WholeNumber => double.IsFinite(value.Number),
            ValueKind.Place => value.Place.Position is var at && float.IsFinite(at.X + at.Y + at.Z) && value.Place.Rotation is var turn && float.IsFinite(turn.X + turn.Y + turn.Z + turn.W),
            ValueKind.Choice => Value.Choices?.Contains(value.Text) != false,
            ValueKind.Text or ValueKind.File => value.Text.Length <= Value.Longest && Value.Choices?.Contains(value.Text) != false,
            _ => true
        };
        return isRight ? null : $"\"{Name}\" cannot be {ScriptTypes.Write(Boxed(value))}. It has to be {Value.Expected}.";
    }

    /// <summary>A value as the type that a script has for it.</summary>
    public object Boxed(PropertyValue value)
    {
        return Value.Kind switch
        {
            ValueKind.Number => value.Number,
            ValueKind.WholeNumber => value.As<int>(),
            ValueKind.Truth => value.IsTrue,
            ValueKind.Color => value.Color,
            ValueKind.Place => value.Place,
            _ => value.Text
        };
    }

    /// <summary>A value as JSON.</summary>
    public string Write(PropertyValue value)
    {
        return ScriptTypes.Write(Boxed(value));
    }

    /// <summary>A value from JSON, or null when it is none for this property.</summary>
    public PropertyValue? Parse(string json)
    {
        return ScriptTypes.Read(Type, json) switch
        {
            double number => PropertyValue.Of(number),
            int whole => PropertyValue.Of((double)whole),
            bool truth => PropertyValue.Of(truth),
            string text => PropertyValue.Of(text),
            ScriptColor color => PropertyValue.Of(color),
            Pose place => PropertyValue.Of(place),
            _ => null
        };
    }
}
