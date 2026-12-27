//
// RoundEdges.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Levels.Queries;

/// <summary>Looks at the outlines and holes of flat faces, because that is where the round things in a level end.</summary>
public sealed class RoundEdges : IRoundEdges
{
    private const int FewestSides = 8;

    // An arc that is shorter than this is a rounded corner and not the end of a rod, and a sharper corner is no arc.
    private const double LeastBend = 100 * Math.PI / 180, MostTurn = 46 * Math.PI / 180;

    public IReadOnlyList<RoundEdge> Of(Solid solid, Pose pose)
    {
        var found = new List<RoundEdge>();
        foreach (var face in solid.Faces.Where(face => face.Vertices.Length >= FewestSides))
        {
            var normal = solid.Normal(face);
            foreach (var loop in solid.Loops(face).Where(loop => loop.Length >= FewestSides))
            {
                foreach (var (center, radius, isHole, isWhole) in ArcsOf(loop.Select(id => (Double3)solid.Position(id)).ToArray(), normal))
                {
                    found.Add(new RoundEdge(pose.ToWorld(center), pose.DirectionToWorld(normal).Normalized(), radius, isHole, isWhole));
                }
            }
        }

        return [.. found.OrderByDescending(edge => edge.Radius)];
    }

    // The parts of an outline that bend evenly: sides of the same length with the same angle between them.
    private static IEnumerable<(Double3 Center, double Radius, bool IsHole, bool IsWhole)> ArcsOf(Double3[] corners, Double3 normal)
    {
        var count = corners.Length;
        var sides = corners.Select((corner, i) => corners[(i + 1) % count] - corner).ToArray();
        var lengths = sides.Select(side => side.Length).ToArray();
        var turns = sides.Select((side, i) => Math.Atan2(Double3.Dot(Double3.Cross(side, sides[(i + 1) % count]), normal), Double3.Dot(side, sides[(i + 1) % count]))).ToArray();
        var isSame = Enumerable.Range(0, count).Select(i => IsLike(i, (i + 1) % count)).ToArray();

        // Begin where something ends, so that no arc is cut in two at the first corner.
        var start = Array.IndexOf(isSame, false);
        if (start < 0)
        {
            var center = PolygonMath.Center(corners);
            var radius = corners.Average(corner => (corner - center).Length);
            if (corners.All(corner => IsOn(corner, center, radius)))
            {
                yield return (center, radius, turns[0] < 0, true);
            }

            yield break;
        }

        for (var i = 1; i <= count;)
        {
            var length = 1;
            while (i + length <= count && isSame[(start + i + length - 1) % count])
            {
                length++;
            }

            // So many sides, and one more corner than sides.
            var own = Enumerable.Range(start + i, length + 1).Select(at => corners[at % count]).ToArray();
            var bend = Enumerable.Range(start + i, length - 1).Sum(at => turns[at % count]);
            if (length >= FewestSides / 2 && Math.Abs(bend) > LeastBend && CircleThrough(own, normal) is var (center, radius) && own.All(corner => IsOn(corner, center, radius)))
            {
                yield return (center, radius, bend < 0, false);
            }

            i += length;
        }

        bool IsLike(int one, int next)
        {
            // The angle between the two, and the ones before and after, which belong to other arcs at the ends.
            var turn = turns[one];
            return Math.Abs(turn) is > 1e-4 and < MostTurn && lengths[next] < lengths[one] * 1.2 && lengths[next] > lengths[one] / 1.2
                   && (IsNear(turn, turns[next]) || IsNear(turn, turns[(one + count - 1) % count]));
        }

        static bool IsNear(double a, double b)
        {
            return Math.Abs(a - b) < Math.Abs(a) * 0.2;
        }

        static bool IsOn(Double3 corner, Double3 center, double radius)
        {
            // Places are often written down with four digits.
            return radius > Solid.Tolerance && Math.Abs((corner - center).Length - radius) < Math.Max(radius * 2e-3, 1.5e-4);
        }
    }

    // The circle that fits the corners best.
    private static (Double3 Center, double Radius) CircleThrough(Double3[] corners, Double3 normal)
    {
        var (u, v) = PolygonMath.PlaneAxes(normal);
        var middle = corners.Aggregate((sum, corner) => sum + corner) / corners.Length;
        double xx = 0, xy = 0, yy = 0, xr = 0, yr = 0, r = 0;
        foreach (var corner in corners)
        {
            var (x, y) = (Double3.Dot(corner - middle, u), Double3.Dot(corner - middle, v));
            var square = x * x + y * y;
            (xx, xy, yy, xr, yr, r) = (xx + x * x, xy + x * y, yy + y * y, xr + x * square, yr + y * square, r + square);
        }

        var determinant = 2 * (xx * yy - xy * xy);
        var (a, b) = ((xr * yy - yr * xy) / determinant, (yr * xx - xr * xy) / determinant);
        return (middle + u * a + v * b, Math.Sqrt(r / corners.Length + a * a + b * b));
    }
}
