//
// Pose.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Levels;

/// <summary>
///     Where an object is and how it is turned, in world space. (Position plus rotation without scale is called
///     a <i>pose</i> or a <i>rigid transform</i>.)
/// </summary>
/// <remarks>
///     <para>
///         There is no scale on purpose. Scaling a solid changes its vertices instead, so a solid that says it is
///         0.2 m thick always is, normals never need correcting, and a rotated object that is stretched along a
///         world axis (which no position/rotation/scale triple can express) still comes out right.
///     </para>
///     <para>
///         Poses are in world space also for objects inside a group: a group only organises. Moving a group
///         therefore records one change per member, and exporters get world positions without walking up a tree.
///     </para>
/// </remarks>
[Component("fluint.transform")]
public readonly record struct Pose(Vector3 Position, Quaternion Rotation)
{
    public static Pose Identity => new(Vector3.Zero, Quaternion.Identity);

    public static Pose At(Vector3 position)
    {
        return new Pose(position, Quaternion.Identity);
    }

    /// <summary>
    ///     The rotation that turns by <paramref name="degrees" />.X about the X axis, then .Y about the Y axis,
    ///     then .Z about the Z axis, all of them the world's axes.
    /// </summary>
    public static Quaternion RotationFromDegrees(Vector3 degrees)
    {
        var x = About(LevelAxis.X, degrees.X);
        var y = About(LevelAxis.Y, degrees.Y);
        var z = About(LevelAxis.Z, degrees.Z);

        // With quaternions the rotation that happens first is written last.
        return Quaternion.Normalize(z * y * x);
    }

    /// <summary>
    ///     The rotation about one of the world's axes; positive is counter-clockwise when the axis points at you.
    ///     Quarter turns are exact, so that a box turned by 90 degrees still has straight sides.
    /// </summary>
    public static Quaternion About(LevelAxis axis, double degrees)
    {
        var (sin, cos) = Math.SinCos(degrees * Math.PI / 360);
        sin = Math.Abs(sin) < 1e-12 ? 0 : sin;
        cos = Math.Abs(cos) < 1e-12 ? 0 : cos;
        var direction = axis.ToVector() * (float)sin;
        return new Quaternion(direction.X, direction.Y, direction.Z, (float)cos);
    }

    /// <summary>How something is turned that looks along a way, as upright as that allows.</summary>
    /// <param name="way">In any length but 0.</param>
    /// <param name="otherwise">How it is turned when it looks straight up or down, where nothing says which side is which.</param>
    public static Quaternion RotationAlong(Double3 way, Quaternion otherwise)
    {
        var side = Double3.Cross(way, new Double3(0, 1, 0));
        return side.LengthSquared <= 1e-12 * way.LengthSquared ? otherwise : RotationFromAxes(Double3.Cross(side, way), side);
    }

    /// <summary>
    ///     The rotation that puts the own Y axis into the direction <paramref name="up" /> and the own X axis as near to
    ///     <paramref name="east" /> as that allows. Calculated without angles, so it is the same on every computer.
    /// </summary>
    public static Quaternion RotationFromAxes(Double3 up, Double3 east)
    {
        var y = up.Normalized();
        y = y == Double3.Zero ? new Double3(0, 1, 0) : y;
        var x = east - y * Double3.Dot(east, y);
        if (x.LengthSquared <= 1e-12 * east.LengthSquared)
        {
            // They are the same direction, so any other does.
            var other = Math.Abs(y.X) < 0.9 ? new Double3(1, 0, 0) : new Double3(0, 0, 1);
            x = other - y * Double3.Dot(other, y);
        }

        x = x.Normalized();
        var z = Double3.Cross(x, y);

        // From the axes to a quaternion, by way of its largest number, because dividing by a small one would lose digits.
        double qx, qy, qz, qw;
        if (x.X + y.Y + z.Z > 0)
        {
            var s = Math.Sqrt(1 + x.X + y.Y + z.Z) * 2;
            (qx, qy, qz, qw) = ((y.Z - z.Y) / s, (z.X - x.Z) / s, (x.Y - y.X) / s, s / 4);
        }
        else if (x.X > y.Y && x.X > z.Z)
        {
            var s = Math.Sqrt(1 + x.X - y.Y - z.Z) * 2;
            (qx, qy, qz, qw) = (s / 4, (x.Y + y.X) / s, (z.X + x.Z) / s, (y.Z - z.Y) / s);
        }
        else if (y.Y > z.Z)
        {
            var s = Math.Sqrt(1 + y.Y - x.X - z.Z) * 2;
            (qx, qy, qz, qw) = ((x.Y + y.X) / s, s / 4, (y.Z + z.Y) / s, (z.X - x.Z) / s);
        }
        else
        {
            var s = Math.Sqrt(1 + z.Z - x.X - y.Y) * 2;
            (qx, qy, qz, qw) = ((z.X + x.Z) / s, (y.Z + z.Y) / s, s / 4, (x.Y - y.X) / s);
        }

        var sign = qw < 0 ? -1 : 1;
        return new Quaternion((float)(qx * sign), (float)(qy * sign), (float)(qz * sign), (float)(qw * sign));
    }

    /// <summary>The same place, leaning over by the shortest way until its own up is this direction.</summary>
    public Pose Upright(Double3 up)
    {
        var (from, to) = (DirectionToWorld(new Double3(0, 1, 0)).Normalized(), up.Normalized());
        var cross = Double3.Cross(from, to);
        var w = 1 + Double3.Dot(from, to);
        if (w < 1e-9)
        {
            // Upside down: every way is the shortest, so over its own X axis.
            var side = DirectionToWorld(new Double3(1, 0, 0)).Normalized();
            return this with { Rotation = Quaternion.Normalize(new Quaternion((float)side.X, (float)side.Y, (float)side.Z, 0) * Rotation) };
        }

        if (cross == Double3.Zero)
        {
            return this;
        }

        var length = Math.Sqrt(cross.LengthSquared + w * w);
        return this with { Rotation = Quaternion.Normalize(new Quaternion((float)(cross.X / length), (float)(cross.Y / length), (float)(cross.Z / length), (float)(w / length)) * Rotation) };
    }

    /// <summary>The angles that <see cref="RotationFromDegrees" /> turns back into this rotation.</summary>
    public static Vector3 RotationToDegrees(Quaternion q)
    {
        var sinY = 2.0 * (q.W * q.Y - q.Z * q.X);
        double x, y, z;
        if (Math.Abs(sinY) > 0.9999999)
        {
            // Looking straight along the middle axis, X and Z turn about the same line ("gimbal lock").
            // Put the whole turn in X.
            y = Math.CopySign(Math.PI / 2, sinY);
            z = 0;
            x = 2 * Math.Atan2(q.X, q.W);
        }
        else
        {
            x = Math.Atan2(2.0 * (q.W * q.X + q.Y * q.Z), 1 - 2.0 * (q.X * q.X + q.Y * q.Y));
            y = Math.Asin(sinY);
            z = Math.Atan2(2.0 * (q.W * q.Z + q.X * q.Y), 1 - 2.0 * (q.Y * q.Y + q.Z * q.Z));
        }

        const double degrees = 180 / Math.PI;
        return new Vector3((float)(x * degrees), (float)(y * degrees), (float)(z * degrees));
    }

    /// <summary>A point given relative to this object, in world space.</summary>
    public Double3 ToWorld(Double3 local)
    {
        return Rotate(Rotation, local) + Position;
    }

    /// <summary>The place of something that is given relative to this object, in world space.</summary>
    public Pose ToWorld(Pose local)
    {
        return new Pose(ToWorld(local.Position).ToVector3(),
            Exact.Same(Rotation, Quaternion.Identity) ? local.Rotation
            : Exact.Same(local.Rotation, Quaternion.Identity) ? Rotation
            : Quaternion.Normalize(Rotation * local.Rotation));
    }

    /// <summary>A place in world space, relative to this object.</summary>
    public Pose ToLocal(Pose world)
    {
        return new Pose(ToLocal(world.Position).ToVector3(),
            Exact.Same(Rotation, Quaternion.Identity) ? world.Rotation : Quaternion.Normalize(Conjugate(Rotation) * world.Rotation));
    }

    /// <summary>A world-space point, relative to this object.</summary>
    public Double3 ToLocal(Double3 world)
    {
        return Rotate(Conjugate(Rotation), world - Position);
    }

    /// <summary>Turns a direction from the object's frame into the world's.</summary>
    public Double3 DirectionToWorld(Double3 local)
    {
        return Rotate(Rotation, local);
    }

    /// <summary>Turns a direction from the world's frame into the object's.</summary>
    public Double3 DirectionToLocal(Double3 world)
    {
        return Rotate(Conjugate(Rotation), world);
    }

    /// <summary>Rotates a vector by a unit quaternion.</summary>
    public static Double3 Rotate(Quaternion q, Double3 v)
    {
        if (q.X == 0 && q.Y == 0 && q.Z == 0)
        {
            return v; // Not rotated: return the number itself, not the number after rounding.
        }

        // A float quaternion is a unit only to 7 digits. Dividing by its squared length keeps sizes exact.
        var u = new Double3(q.X, q.Y, q.Z);
        double w = q.W;
        var scale = 2 / (u.LengthSquared + w * w);
        var cross = Double3.Cross(u, v);
        return v + (cross * w + Double3.Cross(u, cross)) * scale;
    }

    // Vector3.Equals and Quaternion.Equals accept a small difference; undo needs "exactly the value I left".
    public bool Equals(Pose other)
    {
        return Exact.Same(Position, other.Position) && Exact.Same(Rotation, other.Rotation);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Exact.Hash(Position), Rotation.X, Rotation.Y, Rotation.Z, Rotation.W);
    }

    private static Quaternion Conjugate(Quaternion q)
    {
        return new Quaternion(-q.X, -q.Y, -q.Z, q.W);
    }
}
