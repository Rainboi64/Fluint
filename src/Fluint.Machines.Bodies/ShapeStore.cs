//
// ShapeStore.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using BepuPhysics.Collidables;
using BepuUtilities.Memory;
using Solid = Fluint.Layer.Levels.Geometry.Solid;

namespace Fluint.Machines.Bodies;

/// <summary>A shape in the library, with its middle relative to the block's origin.</summary>
internal readonly record struct Convex(TypedIndex Shape, Vector3 Middle);

/// <summary>The shapes that one body needs. They go when it does, unless others need them too.</summary>
internal sealed class ShapeUse
{
    public List<Vector3> Boxes { get; } = [];

    public List<Solid> Solids { get; } = [];

    /// <summary>What nobody else has.</summary>
    public List<TypedIndex> Own { get; } = [];

    public TypedIndex Keep(TypedIndex shape)
    {
        Own.Add(shape);
        return shape;
    }
}

/// <summary>Shares shapes between bodies. Scripts make and take away thousands of blocks, and the memory of the library does not come back by itself.</summary>
internal sealed class ShapeStore(Shapes shapes, BufferPool pool)
{
    private readonly Dictionary<Vector3, (TypedIndex Shape, int Users)> _boxes = [];
    private readonly Dictionary<Solid, (List<Convex> Shapes, int Users)> _solids = new(ReferenceEqualityComparer.Instance);

    public TypedIndex Box(Vector3 size, ShapeUse use)
    {
        use.Boxes.Add(size);
        var (shape, users) = _boxes.TryGetValue(size, out var known) ? known : (shapes.Add(new Box(size.X, size.Y, size.Z)), 0);
        _boxes[size] = (shape, users + 1);
        return shape;
    }

    public List<Convex> Of(Solid solid, Form form, ShapeUse use)
    {
        use.Solids.Add(solid);
        var (parts, users) = _solids.TryGetValue(solid, out var known) ? known : ([.. form.Parts.Select(Hull)], 0);
        _solids[solid] = (parts, users + 1);
        return parts;
    }

    private Convex Hull(Layer.Mathematics.Vector3[] corners)
    {
        var hull = new ConvexHull(corners.Select(point => point.ToNumerics()).ToArray(), pool, out var middle);
        return new Convex(shapes.Add(hull), middle);
    }

    /// <summary>Its body is gone.</summary>
    public void Release(ShapeUse use)
    {
        foreach (var shape in use.Own)
        {
            shapes.RemoveAndDispose(shape, pool);
        }

        foreach (var size in use.Boxes)
        {
            var (shape, users) = _boxes[size];
            if (users > 1)
            {
                _boxes[size] = (shape, users - 1);
                continue;
            }

            _boxes.Remove(size);
            shapes.RemoveAndDispose(shape, pool);
        }

        foreach (var solid in use.Solids)
        {
            var (parts, users) = _solids[solid];
            if (users > 1)
            {
                _solids[solid] = (parts, users - 1);
                continue;
            }

            _solids.Remove(solid);
            foreach (var part in parts)
            {
                shapes.RemoveAndDispose(part.Shape, pool);
            }
        }

        use.Own.Clear();
        use.Boxes.Clear();
        use.Solids.Clear();
    }
}
