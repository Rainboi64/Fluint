//
// PropertyValue.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using Fluint.Layer.Levels;
using Fluint.Layer.Scripts;

namespace Fluint.Layer.Properties;

/// <summary>What a property is at the moment. A number, a truth, a text, a colour or a place, without a box in memory, because a script can ask in every step.</summary>
public readonly record struct PropertyValue
{
    /// <summary>A number, and 1 or 0 for a truth.</summary>
    public double Number
    {
        get;
        init;
    }

    public string Text
    {
        get => field ?? "";
        init;
    }

    public ScriptColor Color
    {
        get;
        init;
    }

    public Pose Place
    {
        get;
        init;
    }

    public bool IsTrue => Number != 0;

    public static PropertyValue Of(double number)
    {
        return new PropertyValue { Number = number };
    }

    public static PropertyValue Of(bool truth)
    {
        return new PropertyValue { Number = truth ? 1 : 0 };
    }

    public static PropertyValue Of(string? text)
    {
        return new PropertyValue { Text = text ?? "" };
    }

    public static PropertyValue Of(ScriptColor color)
    {
        return new PropertyValue { Color = color };
    }

    public static PropertyValue Of(Pose place)
    {
        return new PropertyValue { Place = place };
    }

    /// <summary>As the type that a script has for it.</summary>
    public T As<T>()
    {
        if (typeof(T) == typeof(double))
        {
            return (T)(object)Number;
        }

        return typeof(T) == typeof(bool) ? (T)(object)IsTrue
            : typeof(T) == typeof(int) ? (T)(object)(int)Math.Clamp(Math.Round(Number), int.MinValue, int.MaxValue)
            : typeof(T) == typeof(string) ? (T)(object)Text
            : typeof(T) == typeof(ScriptColor) ? (T)(object)Color
            : typeof(T) == typeof(Pose) ? (T)(object)Place
            : throw new NotSupportedException($"A property is no {typeof(T).Name}.");
    }

    /// <summary>From the type that a script has for it.</summary>
    public static PropertyValue From<T>(T value)
    {
        return value switch
        {
            double number => Of(number),
            int whole => Of((double)whole),
            bool truth => Of(truth),
            string text => Of(text),
            ScriptColor color => Of(color),
            Pose place => Of(place),
            _ => throw new NotSupportedException($"A property is no {typeof(T).Name}.")
        };
    }
}
