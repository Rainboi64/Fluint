//
// EvenOutline.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;

namespace Fluint.Layer.Levels.Geometry;

/// <summary>
///     The even shape with a number of corners that fills a rectangle: a triangle, a square, a hexagon. It is stretched, so it touches all
///     four sides, and one of its own sides lies on the first side of the rectangle.
/// </summary>
/// <remarks>
///     One and two corners are shapes as well, because their sides are round: a circle, and a lens with a tip at the left and at the right.
///     Round sides are many short lines.
/// </remarks>
public static class EvenOutline
{
    /// <summary>The number of corners a rectangle has. The outline is the rectangle itself then.</summary>
    public const int Rectangle = 4;

    public const int Most = 128;

    // Both can be divided by four, so that a round side has a point where it touches the rectangle.
    private const int LinesOfCircle = 64, LinesOfLens = 48;

    /// <summary>The points from (0, 0) to (1, 1), counter-clockwise, beginning at the left end of the side at the bottom.</summary>
    /// <param name="corners">1 to <see cref="Most" />.</param>
    public static Double2[] Of(int corners)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(corners, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(corners, Most);
        Double2[] points =
        [
            .. corners switch
            {
                1 => Enumerable.Range(0, LinesOfCircle).Select(i => Around(2 * Math.PI * i / LinesOfCircle)),
                2 => Enumerable.Range(0, LinesOfLens).Select(i => OnLens(4.0 * i / LinesOfLens)),
                _ => Enumerable.Range(0, corners).Select(i => Around(-Math.PI / 2 + (2 * i - 1) * Math.PI / corners))
            }
        ];
        var (left, right) = (points.Min(point => point.X), points.Max(point => point.X));
        var (bottom, top) = (points.Min(point => point.Y), points.Max(point => point.Y));
        // Rounded, so that what touches the rectangle does so exactly.
        return Array.ConvertAll(points, point => new Double2(Math.Round((point.X - left) / (right - left), 12), Math.Round((point.Y - bottom) / (top - bottom), 12)));

        static Double2 Around(double angle)
        {
            var (sin, cos) = Math.SinCos(angle);
            return new Double2(cos, sin);
        }

        // From the left tip along the lower side, which takes 2, and back along the upper one.
        static Double2 OnLens(double way)
        {
            var x = way <= 2 ? way - 1 : 3 - way;
            return new Double2(x, way <= 2 ? x * x - 1 : 1 - x * x);
        }
    }

    /// <summary>The outline in a rectangle anywhere in space.</summary>
    /// <param name="rectangle">Its four corners in order. Also one that is not square at the corners, as long as opposite sides are parallel.</param>
    /// <param name="corners">1 to <see cref="Most" />.</param>
    public static Double3[] In(IReadOnlyList<Double3> rectangle, int corners)
    {
        ArgumentNullException.ThrowIfNull(rectangle);
        if (rectangle.Count != Rectangle)
        {
            throw new ArgumentException($"A rectangle has four corners and not {rectangle.Count}.", nameof(rectangle));
        }

        if (corners == Rectangle)
        {
            return [.. rectangle];
        }

        var (from, across, up) = (rectangle[0], rectangle[1] - rectangle[0], rectangle[3] - rectangle[0]);
        return Array.ConvertAll(Of(corners), point => from + across * point.X + up * point.Y);
    }
}
