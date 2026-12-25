//
// SpunProfile.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Levels.Operations.Geometry;

/// <summary>What a flat area passes while it turns around a line in its own plane: a vase, a ring, a bend.</summary>
/// <remarks>
///     <para>
///         The area is on one side of the line, so it never meets itself. Between two steps every line of it passes a flat
///         four-sided face, or a triangle when it ends on the axis. A corner on the axis stays where it is and is there once.
///     </para>
///     <para>
///         A line that is square to the axis stays in one plane all the way. That is one face, not one for each step: the top of a
///         table has one face, as that of a cylinder.
///     </para>
/// </remarks>
internal static class SpunProfile
{
    /// <summary>A step turns by at most this many degrees: a full circle with fewer than three encloses nothing.</summary>
    public const double WidestStep = 120;

    // Closer to the axis than this, in metres, is on it.
    private const double OnAxis = 5 * Solid.Tolerance;

    /// <param name="profile">What turns.</param>
    /// <param name="from">A point on the axis.</param>
    /// <param name="to">Another one. Seen from here, turning counter-clockwise is positive.</param>
    /// <param name="degrees">How far, -360 to 360.</param>
    /// <param name="steps">In how many.</param>
    /// <param name="material">For all faces.</param>
    public static Solid Of(Profile profile, Double3 from, Double3 to, double degrees, int steps, string material)
    {
        var axis = (to - from).Normalized();
        if ((to - from).Length < Solid.Tolerance)
        {
            throw new LevelEditException("no_axis", "The two points of the axis are the same.", "Give two different points.");
        }

        var points = profile.Loops.SelectMany(loop => loop).ToList();
        if (points.Append(from).Append(to).Any(point => Math.Abs(Double3.Dot(point - points[0], profile.Normal)) > 2e-3) || Math.Abs(Double3.Dot(axis, profile.Normal)) > 1e-3)
        {
            throw new LevelEditException("axis_not_in_plane", "The axis is not in the plane of the outline.", "Give an axis that lies flat beside the outline, or one of its lines.");
        }

        // How far each corner is from the axis, and to which side.
        var outwards = Double3.Cross(profile.Normal, axis).Normalized();
        var (nearest, furthest) = (points.Min(Distance), points.Max(Distance));
        if (nearest < -OnAxis && furthest > OnAxis)
        {
            throw new LevelEditException("crosses_axis", "The axis goes through the outline, so it would turn through itself.", "Put the axis beside the outline, or on one of its outer lines.");
        }

        outwards = furthest > OnAxis ? outwards : -outwards;
        // The way the area goes at the beginning. Its corners have to be counter-clockwise seen from there.
        var turned = Double3.Cross(axis, outwards) * Math.Sign(degrees);
        profile = Double3.Dot(profile.Normal, turned) > 0 ? profile : profile.Reversed();

        var isWhole = Math.Abs(degrees) > 360 - 1e-3;
        var rings = isWhole ? steps : steps + 1;
        var builder = new SolidBuilder { Material = material };
        var positions = new Dictionary<int, Double3>();
        var (first, last) = (new List<int[]>(), new List<int[]>());
        foreach (var loop in profile.Loops)
        {
            AddLoop(loop);
        }

        if (!isWhole)
        {
            builder.AddFace([.. FaceRegions.Join(first[0], first.Skip(1), positions, profile.Normal).AsEnumerable().Reverse()], material, profile.Mapping);
            builder.AddFace([.. FaceRegions.Join(last[0], last.Skip(1), positions, Turned(profile.Normal, steps))], material, profile.Mapping);
        }

        return builder.Build();

        double Distance(Double3 point)
        {
            return Double3.Dot(point - from, outwards);
        }

        double Along(Double3 point)
        {
            return Double3.Dot(point - from, axis);
        }

        Double3 Turned(Double3 way, int step)
        {
            var (sin, cos) = Math.SinCos(degrees * Math.PI / 180 * step / steps);
            var along = axis * Double3.Dot(way, axis);
            return along + (way - along) * cos + Double3.Cross(axis, way) * sin;
        }

        void AddLoop(Double3[] loop)
        {
            // The ids of every corner after every step. On the axis it is one and the same.
            var corners = loop.Select(corner =>
            {
                var isOnAxis = Math.Abs(Distance(corner)) <= OnAxis;
                var foot = from + axis * Along(corner);
                return isOnAxis ? [Add(foot)] : Enumerable.Range(0, rings).Select(step => Add(step == 0 ? corner : foot + Turned(corner - foot, step))).ToArray();
            }).ToList();

            for (var i = 0; i < loop.Length; i++)
            {
                var (one, next, before) = (corners[i], corners[(i + 1) % loop.Length], corners[(i + loop.Length - 1) % loop.Length]);
                if (one.Length == 1 && next.Length > 1 && before.Length > 1 && isWhole)
                {
                    var at = loop[i].ToVector3();
                    throw new LevelEditException("touches_axis", FormattableString.Invariant($"The outline touches the axis with one corner only, at [{at.X:0.###}, {at.Y:0.###}, {at.Z:0.###}]. The solid would hang together by a point."),
                        "Move the axis away a little, or let a whole line of the outline lie on it.");
                }

                if (one.Length == 1 && next.Length == 1)
                {
                    continue; // It lies on the axis and passes nothing.
                }

                if (Math.Abs(Along(loop[i]) - Along(loop[(i + 1) % loop.Length])) < Solid.Tolerance / 4)
                {
                    AddDisc(one, next);
                    continue;
                }

                for (var step = 0; step < steps; step++)
                {
                    var (a, b, c, d) = (At(one, step), At(next, step), At(next, step + 1), At(one, step + 1));
                    builder.AddFace(a == d ? [a, b, c] : b == c ? [a, b, d] : [a, b, c, d], material, profile.Mapping);
                }
            }

            first.Add([.. corners.Select(corner => corner[0])]);
            last.Add([.. corners.Select(corner => corner[^1])]);
        }

        // What a line passes that is square to the axis: a disc, a ring, or a piece of one.
        void AddDisc(int[] one, int[] next)
        {
            List<int> forth = [.. next], back = [.. one.AsEnumerable().Reverse()];
            if (!isWhole)
            {
                builder.AddFace([.. forth, .. back], material, profile.Mapping);
                return;
            }

            if (one.Length == 1 || next.Length == 1)
            {
                builder.AddFace([.. one.Length == 1 ? forth : back], material, profile.Mapping);
                return;
            }

            var (outer, hole) = Distance(positions[next[0]]) > Distance(positions[one[0]]) ? (forth, back) : (back, forth);
            var normal = PolygonMath.AreaVector([.. outer.Select(id => positions[id])]).Normalized();
            builder.AddFace([.. FaceRegions.Join(outer, [hole], positions, normal)], material, profile.Mapping);
        }

        int Add(Double3 point)
        {
            var id = builder.AddVertex(point);
            positions.Add(id, point);
            return id;
        }

        static int At(int[] corner, int step)
        {
            return corner[step % corner.Length];
        }
    }
}
