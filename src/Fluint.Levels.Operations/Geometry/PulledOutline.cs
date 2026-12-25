//
// PulledOutline.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Operations.Geometry;

/// <summary>A flat outline that somebody drew, pulled along a straight line. It can be a new solid, or what is taken out of one.</summary>
/// <remarks>
///     It is only made of outlines that enclose something. Corners that say nothing, because they lie on a straight line or on the
///     one before, are left out.
/// </remarks>
internal sealed class PulledOutline
{
    private const int MostPoints = 1000;

    // A place that is typed or calculated by hand may be out by this much.
    private const double Unevenness = 1e-3;

    private readonly Double3 _by;
    private readonly Double3[] _corners;

    // Has length 1 and points to the side it is pulled to. The corners are counter-clockwise seen from there.
    private readonly Double3 _normal;

    private PulledOutline(Double3[] corners, Double3 by, Double3 normal)
    {
        (_corners, _by, _normal) = (corners, by, normal);
    }

    /// <param name="points">The corners, in either direction.</param>
    /// <param name="by">How far and where to it is pulled.</param>
    /// <param name="count">When it is given, the points are a rectangle, and the outline is the even shape with this many corners that fills it.</param>
    /// <exception cref="LevelEditException">This encloses nothing.</exception>
    public static PulledOutline Of(IReadOnlyList<Vector3> points, Vector3 by, int? count = null)
    {
        if (!IsPlace(by))
        {
            throw new LevelEditException("out_of_range", "\"by\" is not a direction.", "Use metres as [x, y, z].");
        }

        var (corners, normal) = Flat(points, count);
        var along = Double3.Dot(normal, by);
        if (Math.Abs(along) < 0.001)
        {
            throw new LevelEditException("invalid_size", "The outline is not pulled out of its own plane, so there is no volume.",
                "Use at least 0.001 m in \"by\", at an angle to the outline. For one that lies on the ground that is [0, height, 0].");
        }

        return along > 0 ? new PulledOutline(corners, by, normal) : new PulledOutline([.. corners.Reverse()], by, -normal);
    }

    /// <summary>The corners of an outline that encloses something, without needless ones, and the side they are counter-clockwise from.</summary>
    /// <param name="points">The corners, in either direction.</param>
    /// <param name="count">When it is given, the points are a rectangle, and these are the corners of the even shape that fills it.</param>
    /// <exception cref="LevelEditException">This encloses nothing.</exception>
    public static (Double3[] Corners, Double3 Normal) Flat(IReadOnlyList<Vector3> points, int? count = null)
    {
        if (points.Count > MostPoints)
        {
            throw new LevelEditException("too_many", $"The outline has {points.Count} points.", $"Use at most {MostPoints}.");
        }

        if (!points.All(IsPlace))
        {
            throw new LevelEditException("out_of_range", "A point of the outline is not a place.", "Use metres as [x, y, z].");
        }

        // An even shape has no corner that says nothing. With many of them they are only nearly on a straight line.
        var corners = count is { } wanted ? Even(points, wanted) : WithoutNeedless(points.Select(point => (Double3)point));
        var normal = corners.Length < 3 ? Double3.Zero : NormalOf(corners);
        if (normal == Double3.Zero)
        {
            throw new LevelEditException("no_area", "The outline encloses nothing: all of its points are on one line.", "Give at least three corners that are not on one line.");
        }

        var plane = SolidPlane.FromPointNormal(PolygonMath.Center(corners), normal);
        if (corners.Max(corner => Math.Abs(plane.DistanceTo(corner))) > Unevenness)
        {
            throw new LevelEditException("not_flat", "The points of the outline are not in one plane.", "Give points that all lie on the same flat surface.");
        }

        if (CrossesItself(PolygonMath.Flatten(corners, normal)))
        {
            throw new LevelEditException("crosses_itself", "The outline crosses or touches itself.", "Go around the area once, without crossing a line that is there already.");
        }

        return (corners, normal);
    }

    public static bool IsPlace(Vector3 point)
    {
        return float.IsFinite(point.X) && float.IsFinite(point.Y) && float.IsFinite(point.Z);
    }

    public Solid ToSolid(string material)
    {
        return SolidShapes.Between(_corners, Far(), material);
    }

    public LevelBounds Bounds()
    {
        return LevelBounds.Around(_corners.Concat(Far()).Select(corner => corner.ToVector3()))!.Value;
    }

    /// <summary>The same as convex parts, each given by its sides, facing out. They touch each other with whole sides.</summary>
    public List<IReadOnlyList<SolidPlane>> ToConvexParts(ISolidTriangulator triangulator)
    {
        SolidPlane[] ends = [SolidPlane.FromPointNormal(_corners[0], -_normal), SolidPlane.FromPointNormal(_corners[0] + _by, _normal)];
        return ConvexParts(PolygonMath.Flatten(_corners, _normal), triangulator).ConvertAll(IReadOnlyList<SolidPlane> (part) =>
        [
            .. FaceRegions.EdgesOf(part).Select(edge => SolidPlane.FromPointNormal(_corners[edge.From], Double3.Cross(_corners[edge.To] - _corners[edge.From], _by))),
            .. ends
        ]);
    }

    private Double3[] Far()
    {
        return Array.ConvertAll(_corners, corner => corner + _by);
    }

    private static Double3[] Even(IReadOnlyList<Vector3> points, int count)
    {
        OperationHelpers.CheckRange("corners", count, 1, EvenOutline.Most);
        Double3[] rectangle = [.. points.Select(point => (Double3)point)];
        return rectangle.Length == EvenOutline.Rectangle && (rectangle[0] + rectangle[2] - rectangle[1] - rectangle[3]).Length < Unevenness
            ? EvenOutline.In(rectangle, count)
            : throw new LevelEditException("not_a_rectangle", "With corners, the points have to be a rectangle.",
                "Give its four corners in order. The first two are the side that a side of the shape lies on.");
    }

    /// <summary>Leaves out corners that are the same as the one before, or on a straight line between their neighbours.</summary>
    public static Double3[] WithoutNeedless(IEnumerable<Double3> points)
    {
        var corners = points.ToList();
        for (var i = 0; i < corners.Count && corners.Count >= 3;)
        {
            var (before, here, after) = (corners[(i + corners.Count - 1) % corners.Count], corners[i], corners[(i + 1) % corners.Count]);
            var (into, on) = (here - before, after - here);
            var line = (after - before).Normalized();
            // Between the other two, and not the tip of a line that goes there and back.
            if (into.Length < Solid.Tolerance || (Double3.Dot(into, on) > 0 && Double3.Cross(line, into).Length < Solid.Tolerance / 4))
            {
                corners.RemoveAt(i);
                i = Math.Max(i - 1, 0);
            }
            else
            {
                i++;
            }
        }

        return [.. corners];
    }

    private static Double3 NormalOf(Double3[] corners)
    {
        // The area of one that crosses itself can be nothing although the points span a plane. Then any three of them say which.
        var area = PolygonMath.AreaVector(corners);
        if (area.Length < 1e-6)
        {
            area = corners.SelectMany(b => corners, (b, c) => Double3.Cross(b - corners[0], c - corners[0])).MaxBy(cross => cross.LengthSquared);
        }

        return area.Length < 1e-6 ? Double3.Zero : area.Normalized();
    }

    private static bool CrossesItself(Double2[] corners)
    {
        for (var i = 0; i < corners.Length; i++)
        {
            var (a, b) = (corners[i], corners[(i + 1) % corners.Length]);
            for (var j = i + 1; j < corners.Length; j++)
            {
                var (c, d) = (corners[j], corners[(j + 1) % corners.Length]);
                var (isNext, isBefore) = (j == i + 1, (j + 1) % corners.Length == i);
                // Neighbours share a corner. They only touch elsewhere when one goes back over the other.
                if (isNext || isBefore
                        ? (isNext && (IsOn(a, c, d) || IsOn(d, a, b))) || (isBefore && (IsOn(b, c, d) || IsOn(c, a, b)))
                        : (Double2.Turn(a, b, c) > 0 != Double2.Turn(a, b, d) > 0 && Double2.Turn(c, d, a) > 0 != Double2.Turn(c, d, b) > 0)
                          || IsOn(a, c, d) || IsOn(b, c, d) || IsOn(c, a, b) || IsOn(d, a, b))
                {
                    return true;
                }
            }
        }

        return false;

        static bool IsOn(Double2 point, Double2 from, Double2 to)
        {
            var (line, offset) = (to - from, point - from);
            var square = line.X * line.X + line.Y * line.Y;
            var at = Math.Clamp((offset.X * line.X + offset.Y * line.Y) / square, 0, 1);
            var (x, y) = (offset.X - line.X * at, offset.Y - line.Y * at);
            return x * x + y * y < Solid.Tolerance * Solid.Tolerance;
        }
    }

    /// <summary>Cuts a polygon into triangles, and takes out every cut that is not needed to keep the parts convex (Hertel and Mehlhorn).</summary>
    private static List<List<int>> ConvexParts(Double2[] corners, ISolidTriangulator triangulator)
    {
        var parts = triangulator.Triangulate(corners).Chunk(3)
            .Where(triangle => Double2.Turn(corners[triangle[0]], corners[triangle[1]], corners[triangle[2]]) > 0)
            .Select(triangle => triangle.ToList()).ToList();
        for (var i = 0; i < parts.Count; i++)
        {
            for (var j = i + 1; j < parts.Count; j++)
            {
                if (Joined(parts[i], parts[j]) is { } both)
                {
                    parts[i] = both;
                    parts.RemoveAt(j);
                    j = i; // Others may fit to it now.
                }
            }
        }

        return parts;

        List<int>? Joined(List<int> one, List<int> other)
        {
            for (var i = 0; i < one.Count; i++)
            {
                var at = other.IndexOf(one[(i + 1) % one.Count]);
                if (at < 0 || other[(at + 1) % other.Count] != one[i])
                {
                    continue;
                }

                // Around the first part from the end of the shared side to its beginning, then around the second one.
                List<int> both =
                [
                    .. Enumerable.Range(1, one.Count).Select(k => one[(i + k) % one.Count]),
                    .. Enumerable.Range(2, other.Count - 2).Select(k => other[(at + k) % other.Count])
                ];
                return IsConvexAt(both, one[i]) && IsConvexAt(both, one[(i + 1) % one.Count]) ? both : null;
            }

            return null;
        }

        bool IsConvexAt(List<int> part, int corner)
        {
            var at = part.IndexOf(corner);
            var (a, b, c) = (corners[part[(at + part.Count - 1) % part.Count]], corners[corner], corners[part[(at + 1) % part.Count]]);
            var (into, on) = (b - a, c - b);
            // Not straight either: a side has to touch one other part or none.
            return Double2.Cross(into, on) > 1e-6 * Math.Sqrt((into.X * into.X + into.Y * into.Y) * (on.X * on.X + on.Y * on.Y));
        }
    }
}
