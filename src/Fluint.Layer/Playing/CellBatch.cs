//
// CellBatch.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;

namespace Fluint.Layer.Playing;

/// <summary>Cells of a grid, many at once: which ones, and a value for each.</summary>
/// <remarks>The numbers are kept as columns and not as one object per cell, so there is one call for thousands of cells.</remarks>
public readonly struct CellBatch
{
    private readonly int[]? _ids;
    private readonly double[]? _values;

    /// <param name="ids">Their numbers. There may be more in the list than count.</param>
    /// <param name="values">Their values.</param>
    /// <param name="count">How many there are.</param>
    public CellBatch(int[] ids, double[] values, int count)
    {
        (_ids, _values, Count) = (ids, values, count);
    }

    /// <summary>Neighbouring cells, such as all of a grid.</summary>
    /// <param name="first">The number of the first one.</param>
    /// <param name="count">How many there are.</param>
    /// <param name="values">Their values, or null when all are 0.</param>
    public CellBatch(int first, int count, double[]? values = null)
    {
        (First, Count, _values) = (first, count, values);
    }

    public int Count
    {
        get;
    }

    /// <summary>Whether the numbers simply count up from <see cref="First" />.</summary>
    public bool IsRange => _ids == null;

    /// <summary>The first number of a range.</summary>
    public int First
    {
        get;
    }

    /// <summary>The numbers of the cells. Empty for a range.</summary>
    public ReadOnlySpan<int> Ids => _ids == null ? default : _ids.AsSpan(0, Count);

    /// <summary>The values. Empty when all are 0.</summary>
    public ReadOnlySpan<double> Values => _values == null ? default : _values.AsSpan(0, Count);

    public int IdOf(int index)
    {
        return _ids == null ? First + index : _ids[index];
    }
}

/// <summary>Collects what is to be written into cells. The memory is kept for the next time.</summary>
/// <param name="name">What it is called in messages.</param>
/// <param name="limit">With more than this the run ends. It protects the memory from a script that never stops.</param>
public sealed class CellWrites(string name, int limit)
{
    private const int Smallest = 4;

    private int[] _ids = [];
    private double[] _values = [];

    public int Count
    {
        get;
        private set;
    }

    public void Add(int cell, double value)
    {
        var count = Count;
        if (count == _ids.Length)
        {
            MakeRoom();
        }

        _ids[count] = cell;
        _values[count] = value;
        Count = count + 1;
    }

    /// <summary>What was collected so far. It is valid until <see cref="Clear" />.</summary>
    public CellBatch Look()
    {
        return new CellBatch(_ids, _values, Count);
    }

    public void Clear()
    {
        Count = 0;
    }

    private void MakeRoom()
    {
        if (Count >= limit)
        {
            throw new ScriptException(name, $"\"{name}\" is set in more than {limit} cells at once.", RunLimits.Hint);
        }

        var size = (int)Math.Min(Math.Max(Smallest, 2L * Count), limit);
        Array.Resize(ref _ids, size);
        Array.Resize(ref _values, size);
    }
}
