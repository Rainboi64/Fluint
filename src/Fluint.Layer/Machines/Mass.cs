//
// Mass.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Layer.Machines;

/// <summary>How heavy something is, where its middle is and how hard it is to turn. Several can be added to one.</summary>
/// <param name="Kilograms">0 for what has no inside.</param>
/// <param name="Middle">The centre of mass.</param>
/// <param name="Inertia">About that point.</param>
public readonly record struct Mass(double Kilograms, Double3 Middle, Inertia Inertia)
{
    /// <summary>On earth, in metres per second squared. The Y axis points up.</summary>
    public const double Gravity = 9.81;

    public static Mass None => default;

    /// <summary>Both together, as one piece.</summary>
    public static Mass operator +(in Mass a, in Mass b)
    {
        // Exactly the same numbers when there is nothing to add.
        if (a.Kilograms <= 0 || b.Kilograms <= 0)
        {
            return a.Kilograms > 0 ? a : b;
        }

        var all = a.Kilograms + b.Kilograms;
        var middle = a.Middle + (b.Middle - a.Middle) * (b.Kilograms / all);
        return new Mass(all, middle, a.Inertia + Inertia.OfPoint(a.Kilograms, a.Middle - middle) + b.Inertia + Inertia.OfPoint(b.Kilograms, b.Middle - middle));
    }

    /// <summary>The same after a movement.</summary>
    public Mass Moved(in RigidMotion motion)
    {
        return new Mass(Kilograms, motion.Moved(Middle), Inertia.Turned(motion));
    }

    /// <summary>The same in the world, when this is relative to an object that is there.</summary>
    public Mass Moved(in Pose pose)
    {
        var turn = new RigidMotion(pose.Rotation.X, pose.Rotation.Y, pose.Rotation.Z, pose.Rotation.W, Double3.Zero);
        return new Mass(Kilograms, pose.ToWorld(Middle), Inertia.Turned(turn));
    }
}

/// <summary>How hard something is to turn, in kg·m². A symmetric tensor; those outside the diagonal are the numbers in the matrix, with their sign.</summary>
public readonly record struct Inertia(double XX, double YY, double ZZ, double XY = 0, double YZ = 0, double ZX = 0)
{
    /// <summary>Whether it is only about the axes themselves.</summary>
    public bool IsDiagonal => XY == 0 && YZ == 0 && ZX == 0;

    public static Inertia operator +(in Inertia a, in Inertia b)
    {
        return new Inertia(a.XX + b.XX, a.YY + b.YY, a.ZZ + b.ZZ, a.XY + b.XY, a.YZ + b.YZ, a.ZX + b.ZX);
    }

    public static Inertia operator *(in Inertia a, double factor)
    {
        return new Inertia(a.XX * factor, a.YY * factor, a.ZZ * factor, a.XY * factor, a.YZ * factor, a.ZX * factor);
    }

    /// <summary>The tensor times a vector.</summary>
    public static Double3 operator *(in Inertia a, Double3 turning)
    {
        return new Double3(a.XX * turning.X + a.XY * turning.Y + a.ZX * turning.Z, a.XY * turning.X + a.YY * turning.Y + a.YZ * turning.Z, a.ZX * turning.X + a.YZ * turning.Y + a.ZZ * turning.Z);
    }

    /// <summary>Of a mass in one point.</summary>
    /// <param name="kilograms">The mass.</param>
    /// <param name="offset">Where it is, from the point that is turned about.</param>
    public static Inertia OfPoint(double kilograms, Double3 offset)
    {
        var (x, y, z) = (offset.X, offset.Y, offset.Z);
        return new Inertia(kilograms * (y * y + z * z), kilograms * (z * z + x * x), kilograms * (x * x + y * y), -kilograms * x * y, -kilograms * y * z, -kilograms * z * x);
    }

    /// <summary>The same thing after it has been turned.</summary>
    public Inertia Turned(in RigidMotion motion)
    {
        if (motion is { X: 0, Y: 0, Z: 0 })
        {
            return this;
        }

        var (a, b, c) = (motion.Turned(new Double3(1, 0, 0)), motion.Turned(new Double3(0, 1, 0)), motion.Turned(new Double3(0, 0, 1)));
        var (x, y, z) = (a * XX + b * XY + c * ZX, a * XY + b * YY + c * YZ, a * ZX + b * YZ + c * ZZ);
        return new Inertia(
            x.X * a.X + y.X * b.X + z.X * c.X, x.Y * a.Y + y.Y * b.Y + z.Y * c.Y, x.Z * a.Z + y.Z * b.Z + z.Z * c.Z,
            x.X * a.Y + y.X * b.Y + z.X * c.Y, x.Y * a.Z + y.Y * b.Z + z.Y * c.Z, x.Z * a.X + y.Z * b.X + z.Z * c.X);
    }

    /// <summary>The inverse tensor. Everything is 0 when there is none.</summary>
    public Inertia Inverse()
    {
        var (a, b, c) = (YY * ZZ - YZ * YZ, YZ * ZX - XY * ZZ, XY * YZ - YY * ZX);
        var all = XX * a + XY * b + ZX * c;
        return !(Math.Abs(all) > 0) ? default : new Inertia(a / all, (XX * ZZ - ZX * ZX) / all, (XX * YY - XY * XY) / all, b / all, (XY * ZX - XX * YZ) / all, c / all);
    }
}
