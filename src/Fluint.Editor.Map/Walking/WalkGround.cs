//
// WalkGround.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using Fluint.Editor.Map.Scene;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Walking;

/// <summary>What somebody on foot can stand on or bump into around a place: the visible faces of the level as they are now, in one column from the lowest to the highest.</summary>
/// <remarks>
///     Marks, areas that only the game knows, and what is hidden are not there for the feet either. It is collected again when the place is
///     left or something in the level has moved, so it costs nothing while nobody walks.
/// </remarks>
internal sealed class WalkGround(MapScene scene)
{
    // A corner exactly between two floors must be on one of them.
    private const float Crack = 1e-4f;

    // How often a place is moved away from walls, one after the other, until it is away from all of them.
    private const int Tries = 8;

    private readonly List<Side> _sides = [];
    private readonly HashSet<SceneObject> _around = [];
    private (float X, float Z) _middle;
    private float _reach = -1;
    private int _changes = -1;

    /// <summary>A triangle with the box around it.</summary>
    private readonly struct Side(Vector3 a, Vector3 b, Vector3 c, Vector3 normal, SceneObject item)
    {
        public readonly Vector3 A = a, B = b, C = c, Normal = normal;
        public readonly Vector3 Min = Vector3.Min(a, Vector3.Min(b, c)), Max = Vector3.Max(a, Vector3.Max(b, c));
        public readonly SceneObject Item = item;

        // Straight above or below a point, or null beside it.
        public float? HeightAt(float x, float z)
        {
            if (x < Min.X - Crack || x > Max.X + Crack || z < Min.Z - Crack || z > Max.Z + Crack || Math.Abs(Normal.Y) < 1e-3f)
            {
                return null;
            }

            var (one, two) = (B - A, C - A);
            var area = one.X * two.Z - one.Z * two.X;
            if (Math.Abs(area) < 1e-12f)
            {
                return null;
            }

            var u = ((x - A.X) * two.Z - (z - A.Z) * two.X) / area;
            var v = (one.X * (z - A.Z) - one.Z * (x - A.X)) / area;
            var edge = Crack / MathF.Sqrt(Math.Abs(area));
            return u < -edge || v < -edge || u + v > 1 + edge ? null : A.Y + u * one.Y + v * two.Y;
        }
    }

    /// <summary>A place to stand on.</summary>
    /// <param name="Item">What it belongs to, or null for the ground at a height of zero.</param>
    public readonly record struct Floor(float Height, Vector3 Normal, SceneObject? Item);

    /// <summary>Whether something has moved since it was collected.</summary>
    public bool IsOld => _changes != scene.Changes;

    /// <summary>Collects what is around a place, unless it is known.</summary>
    /// <param name="at">The place.</param>
    /// <param name="near">How far to the side somebody goes from here now.</param>
    /// <param name="reach">How far to collect.</param>
    public void Around(Vector3 at, float near, float reach)
    {
        if (!IsOld && Math.Abs(at.X - _middle.X) + near <= _reach && Math.Abs(at.Z - _middle.Z) + near <= _reach)
        {
            return;
        }

        (_middle, _reach, _changes) = ((at.X, at.Z), reach, scene.Changes);
        _sides.Clear();
        _around.Clear();
        var box = new LevelBounds(new Vector3(at.X - reach, float.MinValue, at.Z - reach), new Vector3(at.X + reach, float.MaxValue, at.Z + reach));
        foreach (var item in scene.Shown)
        {
            var drawn = item.DrawnBounds;
            if (Misses(box, drawn.Min, drawn.Max) || !item.HasGeometry || item.IsHidden || item.IsMark || !_around.Add(item))
            {
                continue;
            }

            if (item.Surface is { } ground)
            {
                AddSurface(item, ground, box);
            }
            else if (item.Shape is { } shape)
            {
                AddShape(item, shape, item.Pose, box);
            }
            else
            {
                AddFaces(item, box);
            }
        }
    }

    /// <summary>The highest floor that is not above a height, whatever its slope. Where nothing is below, the ground at zero is one.</summary>
    public Floor? Under(float x, float z, float height)
    {
        Floor? best = null;
        foreach (var side in _sides)
        {
            if (side.Normal.Y > 0 && side.Min.Y <= height && side.HeightAt(x, z) is { } at && at <= height && (best == null || at > best.Value.Height))
            {
                best = new Floor(at, side.Normal, side.Item);
            }
        }

        return best ?? (height >= 0 ? new Floor(0, Vector3.UnitY, null) : null);
    }

    /// <summary>The lowest ceiling above a height, or infinity.</summary>
    public float Over(float x, float z, float height)
    {
        var best = float.PositiveInfinity;
        foreach (var side in _sides)
        {
            if (side.Normal.Y < 0 && side.Max.Y >= height && side.HeightAt(x, z) is { } at && at >= height && at < best)
            {
                best = at;
            }
        }

        return best;
    }

    /// <summary>Every floor of the column, for whoever looks for a free one.</summary>
    public IEnumerable<Floor> FloorsAt(float x, float z)
    {
        var isAny = false;
        foreach (var side in _sides)
        {
            if (side.Normal.Y > 0 && side.HeightAt(x, z) is { } at)
            {
                isAny = true;
                yield return new Floor(at, side.Normal, side.Item);
            }
        }

        if (!isAny)
        {
            yield return new Floor(0, Vector3.UnitY, null);
        }
    }

    /// <summary>Whether a point is inside of something: then the first face above it is one that it would leave through.</summary>
    public bool IsSolid(Vector3 point)
    {
        var (nearest, leaves) = (float.PositiveInfinity, false);
        foreach (var side in _sides)
        {
            if (side.Max.Y >= point.Y && side.HeightAt(point.X, point.Z) is { } at && at >= point.Y && at < nearest)
            {
                (nearest, leaves) = (at, side.Normal.Y > 0);
            }
        }

        return leaves;
    }

    /// <summary>Moves an upright cylinder to the side until no wall is in it.</summary>
    /// <param name="at">Its middle. Only x and z are read and changed.</param>
    /// <param name="low">Where it begins. What is lower is a step and no wall.</param>
    /// <param name="high">Where it ends.</param>
    /// <param name="radius">How wide it is.</param>
    /// <returns>False when there is no such place close by.</returns>
    public bool PushOut(ref Vector3 at, float low, float high, float radius)
    {
        for (var i = 0; i < Tries; i++)
        {
            var isMoved = false;
            foreach (ref readonly var side in System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_sides))
            {
                if (side.Max.Y <= low || side.Min.Y >= high || side.Min.X >= at.X + radius || side.Max.X <= at.X - radius || side.Min.Z >= at.Z + radius || side.Max.Z <= at.Z - radius)
                {
                    continue;
                }

                if (!TryNearest(side, at, low, high, out var way, out var isInside))
                {
                    continue;
                }

                if (isInside)
                {
                    return false; // Something slanted goes through the middle.
                }

                var distance = MathF.Sqrt(way.X * way.X + way.Z * way.Z);
                if (distance >= radius - 1e-4f)
                {
                    continue;
                }

                // Exactly on the wall, its own direction is as good as any.
                var out_ = distance > 1e-5f ? way * (1 / distance) : Vector3.Normalize(new Vector3(side.Normal.X, 0, side.Normal.Z));
                at += out_ * (radius - distance);
                isMoved = true;
            }

            if (!isMoved)
            {
                return true;
            }
        }

        return false;
    }

    // From the nearest point of the part of a side between two heights to a place, both seen from above.
    private static bool TryNearest(in Side side, Vector3 at, float low, float high, out Vector3 way, out bool isInside)
    {
        Span<Vector3> corners = stackalloc Vector3[8], cut = stackalloc Vector3[8];
        (corners[0], corners[1], corners[2]) = (side.A, side.B, side.C);
        var count = Clip(corners, 3, cut, low, 1);
        count = Clip(cut, count, corners, high, -1);
        (way, isInside) = (default, false);
        if (count == 0)
        {
            return false;
        }

        var nearest = float.PositiveInfinity;
        var (left, right) = (0, 0);
        for (var i = 0; i < count; i++)
        {
            var (from, to) = (corners[i], corners[(i + 1) % count]);
            var (dx, dz) = (to.X - from.X, to.Z - from.Z);
            var length = dx * dx + dz * dz;
            var part = length < 1e-12f ? 0 : Math.Clamp(((at.X - from.X) * dx + (at.Z - from.Z) * dz) / length, 0, 1);
            var away = new Vector3(at.X - from.X - part * dx, 0, at.Z - from.Z - part * dz);
            if (away.LengthSquared() < nearest)
            {
                (nearest, way) = (away.LengthSquared(), away);
            }

            var turn = dx * (at.Z - from.Z) - dz * (at.X - from.X);
            left += turn > 1e-6f ? 1 : 0;
            right += turn < -1e-6f ? 1 : 0;
        }

        isInside = Math.Abs(side.Normal.Y) > 1e-3f && (left == 0 || right == 0) && left + right > 2;
        return true;
    }

    // Keeps what is above a height, or below it with -1.
    private static int Clip(ReadOnlySpan<Vector3> corners, int count, Span<Vector3> kept, float height, int sign)
    {
        var to = 0;
        for (var i = 0; i < count; i++)
        {
            var (a, b) = (corners[i], corners[(i + 1) % count]);
            var (from, next) = ((a.Y - height) * sign, (b.Y - height) * sign);
            if (from > 0)
            {
                kept[to++] = a;
            }

            if (from > 0 != next > 0)
            {
                kept[to++] = Vector3.Lerp(a, b, from / (from - next));
            }
        }

        return to;
    }

    private void AddFaces(SceneObject item, LevelBounds box)
    {
        var points = item.Points;
        foreach (var face in item.Faces)
        {
            for (var i = 0; i < face.Triangles.Length; i += 3)
            {
                Add(item, points[face.Corners[face.Triangles[i]]], points[face.Corners[face.Triangles[i + 1]]], points[face.Corners[face.Triangles[i + 2]]], face.Normal, box);
            }
        }
    }

    // A copy can have thousands of parts, so first the boxes around some of them are looked at.
    private void AddShape(SceneObject item, SceneShape shape, Pose pose, LevelBounds box)
    {
        for (var i = 0; i < shape.BoxBlocks.Length; i++)
        {
            if (IsAway(shape.BoxBlocks[i]))
            {
                continue;
            }

            var first = i * SceneShape.BoxesInBlock;
            foreach (ref readonly var part in shape.Boxes.AsSpan(first, Math.Min(SceneShape.BoxesInBlock, shape.Boxes.Length - first)))
            {
                part.At(pose, out var center, out var x, out var y, out var z);
                AddQuads(center, x, y, z);
                AddQuads(center, y, z, x);
                AddQuads(center, z, x, y);
            }
        }

        for (var i = 0; i < shape.TriangleBlocks.Length; i++)
        {
            if (IsAway(shape.TriangleBlocks[i]))
            {
                continue;
            }

            var first = i * SceneShape.TrianglesInBlock;
            foreach (ref readonly var part in shape.Triangles.AsSpan(first, Math.Min(SceneShape.TrianglesInBlock, shape.Triangles.Length - first)))
            {
                // What only marks something is there once more as it is in a finished picture, if it is.
                if (part.A.W != SceneBox.Marker)
                {
                    Add(item, At(part.A), At(part.B), At(part.C), Turned.By(pose.Rotation, new Vector3(part.Normal.X, part.Normal.Y, part.Normal.Z)), box);
                }
            }
        }

        return;

        Vector3 At(Vector4 point)
        {
            return pose.Position + Turned.By(pose.Rotation, new Vector3(point.X, point.Y, point.Z));
        }

        bool IsAway(SceneBlock block)
        {
            var (middle, half) = ((block.Min + block.Max) * 0.5f, (block.Max - block.Min) * 0.5f);
            var (x, y, z) = (Turned.By(pose.Rotation, new Vector3(half.X, 0, 0)), Turned.By(pose.Rotation, new Vector3(0, half.Y, 0)), Turned.By(pose.Rotation, new Vector3(0, 0, half.Z)));
            var reach = new Vector3(Math.Abs(x.X) + Math.Abs(y.X) + Math.Abs(z.X), 0, Math.Abs(x.Z) + Math.Abs(y.Z) + Math.Abs(z.Z));
            var center = pose.Position + Turned.By(pose.Rotation, middle);
            return Misses(box, center - reach, center + reach);
        }

        // The two sides of a box that look along x and against it.
        void AddQuads(Vector3 center, Vector3 x, Vector3 y, Vector3 z)
        {
            var normal = x.Length() > 0 ? Vector3.Normalize(x) : Vector3.Normalize(Vector3.Cross(y, z));
            for (var sign = 1; sign >= -1; sign -= 2)
            {
                var (a, b, c, d) = (center + x * sign - y - z, center + x * sign + y - z, center + x * sign + y + z, center + x * sign - y + z);
                Add(item, a, b, c, normal * sign, box);
                Add(item, a, c, d, normal * sign, box);
            }
        }
    }

    private void AddSurface(SceneObject item, HeightField ground, LevelBounds box)
    {
        var info = ground.Field.Info;
        var (west, east) = (First(box.Min.X, info.At.X, ground.East), First(box.Max.X, info.At.X, ground.East));
        var (north, south) = (First(box.Min.Z, info.At.Z, ground.South), First(box.Max.Z, info.At.Z, ground.South));
        for (var z = north; z <= south; z++)
        {
            for (var x = west; x <= east; x++)
            {
                var (a, b, c, d) = (ground.CornerAt(x, z), ground.CornerAt(x + 1, z), ground.CornerAt(x + 1, z + 1), ground.CornerAt(x, z + 1));
                Add(item, a, b, c, Up(a, b, c), box);
                Add(item, a, c, d, Up(a, c, d), box);
            }
        }

        return;

        int First(float value, float start, int count)
        {
            return Math.Clamp((int)MathF.Floor((value - start) / info.CellSize + 0.5f), 0, count - 1);
        }

        static Vector3 Up(Vector3 a, Vector3 b, Vector3 c)
        {
            var normal = Vector3.Normalize(Vector3.Cross(b - a, c - a));
            return normal.Y < 0 ? -normal : normal;
        }
    }

    private void Add(SceneObject item, Vector3 a, Vector3 b, Vector3 c, Vector3 normal, LevelBounds box)
    {
        var side = new Side(a, b, c, normal, item);
        if (!Misses(box, side.Min, side.Max))
        {
            _sides.Add(side);
        }
    }

    private static bool Misses(LevelBounds box, Vector3 min, Vector3 max)
    {
        return min.X > box.Max.X || max.X < box.Min.X || min.Z > box.Max.Z || max.Z < box.Min.Z;
    }
}
