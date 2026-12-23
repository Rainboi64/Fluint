//
// CopyMapping.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Operations;

/// <summary>Scales copies of prefabs, which have no corners of their own that could move.</summary>
internal static class CopyMapping
{
    /// <summary>What a copy's pose and size have to be, so that it looks as if all its points had been moved with a function.</summary>
    /// <param name="pose">Where it is.</param>
    /// <param name="factor">Its size.</param>
    /// <param name="map">Moves, turns, stretches or mirrors, evenly in all of space.</param>
    /// <param name="moved">The new pose.</param>
    /// <param name="stretched">The new size.</param>
    /// <returns>False when it cannot look like that: its right angles would not be right angles any more.</returns>
    public static bool TryMap(Pose pose, Vector3 factor, Func<Double3, Double3> map, out Pose moved, out Vector3 stretched)
    {
        // Where the ends of the copy's three axes go.
        Double3[] units = [new(1, 0, 0), new(0, 1, 0), new(0, 0, 1)];
        var middle = map(pose.Position);
        var before = units.Select(pose.DirectionToWorld).ToArray();
        var after = before.Select(axis => map((Double3)pose.Position + axis) - middle).ToArray();
        (moved, stretched) = (pose with { Position = middle.ToVector3() }, factor);
        var lengths = after.Select(axis => axis.Length).ToArray();
        for (var i = 0; i < 3; i++)
        {
            var next = (i + 1) % 3;
            if (Math.Abs(Double3.Dot(after[i], after[next])) > 1e-4 * lengths[i] * lengths[next])
            {
                return false;
            }
        }

        // Something can be turned half around or mirrored twice with the same outcome. Take what turns it least.
        var signs = after.Select((axis, i) => Double3.Dot(axis, before[i]) < 0 ? -1.0 : 1.0).ToArray();
        var turned = after.Select((axis, i) => axis * (signs[i] / lengths[i])).ToArray();
        if (Double3.Dot(Double3.Cross(turned[0], turned[1]), turned[2]) < 0)
        {
            var flipped = Enumerable.Range(0, 3).MinBy(i => Double3.Dot(turned[i], before[i]));
            (turned[flipped], signs[flipped]) = (turned[flipped] * -1, -signs[flipped]);
        }

        stretched = new Vector3((float)(factor.X * lengths[0] * signs[0]), (float)(factor.Y * lengths[1] * signs[1]), (float)(factor.Z * lengths[2] * signs[2]));
        // Usually it was not turned, and then its rotation should not pick up rounding errors either.
        if (Enumerable.Range(0, 3).Any(i => (turned[i] - before[i]).Length > 1e-5))
        {
            moved = moved with { Rotation = RotationTo(turned) };
        }

        return true;
    }

    /// <summary>The rotation that turns the X, Y and Z axis into these.</summary>
    private static Quaternion RotationTo(Double3[] axes)
    {
        // Shepperd's method: four ways to the same result, of which the one with the largest divisor is exact enough.
        var (x, y, z) = (axes[0], axes[1], axes[2]);
        double[] squares = [1 + x.X - y.Y - z.Z, 1 - x.X + y.Y - z.Z, 1 - x.X - y.Y + z.Z, 1 + x.X + y.Y + z.Z];
        var (a, b, c) = (y.Z - z.Y, z.X - x.Z, x.Y - y.X);
        var (xy, xz, yz) = (x.Y + y.X, x.Z + z.X, y.Z + z.Y);
        var (qx, qy, qz, qw) = Array.IndexOf(squares, squares.Max()) switch
        {
            0 => (squares[0], xy, xz, a),
            1 => (xy, squares[1], yz, b),
            2 => (xz, yz, squares[2], c),
            _ => (a, b, c, squares[3])
        };
        return Quaternion.Normalize(new Quaternion((float)qx, (float)qy, (float)qz, (float)qw));
    }
}
