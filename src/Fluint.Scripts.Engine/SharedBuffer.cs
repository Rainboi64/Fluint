//
// SharedBuffer.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Threading;
using Fluint.Layer.Levels;

namespace Fluint.Scripts.Engine;

/// <summary>What wants to happen to the cells of a shared value. One script has one while it calculates, and one more is where all of them come together.</summary>
/// <remarks>It is as large as the grid, but only the parts of it are looked at in which something was written.</remarks>
internal sealed class SharedBuffer
{
    /// <summary>So many cells belong together, as many as one core gets at once.</summary>
    public const int Part = 4096;

    private readonly byte[] _touched;

    /// <param name="like">Cells of the value: the buffer has the same type and number.</param>
    public SharedBuffer(Array like)
    {
        (Type, Count) = (like.GetType(), like.Length);
        Values = Array.CreateInstance(Type.GetElementType()!, Count);
        Adds = like is byte[] ? null : Array.CreateInstance(Type.GetElementType()!, Count);
        Marks = new byte[Count];
        _touched = new byte[(Count + Part - 1) / Part];
    }

    public Type Type
    {
        get;
    }

    public int Count
    {
        get;
    }

    public int Parts => _touched.Length;

    /// <summary>What was set, where <see cref="Marks" /> is 1.</summary>
    public Array Values
    {
        get;
    }

    /// <summary>What was added. Null for a truth.</summary>
    public Array? Adds
    {
        get;
    }

    public byte[] Marks
    {
        get;
    }

    public bool IsTouched(int part)
    {
        return _touched[part] != 0;
    }

    /// <summary>Says that something was written in this range. Many threads may at once.</summary>
    public void Touch(int from, int to)
    {
        for (var part = from / Part; part <= (to - 1) / Part; part++)
        {
            Volatile.Write(ref _touched[part], 1);
        }
    }

    public void Set(int cell, double value)
    {
        Marks[cell] = 1;
        switch (Values)
        {
            case float[] numbers:
                numbers[cell] = ScriptMath.ToCell(value);
                break;
            case int[] whole:
                whole[cell] = ScriptMath.ToWhole(value);
                break;
            case byte[] small:
                small[cell] = (byte)(value != 0 ? 1 : 0);
                break;
        }
    }

    public void Add(int cell, double by)
    {
        switch (Adds)
        {
            case float[] numbers:
                numbers[cell] = ScriptMath.ToCell(numbers[cell] + by);
                break;
            case int[] whole:
                whole[cell] = ScriptMath.ToWhole(whole[cell] + by);
                break;
        }
    }

    /// <summary>Puts what another one wants on top of what this one does: what it sets counts, and what it adds is added.</summary>
    public void Take(SharedBuffer other, int part)
    {
        var (from, to) = (part * Part, Math.Min(Count, (part + 1) * Part));
        switch (Values)
        {
            case float[] numbers:
                Take(numbers, (float[])other.Values, other.Marks, from, to);
                var (more, sums) = ((float[])other.Adds!, (float[])Adds!);
                for (var i = from; i < to; i++)
                {
                    sums[i] += more[i];
                }

                break;
            case int[] whole:
                Take(whole, (int[])other.Values, other.Marks, from, to);
                var (others, all) = ((int[])other.Adds!, (int[])Adds!);
                for (var i = from; i < to; i++)
                {
                    all[i] = Together(all[i], others[i]);
                }

                break;
            case byte[] small:
                Take(small, (byte[])other.Values, other.Marks, from, to);
                break;
        }

        Volatile.Write(ref _touched[part], 1);
    }

    private void Take<T>(T[] into, T[] from, byte[] marks, int first, int end)
    {
        if (marks.AsSpan(first, end - first).IndexOfAnyExcept((byte)0) < 0)
        {
            return;
        }

        for (var i = first; i < end; i++)
        {
            if (marks[i] != 0)
            {
                (into[i], Marks[i]) = (from[i], 1);
            }
        }
    }

    /// <summary>Forgets a part.</summary>
    public void Clear(int part)
    {
        if (_touched[part] == 0)
        {
            return;
        }

        var (from, count) = (part * Part, Math.Min(Count, (part + 1) * Part) - part * Part);
        Array.Clear(Marks, from, count);
        if (Adds != null)
        {
            Array.Clear(Adds, from, count);
        }

        _touched[part] = 0;
    }

    /// <summary>Changes the cells of a part, and notes the tiles in which one is another than before.</summary>
    public void Apply(int part, LevelField field, double least, double most, byte[] tiles)
    {
        var info = field.Info;
        var end = Math.Min(Count, (part + 1) * Part);
        for (var from = part * Part; from < end;)
        {
            // Along one row, and not over the edge of a tile.
            var (east, _, south) = info.CoordinatesOf(from);
            var to = Math.Min(end, from + Math.Min(info.East - east, LevelField.TileSide - east % LevelField.TileSide));
            var isNew = field.Cells switch
            {
                float[] numbers => Apply(numbers, (float[])Values, (float[])Adds!, from, to, least, most),
                int[] whole => Apply(whole, (int[])Values, (int[])Adds!, from, to, least, most),
                _ => Apply((byte[])field.Cells, (byte[])Values, from, to)
            };
            if (isNew)
            {
                Volatile.Write(ref tiles[east / LevelField.TileSide + field.TilesEast * (south / LevelField.TileSide)], 1);
            }

            from = to;
        }
    }

    private bool Apply(float[] cells, float[] values, float[] adds, int from, int to, double least, double most)
    {
        var isNew = false;
        var (low, high) = ((float)least, (float)most);
        for (var i = from; i < to; i++)
        {
            var before = cells[i];
            var next = (Marks[i] != 0 ? values[i] : before) + adds[i];
            next = float.IsFinite(next) ? next > low ? next < high ? next : high : low : before;
            next += 0f;
            isNew |= next != before;
            cells[i] = next;
        }

        return isNew;
    }

    private bool Apply(int[] cells, int[] values, int[] adds, int from, int to, double least, double most)
    {
        var isNew = false;
        for (var i = from; i < to; i++)
        {
            var before = cells[i];
            var next = (int)Math.Clamp((double)(Marks[i] != 0 ? values[i] : before) + adds[i], least, most);
            isNew |= next != before;
            cells[i] = next;
        }

        return isNew;
    }

    private bool Apply(byte[] cells, byte[] values, int from, int to)
    {
        var isNew = false;
        for (var i = from; i < to; i++)
        {
            if (Marks[i] != 0)
            {
                isNew |= cells[i] != values[i];
                cells[i] = values[i];
            }
        }

        return isNew;
    }

    private static int Together(int a, int b)
    {
        return (int)Math.Clamp((long)a + b, int.MinValue, int.MaxValue);
    }
}
