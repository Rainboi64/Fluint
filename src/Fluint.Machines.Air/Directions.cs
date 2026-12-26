//
// Directions.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Linq;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Machines.Air;

/// <summary>26 directions, to the sides, the edges and the corners of a cube. What is only known in these is known in all others too, without a jump from one to the next.</summary>
internal static class Directions
{
    public const int Count = 27;

    /// <summary>By number. The one in the middle is no direction, and never used.</summary>
    public static readonly Double3[] All = [.. Enumerable.Range(0, Count).Select(number => new Double3(number / 9 - 1, number / 3 % 3 - 1, number % 3 - 1).Normalized())];

    /// <summary>What a value is in any direction, from what it is in the three nearest ones.</summary>
    public static double At(float[] values, Double3 direction)
    {
        var (x, y, z) = (Math.Abs(direction.X), Math.Abs(direction.Y), Math.Abs(direction.Z));
        var (sx, sy, sz) = (direction.X < 0 ? -9 : 9, direction.Y < 0 ? -3 : 3, direction.Z < 0 ? -1 : 1);
        if (x < y)
        {
            (x, y, sx, sy) = (y, x, sy, sx);
        }

        if (y < z)
        {
            (y, z, sy, sz) = (z, y, sz, sy);
        }

        if (x < y)
        {
            (x, y, sx, sy) = (y, x, sy, sx);
        }

        const int middle = 13;
        return x <= 0 ? 1 : ((x - y) * values[middle + sx] + (y - z) * values[middle + sx + sy] + z * values[middle + sx + sy + sz]) / x;
    }
}
