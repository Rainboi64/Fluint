//
// Matter.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Runner;

/// <summary>Volume times density, with the middle and the inertia exactly as the faces of a block enclose it.</summary>
public sealed class Matter(IMaterials? materials = null) : IMatter
{
    // A cube of a millimetre. What is smaller has no weight worth mentioning.
    private const double LeastVolume = 1e-9;

    // A solid never changes. So it is calculated once, for 1 kg/m³, whatever happens to the level.
    private readonly ConditionalWeakTable<Solid, StrongBox<Mass>> _known = [];

    public IReadOnlyList<LevelPiece> PiecesOf(LevelDocument document, Entity entity)
    {
        return document.IsHidden(entity) ? [] : [.. document.PiecesOf(entity).Where(IsThere)];
    }

    public bool IsThere(LevelPiece piece)
    {
        return piece is { IsPoint: false, IsPlaceholder: false } && !IsTrigger(piece);
    }

    // People walk through it, so stones fall through it.
    private static bool IsTrigger(LevelPiece piece)
    {
        return piece.Role is { } role && role.ClassName.StartsWith("trigger", StringComparison.OrdinalIgnoreCase);
    }

    public MaterialMatter Of(LevelPiece piece)
    {
        if (piece.Box is { } box)
        {
            return Of(box.Material);
        }

        var solid = piece.Solid!;
        var first = solid.Faces[0].Material;
        return Of(solid.Faces.All(face => face.Material == first) ? first
            : solid.Faces.GroupBy(face => face.Material).OrderByDescending(group => group.Sum(face => PolygonMath.AreaVector(solid.Corners(face)).Length)).ThenBy(group => group.Key, StringComparer.Ordinal).First().Key);
    }

    public MaterialMatter Of(string material)
    {
        return materials?.Find(material)?.TryGet(out MaterialMatter own) == true ? own : MaterialMatter.Usual;
    }

    public Mass MassOf(LevelPiece piece)
    {
        var form = piece.Box is { } box ? OfBox(box.Bounds) : _known.GetValue(piece.Solid!, static solid => new StrongBox<Mass>(OfSolid(solid))).Value;
        double density = Of(piece).Density;
        return form.Kilograms > 0 ? new Mass(form.Kilograms * density, form.Middle, form.Inertia * density).Moved(piece.Pose) : Mass.None;
    }

    private static Mass OfBox(LevelBounds box)
    {
        var size = box.Size;
        // In the precision that the sizes have.
        var (x, y, z) = (size.X * 0.5f * (size.X * 0.5f), size.Y * 0.5f * (size.Y * 0.5f), size.Z * 0.5f * (size.Z * 0.5f));
        double volume = size.X * size.Y * size.Z;
        return new Mass(volume, box.Center, new Inertia(y + z, x + z, x + y) * (volume / 3));
    }

    // Each triangle of the surface makes a tetrahedron with one point, and those that lie outside count as less than nothing. (The divergence theorem.)
    private static Mass OfSolid(Solid solid)
    {
        if (!solid.Topology.IsClosed || solid.Orientation != SolidOrientation.Outward || solid.SignedVolume() <= LeastVolume)
        {
            return Mass.None;
        }

        if (solid.AsBox() is { } box)
        {
            return OfBox(box);
        }

        Double3 origin = solid.Vertices[0].Position;
        var (volume, middle) = (0.0, Double3.Zero);
        var (xx, yy, zz, xy, yz, zx) = (0.0, 0.0, 0.0, 0.0, 0.0, 0.0);
        foreach (var face in solid.Faces)
        {
            var corners = solid.Corners(face);
            var a = corners[0] - origin;
            for (var i = 2; i < corners.Length; i++)
            {
                var (b, c) = (corners[i - 1] - origin, corners[i] - origin);
                var six = Double3.Dot(a, Double3.Cross(b, c));
                var sum = a + b + c;
                volume += six / 6;
                middle += sum * (six / 24);
                xx += six / 120 * (a.X * a.X + b.X * b.X + c.X * c.X + sum.X * sum.X);
                yy += six / 120 * (a.Y * a.Y + b.Y * b.Y + c.Y * c.Y + sum.Y * sum.Y);
                zz += six / 120 * (a.Z * a.Z + b.Z * b.Z + c.Z * c.Z + sum.Z * sum.Z);
                xy += six / 120 * (a.X * a.Y + b.X * b.Y + c.X * c.Y + sum.X * sum.Y);
                yz += six / 120 * (a.Y * a.Z + b.Y * b.Z + c.Y * c.Z + sum.Y * sum.Z);
                zx += six / 120 * (a.Z * a.X + b.Z * b.X + c.Z * c.X + sum.Z * sum.X);
            }
        }

        middle /= volume;
        return new Mass(volume, origin + middle, new Inertia(yy + zz, zz + xx, xx + yy, -xy, -yz, -zx) + Inertia.OfPoint(-volume, middle));
    }
}
