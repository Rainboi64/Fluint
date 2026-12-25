//
// NearCells.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using Fluint.Layer.Playing;

namespace Fluint.Scripts.Engine;

/// <summary>Finds the cells that have something, and those beside one. Every core has its own.</summary>
/// <remarks>Empty cells are skipped many at a time, so a grid in which little happens costs little.</remarks>
internal sealed class NearCells
{
    private readonly List<(int From, int To)> _found = [];
    private byte[] _marks = [];

    /// <summary>Which of the cells from this one up to but not including the other it is worth to look at, as pieces of cells one after the other.</summary>
    public List<(int From, int To)> Among(CellGridInfo info, Array cells, int from, int to)
    {
        _found.Clear();
        if (_marks.Length < info.East)
        {
            _marks = new byte[info.East];
        }

        for (var at = from; at < to;)
        {
            var (east, up, south) = info.CoordinatesOf(at);
            var count = Math.Min(info.East - east, to - at);
            var marks = _marks.AsSpan(0, count);
            var isMarked = false;
            for (var y = info.Up > 1 ? -1 : 0; y <= (info.Up > 1 ? 1 : 0); y++)
            {
                for (var z = info.South > 1 ? -1 : 0; z <= (info.South > 1 ? 1 : 0); z++)
                {
                    if (info.Neighbour(info.IdOf(0, up, south), 0, y, z) is var row and >= 0)
                    {
                        isMarked = cells switch
                        {
                            float[] numbers => Mark<float>(numbers.AsSpan(row, info.East), east, marks, info.Wraps, isMarked),
                            int[] whole => Mark<int>(whole.AsSpan(row, info.East), east, marks, info.Wraps, isMarked),
                            _ => Mark<byte>(((byte[])cells).AsSpan(row, info.East), east, marks, info.Wraps, isMarked)
                        };
                    }
                }
            }

            if (isMarked)
            {
                Collect(marks, at);
            }

            at += count;
        }

        return _found;
    }

    private static bool Mark<T>(ReadOnlySpan<T> row, int east, Span<byte> marks, bool wraps, bool isMarked) where T : struct, IEquatable<T>
    {
        var (first, end) = (Math.Max(0, east - 1), Math.Min(row.Length, east + marks.Length + 1));
        var looked = row[first..end];
        for (var i = looked.IndexOfAnyExcept(default(T)); i >= 0;)
        {
            Set(first + i - east, marks);
            var next = looked[(i + 1)..].IndexOfAnyExcept(default(T));
            i = next < 0 ? -1 : i + 1 + next;
        }

        if (wraps && east == 0 && !row[^1].Equals(default))
        {
            Set(-1, marks);
        }

        if (wraps && east + marks.Length == row.Length && !row[0].Equals(default))
        {
            Set(marks.Length, marks);
        }

        return isMarked;

        void Set(int at, Span<byte> into)
        {
            if (!isMarked)
            {
                into.Clear();
                isMarked = true;
            }

            var (least, most) = (Math.Max(0, at - 1), Math.Min(into.Length, at + 2));
            if (most > least)
            {
                into[least..most].Fill(1);
            }
        }
    }

    private void Collect(ReadOnlySpan<byte> marks, int at)
    {
        for (var i = 0; i < marks.Length;)
        {
            var start = marks[i..].IndexOf((byte)1);
            if (start < 0)
            {
                return;
            }

            start += i;
            var length = marks[start..].IndexOfAnyExcept((byte)1);
            i = length < 0 ? marks.Length : start + length;

            // One row can go on where the one before has ended.
            if (_found.Count > 0 && _found[^1].To == at + start)
            {
                _found[^1] = (_found[^1].From, at + i);
            }
            else
            {
                _found.Add((at + start, at + i));
            }
        }
    }
}
