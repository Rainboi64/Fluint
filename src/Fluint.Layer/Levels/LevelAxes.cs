//
// LevelAxes.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Levels;

/// <summary>
///     The six directions of the level's axes, with the names a person uses for them.
/// </summary>
/// <remarks>
///     <b>The coordinate convention of every level.</b> One unit is one metre. The system is right-handed with Y
///     up: <c>+X</c> is east, <c>-X</c> west, <c>+Y</c> up, <c>-Y</c> down, <c>+Z</c> south and <c>-Z</c> north.
///     Seen from above with north at the top, X grows to the right and Z grows downwards, like the pixels of an
///     image. "Forwards" for something that has a facing direction is <c>-Z</c> (north), as it is for the
///     camera and for OpenGL. glTF uses the same axes and unit, so exporting to it converts nothing.
///     Angles are in degrees; a positive rotation is counter-clockwise when the axis points at you.
/// </remarks>
public enum LevelDirection
{
    /// <summary>+X.</summary>
    East,

    /// <summary>-X.</summary>
    West,

    /// <summary>+Y.</summary>
    Up,

    /// <summary>-Y.</summary>
    Down,

    /// <summary>+Z.</summary>
    South,

    /// <summary>-Z.</summary>
    North
}

/// <summary>The directions one can walk in, for what cannot point up or down.</summary>
public enum HorizontalDirection
{
    North,
    South,
    East,
    West
}

/// <summary>One of the three axes.</summary>
public enum LevelAxis
{
    X,
    Y,
    Z
}

/// <summary>Conversions between <see cref="LevelDirection" />, <see cref="LevelAxis" /> and vectors.</summary>
public static class LevelAxes
{
    public static Vector3 ToVector(this LevelDirection direction)
    {
        return direction switch
        {
            LevelDirection.East => new Vector3(1, 0, 0),
            LevelDirection.West => new Vector3(-1, 0, 0),
            LevelDirection.Up => new Vector3(0, 1, 0),
            LevelDirection.Down => new Vector3(0, -1, 0),
            LevelDirection.South => new Vector3(0, 0, 1),
            LevelDirection.North => new Vector3(0, 0, -1),
            _ => throw new ArgumentOutOfRangeException(nameof(direction))
        };
    }

    public static LevelDirection ToDirection(this HorizontalDirection direction)
    {
        return direction switch
        {
            HorizontalDirection.North => LevelDirection.North,
            HorizontalDirection.South => LevelDirection.South,
            HorizontalDirection.East => LevelDirection.East,
            HorizontalDirection.West => LevelDirection.West,
            _ => throw new ArgumentOutOfRangeException(nameof(direction))
        };
    }

    public static Vector3 ToVector(this LevelAxis axis)
    {
        return axis switch
        {
            LevelAxis.X => new Vector3(1, 0, 0),
            LevelAxis.Y => new Vector3(0, 1, 0),
            LevelAxis.Z => new Vector3(0, 0, 1),
            _ => throw new ArgumentOutOfRangeException(nameof(axis))
        };
    }

    /// <summary>The direction a vector points in most. Ties go to the first of up/down, east/west, south/north.</summary>
    public static LevelDirection Nearest(Vector3 vector)
    {
        var (x, y, z) = (Math.Abs(vector.X), Math.Abs(vector.Y), Math.Abs(vector.Z));

        // The margin makes a 45 degree slope count as a floor on every machine, whatever the last bit says.
        const float margin = 1e-4f;
        if (y >= x - margin && y >= z - margin)
        {
            return vector.Y >= 0 ? LevelDirection.Up : LevelDirection.Down;
        }

        return x >= z - margin
            ? vector.X >= 0 ? LevelDirection.East : LevelDirection.West
            : vector.Z >= 0 ? LevelDirection.South : LevelDirection.North;
    }
}
