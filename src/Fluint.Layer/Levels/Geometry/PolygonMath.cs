//
// PolygonMath.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;

namespace Fluint.Layer.Levels.Geometry;

/// <summary>Questions about one polygon, given as its corners in order.</summary>
/// <remarks>
///     Only questions with one right answer, such as the area. How to cut a polygon into triangles has many, so that
///     is a service: <see cref="ISolidTriangulator" />.
/// </remarks>
public static class PolygonMath
{
    /// <summary>
    ///     A vector along the polygon's normal whose length is its area. Works for concave and slightly uneven
    ///     polygons, where three arbitrary corners could give a wrong normal. (<i>Newell's method</i>.)
    /// </summary>
    public static Double3 AreaVector(ReadOnlySpan<Double3> corners)
    {
        var sum = Double3.Zero;
        for (var i = 1; i < corners.Length - 1; i++)
        {
            // Relative to the first corner, so that being far from the world's origin costs no precision.
            sum += Double3.Cross(corners[i] - corners[0], corners[i + 1] - corners[0]);
        }

        return sum / 2;
    }

    /// <summary>The average of the corners.</summary>
    public static Double3 Center(ReadOnlySpan<Double3> corners)
    {
        var sum = Double3.Zero;
        foreach (var corner in corners)
        {
            sum += corner;
        }

        return corners.Length == 0 ? sum : sum / corners.Length;
    }

    /// <summary>How far the corner furthest from the polygon's average plane is away from it.</summary>
    public static double Unevenness(ReadOnlySpan<Double3> corners)
    {
        var plane = SolidPlane.FromPointNormal(Center(corners), AreaVector(corners));
        var worst = 0.0;
        foreach (var corner in corners)
        {
            worst = Math.Max(worst, Math.Abs(plane.DistanceTo(corner)));
        }

        return worst;
    }

    /// <summary>
    ///     Two directions in the plane with this normal, at right angles. Seen from the side the normal points to,
    ///     <c>V</c> is counter-clockwise from <c>U</c>, so counter-clockwise polygons stay counter-clockwise.
    /// </summary>
    public static (Double3 U, Double3 V) PlaneAxes(Double3 normal)
    {
        var (x, y, z) = (Math.Abs(normal.X), Math.Abs(normal.Y), Math.Abs(normal.Z));
        var helper = x <= y && x <= z ? new Double3(1, 0, 0) : y <= z ? new Double3(0, 1, 0) : new Double3(0, 0, 1);
        var u = Double3.Cross(helper, normal).Normalized();
        return (u, Double3.Cross(normal, u));
    }

    /// <summary>The corners as points in the polygon's plane.</summary>
    public static Double2[] Flatten(ReadOnlySpan<Double3> corners, Double3 normal)
    {
        var (u, v) = PlaneAxes(normal);
        var points = new Double2[corners.Length];
        for (var i = 0; i < corners.Length; i++)
        {
            // Relative to the first corner, for precision far from the origin.
            var offset = corners[i] - corners[0];
            points[i] = new Double2(Double3.Dot(offset, u), Double3.Dot(offset, v));
        }

        return points;
    }

    /// <summary>The area; positive when the corners run counter-clockwise.</summary>
    public static double SignedArea(ReadOnlySpan<Double2> polygon)
    {
        var sum = 0.0;
        for (var i = 1; i < polygon.Length - 1; i++)
        {
            sum += Double2.Turn(polygon[0], polygon[i], polygon[i + 1]);
        }

        return sum / 2;
    }

    /// <summary>
    ///     Whether the point is inside. Counts how often a ray to the right crosses the outline: an odd number
    ///     means inside. Points exactly on the outline may give either answer.
    /// </summary>
    public static bool Contains(ReadOnlySpan<Double2> polygon, Double2 point)
    {
        var inside = false;
        for (int i = 0, j = polygon.Length - 1; i < polygon.Length; j = i++)
        {
            var (a, b) = (polygon[i], polygon[j]);
            if (a.Y > point.Y != b.Y > point.Y
                && point.X < (b.X - a.X) * (point.Y - a.Y) / (b.Y - a.Y) + a.X)
            {
                inside = !inside;
            }
        }

        return inside;
    }

    /// <summary>Whether a counter-clockwise polygon never turns right. Corners on a straight line are allowed.</summary>
    public static bool IsConvex(ReadOnlySpan<Double2> polygon)
    {
        var turned = 0.0;
        for (var i = 0; i < polygon.Length; i++)
        {
            var before = polygon[(i + polygon.Length - 1) % polygon.Length];
            var here = polygon[i];
            var after = polygon[(i + 1) % polygon.Length];
            var (incoming, outgoing) = (here - before, after - here);
            var turn = Double2.Cross(incoming, outgoing);
            var lengths = Math.Sqrt((incoming.X * incoming.X + incoming.Y * incoming.Y)
                                    * (outgoing.X * outgoing.X + outgoing.Y * outgoing.Y));
            if (turn < -1e-7 * lengths - 1e-12)
            {
                return false;
            }

            turned += Math.Atan2(turn, incoming.X * outgoing.X + incoming.Y * outgoing.Y);
        }

        // A star that winds twice also only turns left; one full turn rules it out.
        return Math.Abs(turned - 2 * Math.PI) < 1e-3;
    }
}
