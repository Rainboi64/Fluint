//
// Double3.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Levels.Geometry;

/// <summary>
///     A vector of three doubles, for calculating. Documents store <see cref="Vector3" /> (floats).
/// </summary>
/// <remarks>
///     A float has about 7 digits. Intersecting planes and comparing volumes uses several of them up, so the
///     geometry code calculates in doubles and rounds to float once, when a result is stored.
/// </remarks>
public readonly record struct Double3(double X, double Y, double Z)
{
    public static Double3 Zero => default;

    public double LengthSquared => X * X + Y * Y + Z * Z;

    public double Length => Math.Sqrt(LengthSquared);

    /// <summary>The coordinate along axis 0 (X), 1 (Y) or 2 (Z).</summary>
    public double this[int axis] => axis switch { 0 => X, 1 => Y, 2 => Z, _ => throw new ArgumentOutOfRangeException(nameof(axis)) };

    public static implicit operator Double3(Vector3 v)
    {
        return new Double3(v.X, v.Y, v.Z);
    }

    public static Double3 operator +(Double3 a, Double3 b)
    {
        return new Double3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    }

    public static Double3 operator -(Double3 a, Double3 b)
    {
        return new Double3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    }

    public static Double3 operator -(Double3 a)
    {
        return new Double3(-a.X, -a.Y, -a.Z);
    }

    public static Double3 operator *(Double3 a, double s)
    {
        return new Double3(a.X * s, a.Y * s, a.Z * s);
    }

    public static Double3 operator *(double s, Double3 a)
    {
        return a * s;
    }

    public static Double3 operator /(Double3 a, double s)
    {
        return new Double3(a.X / s, a.Y / s, a.Z / s);
    }

    public static double Dot(Double3 a, Double3 b)
    {
        return a.X * b.X + a.Y * b.Y + a.Z * b.Z;
    }

    public static Double3 Cross(Double3 a, Double3 b)
    {
        return new Double3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
    }

    /// <summary>The same direction with length 1. A zero vector stays zero.</summary>
    public Double3 Normalized()
    {
        var length = Length;
        return length > 0 ? this / length : Zero;
    }

    public Vector3 ToVector3()
    {
        return new Vector3((float)X, (float)Y, (float)Z);
    }
}

/// <summary>A point in a face's own plane.</summary>
public readonly record struct Double2(double X, double Y)
{
    public double Length => Math.Sqrt(X * X + Y * Y);

    public static Double2 operator +(Double2 a, Double2 b)
    {
        return new Double2(a.X + b.X, a.Y + b.Y);
    }

    public static Double2 operator -(Double2 a, Double2 b)
    {
        return new Double2(a.X - b.X, a.Y - b.Y);
    }

    public static Double2 operator *(Double2 a, double s)
    {
        return new Double2(a.X * s, a.Y * s);
    }

    public static double Dot(Double2 a, Double2 b)
    {
        return a.X * b.X + a.Y * b.Y;
    }

    /// <summary>Positive when <paramref name="b" /> is counter-clockwise from <paramref name="a" />.</summary>
    public static double Cross(Double2 a, Double2 b)
    {
        return a.X * b.Y - a.Y * b.X;
    }

    /// <summary>Twice the signed area of a triangle: positive when a, b, c run counter-clockwise.</summary>
    public static double Turn(Double2 a, Double2 b, Double2 c)
    {
        return Cross(b - a, c - a);
    }
}

/// <summary>
///     A plane: every point p with <c>Dot(Normal, p) = Distance</c>. The <i>front</i> is the side the normal
///     points to.
/// </summary>
public readonly record struct SolidPlane(Double3 Normal, double Distance)
{
    public static SolidPlane FromPointNormal(Double3 point, Double3 normal)
    {
        var unit = normal.Normalized();
        return new SolidPlane(unit, Double3.Dot(unit, point));
    }

    /// <summary>Distance from the plane in metres: positive in front, negative behind.</summary>
    public double DistanceTo(Double3 point)
    {
        return Double3.Dot(Normal, point) - Distance;
    }

    public SolidPlane Flipped()
    {
        return new SolidPlane(-Normal, -Distance);
    }
}
