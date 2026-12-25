//
// Sides.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Numerics;
using BepuPhysics;
using BepuPhysics.Collidables;

namespace Fluint.Machines.Bodies;

/// <summary>Finds out whether something touches the flat side of a shape or one of its edges.</summary>
/// <remarks>
///     A wheel that rolls over two blocks beside each other is near the edge of the second before it is on it. If that edge were a slope, the wheel would jump.
/// </remarks>
internal static class Sides
{
    // Less than half a degree away from where the side looks, and as near to its plane as this.
    private const float SameWay = 0.99996f, Near = 0.01f;

    /// <param name="shapes">Where the shape is.</param>
    /// <param name="shape">Which one.</param>
    /// <param name="pose">Where it is.</param>
    /// <param name="point">Where it is touched, in the world.</param>
    /// <param name="normal">The direction in which it pushes.</param>
    public static bool IsFlatAt(Shapes shapes, TypedIndex shape, in RigidPose pose, Vector3 point, Vector3 normal)
    {
        var back = Quaternion.Conjugate(pose.Orientation);
        var (at, way) = (Vector3.Transform(point - pose.Position, back), Vector3.Transform(normal, back));
        switch (shape.Type)
        {
            case Box.Id:
                var box = shapes.GetShape<Box>(shape.Index);
                return IsSide(way.X, at.X, box.HalfWidth) || IsSide(way.Y, at.Y, box.HalfHeight) || IsSide(way.Z, at.Z, box.HalfLength);
            case ConvexHull.Id:
                return IsFlatAt(shapes.GetShape<ConvexHull>(shape.Index), at, way);
            case Compound.Id:
                return IsFlatAt(shapes, shapes.GetShape<Compound>(shape.Index).Children, at, way);
            case BigCompound.Id:
                return IsFlatAt(shapes, shapes.GetShape<BigCompound>(shape.Index).Children, at, way);
            default:
                return true; // The library sees to that itself in a surface, and nothing else has edges.
        }

        static bool IsSide(float way, float at, float half)
        {
            return MathF.Abs(way) > SameWay && MathF.Abs(MathF.Abs(at) - half) < Near;
        }
    }

    private static bool IsFlatAt(Shapes shapes, BepuUtilities.Memory.Buffer<CompoundChild> children, Vector3 at, Vector3 way)
    {
        for (var i = 0; i < children.Length; i++)
        {
            ref var child = ref children[i];
            if (IsFlatAt(shapes, child.ShapeIndex, new RigidPose(child.LocalPosition, child.LocalOrientation), at, way))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsFlatAt(in ConvexHull hull, Vector3 at, Vector3 way)
    {
        for (var i = 0; i < hull.BoundingPlanes.Length; i++)
        {
            ref var planes = ref hull.BoundingPlanes[i];
            var same = planes.Normal.X * new Vector<float>(way.X) + planes.Normal.Y * new Vector<float>(way.Y) + planes.Normal.Z * new Vector<float>(way.Z);
            var above = planes.Normal.X * new Vector<float>(at.X) + planes.Normal.Y * new Vector<float>(at.Y) + planes.Normal.Z * new Vector<float>(at.Z) - planes.Offset;
            if (Vector.EqualsAny(Vector.GreaterThan(same, new Vector<float>(SameWay)) & Vector.LessThan(Vector.Abs(above), new Vector<float>(Near)), new Vector<int>(-1)))
            {
                return true;
            }
        }

        return false;
    }
}
