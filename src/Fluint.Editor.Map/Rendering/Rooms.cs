//
// Rooms.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;

namespace Fluint.Editor.Map.Rendering;

/// <summary>Who has which part of one long row. What is given back is given away again, and parts that are free beside each other become one.</summary>
internal sealed class Rooms(int first = 0)
{
    private readonly SortedList<int, int> _free = [];

    /// <summary>Where the row ends for now.</summary>
    public int End
    {
        get;
        private set;
    } = first;

    /// <summary>How much of it is in use.</summary>
    public int Used
    {
        get;
        private set;
    }

    public int Take(int length)
    {
        if (length == 0)
        {
            return 0;
        }

        Used += length;
        for (var i = 0; i < _free.Count; i++)
        {
            var (from, size) = (_free.GetKeyAtIndex(i), _free.GetValueAtIndex(i));
            if (size < length)
            {
                continue;
            }

            _free.RemoveAt(i);
            if (size > length)
            {
                _free.Add(from + length, size - length);
            }

            return from;
        }

        End += length;
        return End - length;
    }

    public void Give(int from, int length)
    {
        if (length == 0)
        {
            return;
        }

        Used -= length;
        _free.Add(from, length);
        var i = _free.IndexOfKey(from);
        if (i + 1 < _free.Count && from + length == _free.GetKeyAtIndex(i + 1))
        {
            length += _free.GetValueAtIndex(i + 1);
            _free.RemoveAt(i + 1);
            _free[from] = length;
        }

        if (i > 0 && _free.GetKeyAtIndex(i - 1) + _free.GetValueAtIndex(i - 1) == from)
        {
            _free.RemoveAt(i);
            (from, length) = (_free.GetKeyAtIndex(i - 1), _free.GetValueAtIndex(i - 1) + length);
            _free[from] = length;
        }

        if (from + length == End)
        {
            End = from;
            _free.Remove(from);
        }
    }
}
