//
// RoundedCorner.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Levels.Operations.Geometry;

/// <summary>
///     A piece of a circle between two points, seen from the point where its tangents meet. Every such piece is
///     <c>tip + a (from - tip) + b (to - tip)</c>, and a and b only depend on how far it turns. That is also true for its picture in a plane
///     that leans, which is why the same numbers fit at both ends of an edge, however the ends are cut off.
/// </summary>
internal readonly struct RoundProfile
{
    private readonly double _turn;

    /// <param name="turn">How far it turns, in radians, from 0 to nearly half a turn.</param>
    public RoundProfile(double turn)
    {
        _turn = turn;
    }

    /// <param name="part">0 at the first point, 1 at the second.</param>
    public (double A, double B) At(double part)
    {
        if (part is 0 or 1)
        {
            return (1 - part, part);
        }

        if (_turn < 1e-3)
        {
            return ((1 - part) * (1 - part), part * part); // As good as a parabola.
        }

        // With tangents of length 1 along x, the circle has the radius r and begins at (0, 0) looking to the tip at (1, 0).
        var radius = 1 / Math.Tan(_turn / 2);
        var (sin, cos) = Math.SinCos(_turn * part);
        var (x, y) = (radius * sin, radius * (1 - cos));
        var b = y / Math.Sin(_turn);
        return (1 - x + b * Math.Cos(_turn), b);
    }

    public Double3 Point(Double3 tip, Double3 from, Double3 to, double part)
    {
        var (a, b) = At(part);
        return tip + a * (from - tip) + b * (to - tip);
    }
}

/// <summary>Closes the hole that rounded edges leave where they meet.</summary>
/// <remarks>
///     <para>
///         With three or more round edges around it, the hole has that many round sides. The surface in it is made of one four-sided field for each
///         corner of the hole; they meet in the middle. A field is filled from its four sides (<i>a Coons patch</i>), but as directions from the
///         middle of a ball and not as places. When the edges belong to a corner that a ball fits into, that is exactly the ball, and
///         otherwise something close to one.
///     </para>
///     <para>
///         Where one outer edge meets two inner ones, as at the foot of a pillar, or one inner edge two outer ones, no ball fits. The two of a kind go on as one
///         and turn around the third: a part of a ring (<i>torus</i>).
///     </para>
/// </remarks>
internal static class RoundedCorner
{
    /// <summary>Fills a hole between three or more arcs with the same number of steps.</summary>
    /// <param name="arcs">Their points in order around the hole, seen from outside counter-clockwise. Each begins where the one before ends.</param>
    /// <param name="positions">Where the points are.</param>
    /// <param name="add">Adds a point.</param>
    /// <returns>The new faces.</returns>
    public static List<int[]> Fill(IReadOnlyList<int[]> arcs, IReadOnlyList<Double3> positions, Func<Double3, int> add)
    {
        var (sides, steps) = (arcs.Count, arcs[0].Length - 1);
        var half = steps / 2;
        var isEven = steps % 2 == 0;
        var ball = Ball.Around(arcs, positions);
        var middles = arcs.Select(arc => isEven ? positions[arc[half]] : (positions[arc[half]] + positions[arc[half + 1]]) * 0.5).ToArray();
        middles = [.. middles.Select((middle, i) => isEven ? middle : ball.Between(positions[arcs[i][half]], positions[arcs[i][half + 1]], middle))];
        var center = ball.Middle(middles);
        var nodes = new Dictionary<(int Side, int A, int B), int>();
        var faces = new List<int[]>();
        for (var i = 0; i < sides; i++)
        {
            for (var a = 0; a < half; a++)
            {
                for (var b = 0; b < half; b++)
                {
                    faces.Add([Node(i, a + 1, b), Node(i, a, b), Node(i, a, b + 1), Node(i, a + 1, b + 1)]);
                }
            }

            // With an odd number of steps the fields do not touch. Between them are strips, and in the middle a face with a corner for each field.
            for (var b = 0; b < half && !isEven; b++)
            {
                var before = (i + sides - 1) % sides;
                faces.Add([Node(before, b, half), Node(i, half, b), Node(i, half, b + 1), Node(before, b + 1, half)]);
            }
        }

        if (!isEven)
        {
            faces.Add([.. Enumerable.Range(0, sides).Select(i => Node(i, half, half))]);
        }

        return faces;

        // The field i lies at the end of arc i. A counts back along it, and b along the next one.
        int Node(int i, int a, int b)
        {
            var next = (i + 1) % sides;
            if (a == 0)
            {
                return arcs[next][b];
            }

            if (b == 0)
            {
                return arcs[i][steps - a];
            }

            var key = !isEven ? (i, a, b) : a == half && b == half ? (-1, 0, 0) : a == half ? (i, half, b) : b == half ? (next, half, a) : (i, a, b);
            if (!nodes.TryGetValue(key, out var node))
            {
                nodes.Add(key, node = add(Place(i, next, a, b)));
            }

            return node;
        }

        Double3 Place(int i, int next, int a, int b)
        {
            var (s, t) = (2.0 * a / steps, 2.0 * b / steps);
            return ball.Fill(s, t, positions[arcs[i][steps - a]], positions[arcs[next][b]], positions[arcs[next][0]], middles[i], middles[next], center);
        }
    }

    /// <summary>Fills a hole with four sides, of which the first and the third go along the way and the others are given.</summary>
    /// <param name="rows">The points of each row from the first side to the third. All rows have the same number.</param>
    public static List<int[]> Ring(int[][] rows)
    {
        var faces = new List<int[]>();
        for (var i = 0; i < rows.Length - 1; i++)
        {
            for (var j = 0; j < rows[i].Length - 1; j++)
            {
                faces.Add([rows[i][j], rows[i][j + 1], rows[i + 1][j + 1], rows[i + 1][j]]);
            }
        }

        return faces;
    }

    /// <summary>The ball that comes closest to the sides of the hole, or none.</summary>
    private readonly record struct Ball(Double3 Center, bool IsThere)
    {
        public static Ball Around(IReadOnlyList<int[]> arcs, IReadOnlyList<Double3> positions)
        {
            // |p - c|² is the same for all points p: linear in c and one more number. Solved for the least error, relative to their middle.
            var points = arcs.SelectMany(arc => arc).Distinct().Select(id => positions[id]).ToArray();
            var origin = PolygonMath.Center(points);
            var size = points.Max(point => (point - origin).Length);
            if (points.Length < 4 || size < 1e-9)
            {
                return default;
            }

            var system = new double[4, 5];
            foreach (var point in points)
            {
                var p = (point - origin) / size;
                ReadOnlySpan<double> row = [2 * p.X, 2 * p.Y, 2 * p.Z, 1, p.LengthSquared];
                for (var i = 0; i < 4; i++)
                {
                    for (var j = 0; j < 5; j++)
                    {
                        system[i, j] += row[i] * row[j];
                    }
                }
            }

            if (!Solve(system, out var x))
            {
                return default;
            }

            var center = origin + new Double3(x[0], x[1], x[2]) * size;
            var (least, most) = (points.Min(point => (point - center).Length), points.Max(point => (point - center).Length));
            return least < 0.4 * most || most > 50 * size ? default : new Ball(center, true);
        }

        /// <summary>A place on the ball, or else the one given.</summary>
        public Double3 Between(Double3 a, Double3 b, Double3 otherwise)
        {
            if (!IsThere)
            {
                return otherwise;
            }

            var (one, two) = (a - Center, b - Center);
            return Center + (one.Normalized() + two.Normalized()).Normalized() * ((one.Length + two.Length) / 2);
        }

        public Double3 Middle(IReadOnlyList<Double3> points)
        {
            if (!IsThere)
            {
                return PolygonMath.Center([.. points]);
            }

            var (sum, far) = (Double3.Zero, 0.0);
            foreach (var point in points)
            {
                sum += (point - Center).Normalized();
                far += (point - Center).Length / points.Count;
            }

            return Center + sum.Normalized() * far;
        }

        /// <summary>A place in a field with four sides: s goes from the corner to the middle of one arc, t to that of the other.</summary>
        public Double3 Fill(double s, double t, Double3 onFirst, Double3 onSecond, Double3 corner, Double3 firstMiddle, Double3 secondMiddle, Double3 center)
        {
            if (!IsThere)
            {
                var (opposite, beside) = (secondMiddle + (center - secondMiddle) * s, firstMiddle + (center - firstMiddle) * t);
                return onFirst * (1 - t) + opposite * t + onSecond * (1 - s) + beside * s
                       - (corner * ((1 - s) * (1 - t)) + firstMiddle * (s * (1 - t)) + secondMiddle * ((1 - s) * t) + center * (s * t));
            }

            var (a, b, c, m, n, z) = (Seen(onFirst), Seen(onSecond), Seen(corner), Seen(firstMiddle), Seen(secondMiddle), Seen(center));
            var (over, along) = (Turned(n, z, s), Turned(m, z, t));
            var way = a.Way * (1 - t) + over.Way * t + b.Way * (1 - s) + along.Way * s
                      - (c.Way * ((1 - s) * (1 - t)) + m.Way * (s * (1 - t)) + n.Way * ((1 - s) * t) + z.Way * (s * t));
            var far = a.Far * (1 - t) + over.Far * t + b.Far * (1 - s) + along.Far * s
                      - (c.Far * ((1 - s) * (1 - t)) + m.Far * (s * (1 - t)) + n.Far * ((1 - s) * t) + z.Far * (s * t));
            return Center + way.Normalized() * far;
        }

        private (Double3 Way, double Far) Seen(Double3 point)
        {
            var way = point - Center;
            return (way.Normalized(), way.Length);
        }

        // Equal steps on the ball, not on the straight line through it.
        private static (Double3 Way, double Far) Turned((Double3 Way, double Far) from, (Double3 Way, double Far) to, double part)
        {
            var angle = Math.Acos(Math.Clamp(Double3.Dot(from.Way, to.Way), -1, 1));
            var way = angle < 1e-4 ? from.Way * (1 - part) + to.Way * part
                : (from.Way * Math.Sin(angle * (1 - part)) + to.Way * Math.Sin(angle * part)) / Math.Sin(angle);
            return (way.Normalized(), from.Far * (1 - part) + to.Far * part);
        }

        // Gauss, always with the largest number left. False when the points do not say where the ball is.
        private static bool Solve(double[,] m, out double[] x)
        {
            x = new double[4];
            for (var column = 0; column < 4; column++)
            {
                var best = column;
                for (var row = column + 1; row < 4; row++)
                {
                    best = Math.Abs(m[row, column]) > Math.Abs(m[best, column]) ? row : best;
                }

                if (Math.Abs(m[best, column]) < 1e-9)
                {
                    return false;
                }

                for (var j = 0; j < 5; j++)
                {
                    (m[column, j], m[best, j]) = (m[best, j], m[column, j]);
                }

                for (var row = 0; row < 4; row++)
                {
                    if (row != column)
                    {
                        var share = m[row, column] / m[column, column];
                        for (var j = column; j < 5; j++)
                        {
                            m[row, j] -= share * m[column, j];
                        }
                    }
                }
            }

            for (var i = 0; i < 4; i++)
            {
                x[i] = m[i, 4] / m[i, i];
            }

            return true;
        }
    }
}
