//
// Block.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Machines.Air;

/// <summary>A block as something that is in the way: what is inside of it, and where a line meets it.</summary>
internal sealed class Block
{
    private readonly List<(Double3[] Corners, SolidPlane Plane, Double3 Area, int Drop)> _faces = [];

    /// <param name="faces">The corners of each face, in the world.</param>
    public Block(IEnumerable<Double3[]> faces)
    {
        var (min, max) = (new Double3(double.MaxValue, double.MaxValue, double.MaxValue), new Double3(double.MinValue, double.MinValue, double.MinValue));
        foreach (var corners in faces)
        {
            var area = PolygonMath.AreaVector(corners);
            _faces.Add((corners, SolidPlane.FromPointNormal(PolygonMath.Center(corners), area), area, DropOf(area)));
            foreach (var corner in corners)
            {
                min = new Double3(Math.Min(min.X, corner.X), Math.Min(min.Y, corner.Y), Math.Min(min.Z, corner.Z));
                max = new Double3(Math.Max(max.X, corner.X), Math.Max(max.Y, corner.Y), Math.Max(max.Z, corner.Z));
            }
        }

        (Min, Max) = (min, max);
        IsConvex = _faces.TrueForAll(face => _faces.TrueForAll(other => other.Corners.All(corner => face.Plane.DistanceTo(corner) < Solid.Tolerance)));
    }

    public Double3 Min { get; }

    public Double3 Max { get; }

    public bool IsConvex { get; }

    /// <summary>How large it looks from a direction, in square metres.</summary>
    public double AreaFrom(Double3 direction)
    {
        return _faces.Sum(face => Math.Abs(Double3.Dot(face.Area, direction))) / 2;
    }

    public bool Contains(Double3 point)
    {
        if (point.X < Min.X || point.Y < Min.Y || point.Z < Min.Z || point.X > Max.X || point.Y > Max.Y || point.Z > Max.Z)
        {
            return false;
        }

        if (!IsConvex)
        {
            // No edge of a block lies along this one.
            return Meet(point, new Double3(0.5377, 0.6841, 0.4927)).Count % 2 == 1;
        }

        foreach (var face in _faces)
        {
            if (face.Plane.DistanceTo(point) > 0)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>How far away its surface is in a direction and where it looks there, or null when it is not there.</summary>
    public (double Far, Double3 Normal)? DistanceTo(Double3 from, Double3 direction)
    {
        if (!IsNear(from, direction))
        {
            return null;
        }

        if (!IsConvex)
        {
            return Meet(from, direction) is { Count: > 0 } all ? all.MinBy(one => one.Far) : null;
        }

        var (enters, leaves, front, back) = (0.0, double.MaxValue, Double3.Zero, Double3.Zero);
        foreach (var face in _faces)
        {
            var (away, falls) = (face.Plane.DistanceTo(from), Double3.Dot(face.Plane.Normal, direction));
            if (Math.Abs(falls) < 1e-12)
            {
                if (away > 0)
                {
                    return null;
                }
            }
            else if (falls < 0)
            {
                (enters, front) = -away / falls > enters ? (-away / falls, face.Plane.Normal) : (enters, front);
            }
            else
            {
                (leaves, back) = -away / falls < leaves ? (-away / falls, face.Plane.Normal) : (leaves, back);
            }
        }

        return enters > leaves ? null : enters > 0 ? (enters, front) : (leaves, back);
    }

    private bool IsNear(Double3 from, Double3 direction)
    {
        var (enters, leaves) = (0.0, double.MaxValue);
        for (var i = 0; i < 3; i++)
        {
            var (at, along) = (from[i], direction[i]);
            if (Math.Abs(along) < 1e-12)
            {
                if (at < Min[i] || at > Max[i])
                {
                    return false;
                }

                continue;
            }

            var (one, other) = ((Min[i] - at) / along, (Max[i] - at) / along);
            (enters, leaves) = (Math.Max(enters, Math.Min(one, other)), Math.Min(leaves, Math.Max(one, other)));
        }

        return enters <= leaves;
    }

    private List<(double Far, Double3 Normal)> Meet(Double3 from, Double3 direction)
    {
        var all = new List<(double, Double3)>();
        foreach (var (corners, plane, _, drop) in _faces)
        {
            var falls = Double3.Dot(plane.Normal, direction);
            if (Math.Abs(falls) < 1e-12)
            {
                continue;
            }

            var far = -plane.DistanceTo(from) / falls;
            if (far > 0 && IsIn(corners, from + direction * far, drop))
            {
                all.Add((far, plane.Normal));
            }
        }

        return all;
    }

    /// <summary>The axis that a face looks to most.</summary>
    public static int DropOf(Double3 area)
    {
        var (x, y, z) = (Math.Abs(area.X), Math.Abs(area.Y), Math.Abs(area.Z));
        return x >= y && x >= z ? 0 : y >= z ? 1 : 2;
    }

    /// <summary>Whether a point is inside of an outline, both seen along an axis.</summary>
    public static bool IsIn(Double3[] corners, Double3 point, int drop)
    {
        var (a, b) = ((drop + 1) % 3, (drop + 2) % 3);
        var (x, y, isIn) = (point[a], point[b], false);
        for (int i = 0, j = corners.Length - 1; i < corners.Length; j = i++)
        {
            var (one, other) = (corners[i], corners[j]);
            if (one[b] > y != other[b] > y && x < (other[a] - one[a]) * (y - one[b]) / (other[b] - one[b]) + one[a])
            {
                isIn = !isIn;
            }
        }

        return isIn;
    }
}
