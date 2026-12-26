//
// RigidMotion.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Machines;

/// <summary>
///     A movement that keeps the form: a turn about the world's origin and then a shift. With double precision, because the parts of a
///     machine are measured in hundredths of a millimetre. (A <i>rigid transform</i>; the turn is a unit quaternion.)
/// </summary>
/// <remarks><c>default</c> is not a movement. Standing still is <see cref="None" />.</remarks>
public readonly record struct RigidMotion(double X, double Y, double Z, double W, Double3 Shift)
{
    public static RigidMotion None => new(0, 0, 0, 1, Double3.Zero);

    /// <summary>The turn about an axis through a point. Positive is counter-clockwise when the axis points at you.</summary>
    /// <param name="point">Anywhere on the axis.</param>
    /// <param name="axis">With length 1.</param>
    /// <param name="angle">In radians. May be many turns.</param>
    public static RigidMotion About(Double3 point, Double3 axis, double angle)
    {
        var (sin, cos) = Math.SinCos(angle / 2);
        var turn = new RigidMotion(axis.X * sin, axis.Y * sin, axis.Z * sin, cos, Double3.Zero);
        return turn with { Shift = point - turn.Turned(point) };
    }

    public static RigidMotion Along(Double3 shift)
    {
        return None with { Shift = shift };
    }

    /// <summary>From the origin to where something is.</summary>
    public static RigidMotion Of(Pose pose)
    {
        var turn = pose.Rotation;
        return new RigidMotion(turn.X, turn.Y, turn.Z, turn.W, pose.Position);
    }

    /// <summary>The movement that takes this one back.</summary>
    public RigidMotion Back()
    {
        var turn = new RigidMotion(-X, -Y, -Z, W, Double3.Zero);
        return turn with { Shift = turn.Turned(Double3.Zero - Shift) };
    }

    /// <summary>Where a point goes.</summary>
    public Double3 Moved(Double3 point)
    {
        return Turned(point) + Shift;
    }

    /// <summary>Where a direction points then.</summary>
    public Double3 Turned(Double3 direction)
    {
        var own = new Double3(X, Y, Z);
        var side = Double3.Cross(own, direction) * 2;
        return direction + side * W + Double3.Cross(own, side);
    }

    /// <summary>The point that goes to this place.</summary>
    public Double3 Back(Double3 point)
    {
        return new RigidMotion(-X, -Y, -Z, W, Double3.Zero).Turned(point - Shift);
    }

    /// <summary>This movement after another one, which is given in the world as it was before both.</summary>
    public RigidMotion After(in RigidMotion first)
    {
        return new RigidMotion(
            W * first.X + X * first.W + Y * first.Z - Z * first.Y,
            W * first.Y - X * first.Z + Y * first.W + Z * first.X,
            W * first.Z + X * first.Y - Y * first.X + Z * first.W,
            W * first.W - X * first.X - Y * first.Y - Z * first.Z,
            Moved(first.Shift));
    }

    /// <summary>Where an object is after the movement.</summary>
    public Pose Moved(Pose pose)
    {
        var turn = After(new RigidMotion(pose.Rotation.X, pose.Rotation.Y, pose.Rotation.Z, pose.Rotation.W, Double3.Zero));
        return new Pose(Moved((Double3)pose.Position).ToVector3(), Quaternion.Normalize(new Quaternion((float)turn.X, (float)turn.Y, (float)turn.Z, (float)turn.W)));
    }
}
