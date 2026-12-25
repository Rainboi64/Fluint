//
// Profile.cs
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

/// <summary>A flat area in the world that is moved through space, and what it passes becomes solid: a drawn outline, or a face of a block.</summary>
/// <param name="Loops">The outline, counter-clockwise seen from where <paramref name="Normal" /> points, then the holes, clockwise.</param>
/// <param name="Normal">Of length 1.</param>
/// <param name="Material">The material of the face it was, or null.</param>
/// <param name="Mapping">How an image lies on it.</param>
internal sealed record Profile(IReadOnlyList<Double3[]> Loops, Double3 Normal, string? Material, TextureMapping Mapping)
{
    /// <summary>The middle of the box around it, in its own plane.</summary>
    public Double3 Middle
    {
        get
        {
            var (right, up) = Axes(Normal);
            var outline = Loops[0];
            var (u, v) = (outline.Select(point => Double3.Dot(point - outline[0], right)).ToList(), outline.Select(point => Double3.Dot(point - outline[0], up)).ToList());
            return outline[0] + right * ((u.Min() + u.Max()) / 2) + up * ((v.Min() + v.Max()) / 2);
        }
    }

    public static Profile Of(IReadOnlyList<Vector3> points)
    {
        var (corners, normal) = PulledOutline.Flat(points);
        return new Profile([corners], normal, null, TextureMapping.Default);
    }

    /// <exception cref="LevelEditException">The face is bent.</exception>
    public static Profile Of(Solid solid, SolidFace face, Pose pose)
    {
        var normal = solid.Normal(face);
        if (normal == Double3.Zero || PolygonMath.Unevenness(solid.Corners(face)) > 2 * Solid.Tolerance)
        {
            throw new LevelEditException("not_flat", $"Face {face.Id} is bent, so it is no outline.", "Take a flat face, or cut it with triangulate_faces first.");
        }

        List<Double3[]> loops = [.. solid.Loops(face).Select(loop => PulledOutline.WithoutNeedless(loop.Select(id => pose.ToWorld(solid.Position(id)))))];
        var facing = pose.DirectionToWorld(normal).Normalized();
        // The new block is somewhere else than the old one. So an image that was fixed to that one is fixed to the world, in the same place.
        var mapping = face.Mapping.Space == TextureSpace.World ? face.Mapping
            : (face.Mapping with { Space = TextureSpace.World }).LyingAs(face.Mapping, solid.Position(face.Vertices[0]), normal, pose, pose.ToWorld, facing, Pose.Identity);
        return new Profile(loops, facing, face.Material, mapping);
    }

    /// <summary>A round one with flat sides, one of them at the bottom.</summary>
    public static Profile Round(Double3 middle, Double3 right, Double3 up, double radius, int sides)
    {
        var corners = Enumerable.Range(0, sides).Select(side =>
        {
            var (sin, cos) = Math.SinCos(2 * Math.PI * (side + 0.5) / sides - Math.PI / 2);
            return middle + right * (cos * radius) + up * (sin * radius);
        });
        return new Profile([[.. corners]], Double3.Cross(right, up), null, TextureMapping.Default);
    }

    /// <summary>The same in another size.</summary>
    /// <param name="about">The point that stays.</param>
    /// <param name="factor">More than 0.</param>
    public Profile Scaled(Double3 about, double factor)
    {
        return this with { Loops = [.. Loops.Select(loop => Array.ConvertAll(loop, point => about + (point - about) * factor))] };
    }

    /// <summary>The same seen from the other side.</summary>
    public Profile Reversed()
    {
        return this with { Loops = [.. Loops.Select(loop => loop.Reverse().ToArray())], Normal = -Normal };
    }

    /// <summary>
    ///     What is to the right and up in a plane for whoever looks at it from above, from the front (the south) or from the right (the
    ///     east): the side that one draws on in the flat views.
    /// </summary>
    public static (Double3 Right, Double3 Up) Axes(Double3 normal)
    {
        const double none = 1e-6;
        var isBehind = Math.Abs(normal.Y) > none ? normal.Y < 0 : Math.Abs(normal.Z) > none ? normal.Z < 0 : normal.X < 0;
        normal = isBehind ? -normal : normal;
        var right = normal.Y > 0.99999 ? new Double3(1, 0, 0) : Double3.Cross(new Double3(0, 1, 0), normal).Normalized();
        return (right, Double3.Cross(normal, right));
    }
}
