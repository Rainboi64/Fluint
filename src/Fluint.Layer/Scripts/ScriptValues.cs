//
// ScriptValues.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using Fluint.Layer.Levels;
using Fluint.Layer.Playing;

namespace Fluint.Layer.Scripts;

/// <summary>A colour as amounts of light, so that mixing two of them does what light does. 1 is as bright as a screen can be.</summary>
public readonly record struct ScriptColor(float Red, float Green, float Blue)
{
    public static ScriptColor From(MaterialColor color)
    {
        return new ScriptColor(ToLight(color.R), ToLight(color.G), ToLight(color.B));

        static float ToLight(byte value)
        {
            var part = value / 255.0;
            return (float)(part <= 0.04045 ? part / 12.92 : Math.Pow((part + 0.055) / 1.055, 2.4));
        }
    }

    /// <summary>The nearest one that can be written as <c>#rrggbb</c>.</summary>
    public MaterialColor ToMaterialColor()
    {
        return new MaterialColor(ToByte(Red), ToByte(Green), ToByte(Blue));

        static byte ToByte(double light)
        {
            var part = light <= 0.0031308 ? light * 12.92 : 1.055 * Math.Pow(light, 1 / 2.4) - 0.055;
            return (byte)Math.Round(double.IsNaN(part) ? 0 : Math.Clamp(part, 0, 1) * 255);
        }
    }

    public override string ToString()
    {
        return ToMaterialColor().ToString();
    }
}

/// <summary>A cell of the grid, or none.</summary>
public readonly struct ScriptCell(int number) : IEquatable<ScriptCell>
{
    // So that default is none and not the first one.
    private readonly int _next = number + 1;

    public static ScriptCell None => default;

    /// <summary>As <see cref="CellGridInfo.IdOf" /> counts, or -1 for none.</summary>
    public int Number => _next - 1;

    public bool IsNone => _next <= 0;

    public bool Equals(ScriptCell other)
    {
        return _next == other._next;
    }

    public override bool Equals(object? other)
    {
        return other is ScriptCell cell && Equals(cell);
    }

    public override int GetHashCode()
    {
        return _next;
    }

    public override string ToString()
    {
        return IsNone ? "none" : Number.ToString(CultureInfo.InvariantCulture);
    }

    public static bool operator ==(ScriptCell a, ScriptCell b)
    {
        return a.Equals(b);
    }

    public static bool operator !=(ScriptCell a, ScriptCell b)
    {
        return !a.Equals(b);
    }
}

/// <summary>An object, or none. The run gives out the number; what is behind it is its own business, so it need not be an entity.</summary>
public readonly struct ScriptBlock(int number) : IEquatable<ScriptBlock>
{
    private readonly int _next = number + 1;

    public static ScriptBlock None => default;

    /// <summary>-1 for none.</summary>
    public int Number => _next - 1;

    public bool IsNone => _next <= 0;

    public bool Equals(ScriptBlock other)
    {
        return _next == other._next;
    }

    public override bool Equals(object? other)
    {
        return other is ScriptBlock block && Equals(block);
    }

    public override int GetHashCode()
    {
        return _next;
    }

    public override string ToString()
    {
        return IsNone ? "none" : Number.ToString(CultureInfo.InvariantCulture);
    }

    public static bool operator ==(ScriptBlock a, ScriptBlock b)
    {
        return a.Equals(b);
    }

    public static bool operator !=(ScriptBlock a, ScriptBlock b)
    {
        return !a.Equals(b);
    }
}

/// <summary>A list in a script. It never changes: a box that adds something gives back another one.</summary>
public sealed class ScriptList<T> : IReadOnlyList<T>
{
    private readonly T[] _items;

    /// <param name="items">Whoever made the array does not change it any more.</param>
    public ScriptList(params T[] items)
    {
        ArgumentNullException.ThrowIfNull(items);
        _items = items;
    }

    public static ScriptList<T> Empty
    {
        get;
    } = new();

    public int Count => _items.Length;

    public T this[int index] => _items[index];

    public ReadOnlySpan<T> Items => _items;

    public IEnumerator<T> GetEnumerator()
    {
        return ((IEnumerable<T>)_items).GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }
}

/// <summary>Chance for a box in C#. It is calculated, so the same box in the same round gets the same numbers however many cores there are.</summary>
/// <param name="Seed">What it is calculated from.</param>
public readonly record struct ScriptDice(ulong Seed)
{
    /// <summary>From 0 up to but not including 1.</summary>
    /// <param name="draw">Another one for another number.</param>
    public double Fraction(int draw = 0)
    {
        return SeededDice.ToFraction(SeededDice.Mix(Seed, (ulong)draw));
    }
}

/// <summary>A variable that every cell has, for a box that looks at many cells. The input of the box is the name of the variable.</summary>
/// <remarks>Each core has its own, because it remembers what it has counted.</remarks>
/// <typeparam name="T"><c>bool</c>, <c>int</c> or <c>double</c>, which fits all of them.</typeparam>
public sealed class ScriptCells<T>(ICellGrid grid, int layer) where T : struct
{
    // The size of the parts that the engine gives to one core.
    private const int Together = 4096;

    // So many cells one after the other, and it is worth to count for all of the part at once.
    private const int Row = 16;

    private readonly double[] _one = new double[1];
    private double[] _counted = [];
    private int _count;
    private int _first;
    private int _last = -2;
    private int _streak;
    private (CellsAround What, CellNeighbours Which, int Within) _question;

    public CellGridInfo Info => grid.Info;

    /// <summary>What a cell has. One outside of the grid has nothing.</summary>
    public T this[ScriptCell cell] => (uint)cell.Number < (uint)grid.Info.CellCount ? As(grid.Read(layer, cell.Number)) : default;

    /// <summary>What is around a cell, without the cell itself.</summary>
    /// <param name="cell">The cell in the middle.</param>
    /// <param name="what">What to find out.</param>
    /// <param name="which">Which ones count.</param>
    /// <param name="within">How many steps away they may be.</param>
    public double Around(ScriptCell cell, CellsAround what, CellNeighbours which = CellNeighbours.All, int within = 1)
    {
        var number = cell.Number;
        if (_question == (what, which, within) && (uint)(number - _first) < (uint)_count)
        {
            return _counted[number - _first];
        }

        return Ask(number, what, which, within);
    }

    /// <summary>Called by the engine when cells have changed.</summary>
    public void Forget()
    {
        (_count, _last, _streak) = (0, -2, 0);
    }

    private double Ask(int number, CellsAround what, CellNeighbours which, int within)
    {
        var count = (int)grid.Info.CellCount;
        if ((uint)number >= (uint)count)
        {
            return 0;
        }

        if (_question != (what, which, within))
        {
            _question = (what, which, within);
            Forget();
        }

        // Counting for a whole row costs much less than doing it cell by cell, but only when they are all wanted.
        _streak = number == _last + 1 ? _streak + 1 : 0;
        _last = number;
        if (_streak < Row)
        {
            grid.Around(layer, new FlowBatch(FlowKind.Cell, number, 1), what, which, within, _one);
            return _one[0];
        }

        _first = number;
        _count = Math.Min(Together - number % Together, count - number);
        _last = number + _count - 1;
        _counted = _counted.Length == 0 ? new double[Together] : _counted;
        grid.Around(layer, new FlowBatch(FlowKind.Cell, number, _count), what, which, within, _counted.AsSpan(0, _count));
        return _counted[0];
    }

    private static T As(double value)
    {
        return typeof(T) == typeof(bool) ? (T)(object)(value != 0) : typeof(T) == typeof(int) ? (T)(object)(int)value : (T)(object)value;
    }
}
