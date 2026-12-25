//
// PackedNormal.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Scene;

/// <summary>A direction as one number, as <c>unpack_normal</c> in the shaders reads it: the eight sides of a diamond unfolded into a square, 12 bits for each side of it.</summary>
internal static class PackedNormal
{
    public static float Of(Vector3 normal)
    {
        var sum = Math.Abs(normal.X) + Math.Abs(normal.Y) + Math.Abs(normal.Z);
        if (sum <= 0)
        {
            return 0;
        }

        var (x, y) = (normal.X / sum, normal.Y / sum);
        if (normal.Z < 0)
        {
            (x, y) = ((1 - Math.Abs(y)) * (x >= 0 ? 1 : -1), (1 - Math.Abs(x)) * (y >= 0 ? 1 : -1));
        }

        return MathF.Floor(((x * 0.5f) + 0.5f) * 4094 + 0.5f) + (MathF.Floor(((y * 0.5f) + 0.5f) * 4094 + 0.5f) * 4096);
    }

    /// <summary>What the shaders get back.</summary>
    public static Vector3 Read(float number)
    {
        var rows = MathF.Floor(number / 4096);
        var (x, y) = ((number - (rows * 4096)) / 4094 * 2 - 1, rows / 4094 * 2 - 1);
        var z = 1 - Math.Abs(x) - Math.Abs(y);
        if (z < 0)
        {
            (x, y) = ((1 - Math.Abs(y)) * (x >= 0 ? 1 : -1), (1 - Math.Abs(x)) * (y >= 0 ? 1 : -1));
        }

        return Vector3.Normalize(new Vector3(x, y, z));
    }
}
