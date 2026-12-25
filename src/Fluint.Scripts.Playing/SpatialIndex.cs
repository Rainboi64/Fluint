//
// SpatialIndex.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Fluint.Layer.Levels;

namespace Fluint.Scripts.Playing;

/// <summary>Finds boxes by where they are, with a rough grid of lists. Many threads may ask at once while nobody changes it.</summary>
/// <param name="size">The length of a side of a cell. Best is about the size of the usual box.</param>
internal sealed class SpatialIndex(double size)
{
    // Something as large as a landscape would be in thousands of cells. There are few of those, so they are simply looked at.
    private const long MostCells = 512;

    private readonly Dictionary<long, List<Item>> _cells = [];
    private readonly List<Item> _large = [];

    public void Add(int id, in LevelBounds bounds)
    {
        var range = RangeOf(bounds);
        if (range.Count > MostCells)
        {
            _large.Add(new Item(id, bounds));
            return;
        }

        foreach (var key in range)
        {
            ref var cell = ref CollectionsMarshal.GetValueRefOrAddDefault(_cells, key, out _);
            (cell ??= []).Add(new Item(id, bounds));
        }
    }

    public void Remove(int id, in LevelBounds bounds)
    {
        var range = RangeOf(bounds);
        if (range.Count > MostCells)
        {
            RemoveFrom(_large, id);
            return;
        }

        foreach (var key in range)
        {
            if (_cells.TryGetValue(key, out var cell))
            {
                RemoveFrom(cell, id);
                if (cell.Count == 0)
                {
                    _cells.Remove(key);
                }
            }
        }
    }

    /// <summary>Everything that overlaps, sorted by number.</summary>
    /// <param name="bounds">Where to look.</param>
    /// <param name="except">A number to leave out.</param>
    /// <param name="found">Gets the numbers; null when it is enough to know whether there is one.</param>
    /// <returns>Whether there is any.</returns>
    public bool Find(in LevelBounds bounds, int except, List<int>? found)
    {
        var any = Look(_large, bounds, except, found);
        if (any && found == null)
        {
            return true;
        }

        var range = RangeOf(bounds);
        if (range.Count > _cells.Count)
        {
            foreach (var cell in _cells.Values)
            {
                any |= Look(cell, bounds, except, found);
            }
        }
        else
        {
            foreach (var key in range)
            {
                if (_cells.TryGetValue(key, out var cell) && Look(cell, bounds, except, found))
                {
                    any = true;
                    if (found == null)
                    {
                        return true;
                    }
                }
            }
        }

        if (found is { Count: > 1 })
        {
            // A box that reaches into several cells was found in each of them.
            found.Sort();
            var kept = 1;
            for (var i = 1; i < found.Count; i++)
            {
                if (found[i] != found[kept - 1])
                {
                    found[kept++] = found[i];
                }
            }

            found.RemoveRange(kept, found.Count - kept);
        }

        return any;
    }

    private static bool Look(List<Item> items, in LevelBounds bounds, int except, List<int>? found)
    {
        var any = false;
        foreach (ref readonly var item in CollectionsMarshal.AsSpan(items))
        {
            if (item.Id != except && item.Bounds.Overlaps(bounds))
            {
                any = true;
                if (found == null)
                {
                    return true;
                }

                found.Add(item.Id);
            }
        }

        return any;
    }

    private static void RemoveFrom(List<Item> items, int id)
    {
        var index = items.FindIndex(item => item.Id == id);
        if (index >= 0)
        {
            items[index] = items[^1];
            items.RemoveAt(items.Count - 1);
        }
    }

    private Range RangeOf(in LevelBounds bounds)
    {
        return new Range(Cell(bounds.Min.X), Cell(bounds.Min.Y), Cell(bounds.Min.Z), Cell(bounds.Max.X), Cell(bounds.Max.Y), Cell(bounds.Max.Z));
    }

    private int Cell(double position)
    {
        return (int)Math.Clamp(Math.Floor(position / size), -(1 << 20), (1 << 20) - 1);
    }

    private readonly record struct Item(int Id, LevelBounds Bounds);

    private readonly record struct Range(int X, int Y, int Z, int ToX, int ToY, int ToZ)
    {
        public long Count => (ToX - X + 1L) * (ToY - Y + 1L) * (ToZ - Z + 1L);

        public IEnumerator<long> GetEnumerator()
        {
            for (var x = X; x <= ToX; x++)
            {
                for (var y = Y; y <= ToY; y++)
                {
                    for (var z = Z; z <= ToZ; z++)
                    {
                        const long mask = (1 << 21) - 1;
                        yield return ((x & mask) << 42) | ((y & mask) << 21) | (z & mask);
                    }
                }
            }
        }
    }
}
