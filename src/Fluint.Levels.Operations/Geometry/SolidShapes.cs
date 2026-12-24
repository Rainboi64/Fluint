//
// SolidShapes.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Levels.Operations.Geometry;

/// <summary>
///     The basic shapes, as pure functions from numbers to a <see cref="Solid" />. Every one of them is a flat
///     outline pulled along a straight line (a <i>prism</i>), so there is one piece of code that has to get the
///     winding right.
/// </summary>
internal static class SolidShapes
{
    public static Solid Box(LevelBounds box, string material)
    {
        return Prism(box, LevelAxis.Y, [new Double2(0, 0), new Double2(1, 0), new Double2(1, 1), new Double2(0, 1)], material);
    }

    public static Solid Cylinder(LevelBounds box, LevelAxis axis, int sides, string material)
    {
        var points = new Double2[sides];
        for (var i = 0; i < sides; i++)
        {
            var (sin, cos) = Math.SinCos(2 * Math.PI * i / sides);
            points[i] = new Double2(cos, sin);
        }

        // Stretch it so that it touches all sides of the box; a hexagon on its own would not.
        var (left, right) = (points.Min(p => p.X), points.Max(p => p.X));
        var (bottom, top) = (points.Min(p => p.Y), points.Max(p => p.Y));
        return Prism(box, axis,
            points.Select(p => new Double2((p.X - left) / (right - left), (p.Y - bottom) / (top - bottom))).ToArray(),
            material);
    }

    public static Solid Wedge(LevelBounds box, LevelDirection rises, string material)
    {
        return Climbing(box, rises, [new Double2(0, 0), new Double2(1, 0), new Double2(1, 1)], material);
    }

    public static Solid Stairs(LevelBounds box, LevelDirection rises, int steps, string material)
    {
        var outline = new List<Double2> { new(0, 0), new(1, 0) };
        for (var step = steps; step >= 1; step--)
        {
            var height = (double)step / steps;
            outline.Add(new Double2(height, height));
            outline.Add(new Double2((double)(step - 1) / steps, height));
        }

        return Climbing(box, rises, [.. outline.Distinct()], material);
    }

    public static Solid Arch(LevelBounds box, LevelAxis axis, double thickness, int segments, string material)
    {
        double width = axis == LevelAxis.Z ? box.Size.X : box.Size.Z;
        double height = box.Size.Y;
        var outline = new List<Double2>();
        for (var i = 0; i <= segments; i++)
        {
            outline.Add(OnArc(i, 0));
        }

        for (var i = segments; i >= 0; i--)
        {
            outline.Add(OnArc(i, thickness));
        }

        return Prism(box, axis, outline.ToArray(), material);

        Double2 OnArc(int i, double inside)
        {
            var (sin, cos) = Math.SinCos(Math.PI * i / segments);
            return new Double2(0.5 + cos * (width / 2 - inside) / width, Math.Max(0, sin) * (height - inside) / height);
        }
    }

    // An outline that starts low at 0 and is high at 1, seen from the side, with 1 in the direction "rises".
    private static Solid Climbing(LevelBounds box, LevelDirection rises, Double2[] outline, string material)
    {
        // Prism's outlines run towards the east or the north; for the other two, mirror. Mirroring turns the
        // order of the corners around, so turn it back.
        if (rises is LevelDirection.West or LevelDirection.South)
        {
            outline = outline.Select(p => p with { X = 1 - p.X }).Reverse().ToArray();
        }

        var axis = rises is LevelDirection.East or LevelDirection.West ? LevelAxis.Z : LevelAxis.X;
        return Prism(box, axis, outline, material);
    }

    /// <param name="box">What to fill.</param>
    /// <param name="axis">The direction the outline is pulled in.</param>
    /// <param name="outline">
    ///     Corners from (0, 0) to (1, 1), counter-clockwise seen from the end of the axis. Across is east, or north
    ///     for the X axis; up is up, or north for the Y axis.
    /// </param>
    /// <param name="material">For all faces.</param>
    private static Solid Prism(LevelBounds box, LevelAxis axis, Double2[] outline, string material)
    {
        Double3 min = box.Min;
        Double3 max = box.Max;
        Double3 Place(Double2 p, bool far)
        {
            return axis switch
            {
                LevelAxis.X => new Double3(far ? max.X : min.X, Mix(min.Y, max.Y, p.Y), Mix(max.Z, min.Z, p.X)),
                LevelAxis.Y => new Double3(Mix(min.X, max.X, p.X), far ? max.Y : min.Y, Mix(max.Z, min.Z, p.Y)),
                _ => new Double3(Mix(min.X, max.X, p.X), Mix(min.Y, max.Y, p.Y), far ? max.Z : min.Z)
            };
        }

        return Between([.. outline.Select(p => Place(p, false))], [.. outline.Select(p => Place(p, true))], material);
    }

    /// <summary>What lies between an outline and the same one somewhere else.</summary>
    /// <param name="near">Counter-clockwise seen from <paramref name="far" />.</param>
    /// <param name="far">As many corners, in the same order.</param>
    /// <param name="material">For all faces.</param>
    public static Solid Between(IReadOnlyList<Double3> near, IReadOnlyList<Double3> far, string material)
    {
        var builder = new SolidBuilder { Material = material };
        var from = near.Select(builder.AddVertex).ToArray();
        var to = far.Select(builder.AddVertex).ToArray();
        builder.AddFace(from.Reverse().ToArray());
        builder.AddFace(to);
        for (var i = 0; i < from.Length; i++)
        {
            var next = (i + 1) % from.Length;
            builder.AddFace(from[i], from[next], to[next], to[i]);
        }

        return builder.Build();
    }

    // Exact at both ends, so that shapes in the same box share their corners to the last digit.
    private static double Mix(double from, double to, double amount)
    {
        return amount <= 0 ? from : amount >= 1 ? to : from + (to - from) * amount;
    }
}
