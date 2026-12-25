//
// RoundForm.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Bodies;

/// <summary>A block that is meant to be a cylinder, such as a wheel. What is inside of its rim does not matter.</summary>
/// <param name="Shape">As the block sees itself.</param>
/// <param name="HalfWidth">From its middle to each end, in metres.</param>
internal sealed record RoundForm(RoundShape Shape, double HalfWidth)
{
    // As many sides as something needs to be drawn round, see SolidShading.
    private static readonly double WidestSide = Math.Acos(SolidShading.Roundest);

    // How far a corner may be off the circle, as a part of its radius.
    private const double Exact = 1e-3;

    // A solid never changes. So it is looked at once.
    private static readonly ConditionalWeakTable<Solid, RoundForm?[]> Known = [];

    /// <summary>Null when it is not round.</summary>
    public static RoundForm? Of(Solid solid)
    {
        return Known.GetValue(solid, static one => [Find(one)])[0];
    }

    private static RoundForm? Find(Solid solid)
    {
        var corners = solid.Vertices.Select(vertex => (Double3)vertex.Position).ToList();
        var seen = new List<Double3>();
        foreach (var face in solid.Faces)
        {
            Double3 axis = solid.Normal(face);
            if (seen.Exists(known => Math.Abs(Double3.Dot(known, axis)) > 1 - 1e-6))
            {
                continue;
            }

            seen.Add(axis);
            if (Along(corners, axis.Normalized()) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private static RoundForm? Along(List<Double3> corners, Double3 axis)
    {
        var (low, high) = (corners.Min(corner => Double3.Dot(corner, axis)), corners.Max(corner => Double3.Dot(corner, axis)));
        var (u, v) = PolygonMath.PlaneAxes(axis);
        var flat = corners.ConvertAll(corner => (X: Double3.Dot(corner, u), Y: Double3.Dot(corner, v), At: Double3.Dot(corner, axis)));
        // The middle of the box around a circle with corners on it is not exactly its middle. That of three corners far from each other is.
        var first = flat.MaxBy(one => one.X);
        var second = flat.MaxBy(one => Square(one.X - first.X, one.Y - first.Y));
        var third = flat.MaxBy(one => Math.Abs((one.X - first.X) * (second.Y - first.Y) - (one.Y - first.Y) * (second.X - first.X)));
        if (Circle((first.X, first.Y), (second.X, second.Y), (third.X, third.Y)) is not var (x, y, radius) || radius * 2 * Math.PI < 1e-4)
        {
            return null;
        }

        var little = radius * Exact;
        var (lower, upper) = (new List<double>(), new List<double>());
        foreach (var one in flat)
        {
            var distance = Math.Sqrt(Square(one.X - x, one.Y - y));
            if (distance > radius + little)
            {
                return null;
            }

            if (distance < radius - little)
            {
                continue;
            }

            var angle = Math.Atan2(one.Y - y, one.X - x);
            if (one.At < low + little)
            {
                lower.Add(angle);
            }
            else if (one.At > high - little)
            {
                upper.Add(angle);
            }
        }

        return IsRound(lower) && IsRound(upper) ? new RoundForm(new RoundShape(u * x + v * y + axis * ((low + high) / 2), axis, radius), (high - low) / 2) : null;
    }

    private static bool IsRound(List<double> angles)
    {
        angles.Sort();
        for (var i = 0; i < angles.Count; i++)
        {
            var next = i + 1 < angles.Count ? angles[i + 1] : angles[0] + Math.Tau;
            if (next - angles[i] > WidestSide)
            {
                return false;
            }
        }

        return angles.Count > 0;
    }

    private static double Square(double x, double y)
    {
        return x * x + y * y;
    }

    private static (double X, double Y, double Radius)? Circle((double X, double Y) a, (double X, double Y) b, (double X, double Y) c)
    {
        var (bx, by, cx, cy) = (b.X - a.X, b.Y - a.Y, c.X - a.X, c.Y - a.Y);
        var twice = 2 * (bx * cy - by * cx);
        if (Math.Abs(twice) < 1e-12)
        {
            return null;
        }

        var (bb, cc) = (Square(bx, by), Square(cx, cy));
        var (x, y) = ((cy * bb - by * cc) / twice, (bx * cc - cx * bb) / twice);
        return (a.X + x, a.Y + y, Math.Sqrt(Square(x, y)));
    }

    /// <summary>The same where the block is in the level.</summary>
    public RoundForm At(Layer.Levels.Pose pose)
    {
        return new RoundForm(Shape with { Middle = pose.ToWorld(Shape.Middle), Axis = pose.DirectionToWorld(Shape.Axis).Normalized() }, HalfWidth);
    }

    /// <summary>Whether a point is on its rim, or nearly.</summary>
    public bool IsOnRim(Double3 point, double nearly)
    {
        var way = point - Shape.Middle;
        var along = Double3.Dot(way, Shape.Axis);
        return Math.Abs(along) <= HalfWidth + nearly && Math.Abs((way - Shape.Axis * along).Length - Shape.Radius) <= nearly;
    }
}
