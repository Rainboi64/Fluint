//
// UprightPose.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Playing;

/// <summary>Where a thing is and where it looks.</summary>
/// <param name="Position">In metres.</param>
/// <param name="Direction">In degrees about the vertical axis: 0 is north, 90 west, as for every rotation in a level.</param>
public readonly record struct UprightPose(Vector3 Position, float Direction)
{
    /// <summary>The place that is this far ahead. Quarter turns are exact.</summary>
    public UprightPose Forward(double distance)
    {
        var turned = (double)Direction % 360;
        var (sin, cos) = turned switch
        {
            0 => (0.0, 1.0),
            90 or -270 => (1.0, 0.0),
            180 or -180 => (0.0, -1.0),
            270 or -90 => (-1.0, 0.0),
            _ => Math.SinCos(turned * Math.PI / 180)
        };
        return this with { Position = new Vector3((float)(Position.X - sin * distance), Position.Y, (float)(Position.Z - cos * distance)) };
    }

    /// <summary>Where the north side of something looks, whatever other way it is tilted.</summary>
    public static float DirectionOf(Quaternion rotation)
    {
        var north = Pose.Rotate(rotation, new Double3(0, 0, -1));
        if (Math.Abs(north.X) < 1e-9 && Math.Abs(north.Z) < 1e-9)
        {
            return 0; // It looks straight up or down.
        }

        // Rounded, because a quarter turn should be 90 and not 89.99999.
        return (float)Math.Round(Math.Atan2(-north.X, -north.Z) * 180 / Math.PI, 3) + 0f;
    }

    // Vector3.Equals treats nearly equal places as equal. A run has to give the same result to the last bit.
    public bool Equals(UprightPose other)
    {
        return Exact.Same(Position, other.Position) && Direction.Equals(other.Direction);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Exact.Hash(Position), Direction);
    }
}
