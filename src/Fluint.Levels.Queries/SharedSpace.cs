//
// SharedSpace.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Buffers;
using System.Collections.Generic;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Levels.Queries;

/// <summary>Measures the space that two closed solids have in common. Exact also for concave ones.</summary>
/// <remarks>
///     Below each triangle stands a column that reaches down to the lowest point of the solid. Columns under faces that look up count
///     positive and those under faces that look down negative; what is left is exactly the solid, whatever its shape. So the volume two
///     solids share is the signed sum of what each column of the first shares with each of the second.
///     <para>
///         Two columns share what is above the outline that their triangles have in common, seen from above: from the higher one of the
///         two grounds up to the lower one of the two triangles. Both are flat, so this is a polygon with a few corners, cut
///         once more where the triangles go through each other, and the height over each piece is known by its corners. Upright faces
///         have no column, and most columns are not above each other, so there is little to calculate.
///     </para>
/// </remarks>
internal static class SharedSpace
{
    // Eight are enough for exact numbers. The rest is for what rounding can do to corners that lie on a cut.
    private const int MostCorners = 32;

    private const double SamePlane = 1e-10;

    /// <summary>The columns of one solid, from west to east. They are worked out once, however many others it is compared with.</summary>
    internal sealed class Columns
    {
        internal readonly Top[] Tops;
        internal readonly Extent Extent;

        public Columns(ReadOnlySpan<Triangle> triangles)
        {
            Extent = new Extent(triangles);
            var tops = new List<Top>(triangles.Length);
            foreach (ref readonly var triangle in triangles)
            {
                var normal = triangle.AreaVector;
                // Otherwise it is upright, or at the very bottom: no volume.
                if (Math.Abs(normal.Y) * (triangle.A.Y + triangle.B.Y + triangle.C.Y - 3 * Extent.Ground) >= 1e-12)
                {
                    tops.Add(new Top(triangle, normal));
                }
            }

            tops.Sort(static (one, other) => one.MinX.CompareTo(other.MinX));
            Tops = [.. tops];
        }
    }

    public static double Volume(Columns first, Columns second)
    {
        var ground = Math.Max(first.Extent.Ground, second.Extent.Ground);
        // Borrowed, because the check of a level asks for every two blocks that are close, and new memory each time would stop the whole program now and then.
        var (tops, others, reach) = (ArrayPool<int>.Shared.Rent(first.Tops.Length), ArrayPool<int>.Shared.Rent(second.Tops.Length), ArrayPool<double>.Shared.Rent(second.Tops.Length));
        try
        {
            var count = Reaching(second.Tops, ground, first.Extent, others);
            return count == 0 ? 0 : Volume(first.Tops, tops.AsSpan(0, Reaching(first.Tops, ground, second.Extent, tops)), second.Tops, others.AsSpan(0, count), reach.AsSpan(0, count), ground);
        }
        finally
        {
            ArrayPool<int>.Shared.Return(tops);
            ArrayPool<int>.Shared.Return(others);
            ArrayPool<double>.Shared.Return(reach);
        }
    }

    private static double Volume(Top[] all, ReadOnlySpan<int> tops, Top[] allOthers, ReadOnlySpan<int> others, Span<double> reach, double ground)
    {
        // From west to east. No triangle before the first one that reaches as far as a column in question can be above it.
        var farthest = double.NegativeInfinity;
        for (var i = 0; i < others.Length; i++)
        {
            reach[i] = farthest = Math.Max(farthest, allOthers[others[i]].MaxX);
        }

        var total = 0.0;
        foreach (var index in tops)
        {
            ref readonly var top = ref all[index];
            for (var i = FirstAbove(reach, top.MinX); i < others.Length && allOthers[others[i]].MinX < top.MaxX; i++)
            {
                ref readonly var other = ref allOthers[others[i]];
                if (top.MinX < other.MaxX && top.MinZ < other.MaxZ && other.MinZ < top.MaxZ)
                {
                    total += top.Sign * other.Sign * Shared(top, other, ground);
                }
            }
        }

        // A solid that faces inwards has the opposite signs; the volume is the same.
        return Math.Abs(total);
    }

    /// <summary>The numbers of the columns that can share something with another solid.</summary>
    private static int Reaching(Top[] tops, double ground, in Extent other, Span<int> result)
    {
        var count = 0;
        for (var i = 0; i < tops.Length && tops[i].MinX < other.MaxX; i++)
        {
            ref readonly var top = ref tops[i];
            if (top.MaxY > ground && other.MinX < top.MaxX && top.MinZ < other.MaxZ && other.MinZ < top.MaxZ)
            {
                result[count++] = i;
            }
        }

        return count;
    }

    private static int FirstAbove(ReadOnlySpan<double> reach, double x)
    {
        var (from, to) = (0, reach.Length);
        while (from < to)
        {
            var middle = (from + to) / 2;
            (from, to) = reach[middle] > x ? (from, middle) : (middle + 1, to);
        }

        return from;
    }

    private static double Shared(in Top a, in Top b, double ground)
    {
        Span<Corner> outline = stackalloc Corner[MostCorners], cut = stackalloc Corner[MostCorners];
        outline[0] = new Corner(a.A.X, a.A.Z);
        outline[1] = new Corner(a.B.X, a.B.Z);
        outline[2] = new Corner(a.C.X, a.C.Z);
        var count = 3;
        Span<Double3> sides = [b.A, b.B, b.C, b.A];
        for (var i = 0; i < 3; i++)
        {
            var (from, to) = (sides[i], sides[i + 1]);
            // More than 0 on the inner side: seen from above, all triangles go around the same way.
            var (alongX, alongZ) = (to.X - from.X, to.Z - from.Z);
            count = Cut(outline, count, new Slope(-alongZ, alongX, from.X, from.Z, 0), cut);
            if (count < 3)
            {
                return 0;
            }

            var before = outline;
            outline = cut;
            cut = before;
        }

        // Where one of the triangles is below the ground of the other solid, there is nothing.
        if (a.MinY < ground)
        {
            count = Cut(outline, count, a.Height with { At = a.Height.At - ground }, cut);
            var before = outline;
            outline = cut;
            cut = before;
        }

        if (b.MinY < ground && count >= 3)
        {
            count = Cut(outline, count, b.Height with { At = b.Height.At - ground }, cut);
            var before = outline;
            outline = cut;
            cut = before;
        }

        if (count < 3)
        {
            return 0;
        }

        // How far a is above b.
        var (isAbove, isBelow) = (false, false);
        for (var i = 0; i < count; i++)
        {
            var above = a.Height.Of(outline[i]) - b.Height.Of(outline[i]);
            // In triangles that lie in one plane, rounding alone says which is higher, at each corner another one. That is no line to cut along.
            above = Math.Abs(above) <= SamePlane ? 0 : above;
            outline[i] = outline[i] with { Side = above };
            isAbove |= above > 0;
            isBelow |= above < 0;
        }

        if (!isAbove || !isBelow)
        {
            return Under(outline[..count], isAbove ? b.Height : a.Height, ground);
        }

        var higher = Keep(outline, count, 1, cut);
        var volume = Under(cut[..higher], b.Height, ground);
        var lower = Keep(outline, count, -1, cut);
        return volume + Under(cut[..lower], a.Height, ground);
    }

    /// <summary>The volume between a piece of the plan and a slope above it.</summary>
    private static double Under(ReadOnlySpan<Corner> outline, in Slope height, double ground)
    {
        if (outline.Length < 3)
        {
            return 0;
        }

        var first = outline[0];
        var top = height.Of(first) - ground;
        var (volume, before) = (0.0, height.Of(outline[1]) - ground);
        for (var i = 2; i < outline.Length; i++)
        {
            var (b, c) = (outline[i - 1], outline[i]);
            var next = height.Of(c) - ground;
            volume += ((b.X - first.X) * (c.Z - first.Z) - (b.Z - first.Z) * (c.X - first.X)) * (top + before + next);
            before = next;
        }

        return Math.Abs(volume) / 6;
    }

    private static int Cut(Span<Corner> outline, int count, in Slope inside, Span<Corner> result)
    {
        for (var i = 0; i < count; i++)
        {
            outline[i] = outline[i] with { Side = inside.Of(outline[i]) };
        }

        return Keep(outline, count, 1, result);
    }

    /// <summary>Keeps what is on one side of the line on which <see cref="Corner.Side" /> is 0.</summary>
    private static int Keep(ReadOnlySpan<Corner> outline, int count, int sign, Span<Corner> result)
    {
        var kept = 0;
        var before = outline[count - 1];
        for (var i = 0; i < count; i++)
        {
            var here = outline[i];
            var (from, to) = (before.Side * sign, here.Side * sign);
            if ((from > 0 && to < 0) || (from < 0 && to > 0))
            {
                var part = from / (from - to);
                result[kept++] = new Corner(before.X + (here.X - before.X) * part, before.Z + (here.Z - before.Z) * part);
            }

            if (to >= 0)
            {
                result[kept++] = here;
            }

            before = here;
        }

        return kept;
    }

    /// <summary>A point of the plan.</summary>
    internal readonly record struct Corner(double X, double Z, double Side = 0);

    /// <summary>A number that grows evenly over the plan, such as the height of a triangle.</summary>
    internal readonly record struct Slope(double AlongX, double AlongZ, double FromX, double FromZ, double At)
    {
        public double Of(in Corner corner)
        {
            return At + AlongX * (corner.X - FromX) + AlongZ * (corner.Z - FromZ);
        }
    }

    internal readonly struct Extent
    {
        public readonly double MinX = double.PositiveInfinity, MaxX = double.NegativeInfinity;
        public readonly double MinZ = double.PositiveInfinity, MaxZ = double.NegativeInfinity;
        public readonly double Ground = double.PositiveInfinity;

        public Extent(ReadOnlySpan<Triangle> triangles)
        {
            foreach (ref readonly var triangle in triangles)
            {
                var (a, b, c, _) = triangle;
                (MinX, MaxX) = (Math.Min(MinX, Math.Min(a.X, Math.Min(b.X, c.X))), Math.Max(MaxX, Math.Max(a.X, Math.Max(b.X, c.X))));
                (MinZ, MaxZ) = (Math.Min(MinZ, Math.Min(a.Z, Math.Min(b.Z, c.Z))), Math.Max(MaxZ, Math.Max(a.Z, Math.Max(b.Z, c.Z))));
                Ground = Math.Min(Ground, Math.Min(a.Y, Math.Min(b.Y, c.Y)));
            }
        }
    }

    /// <summary>The triangle on a column, brought into the same winding as all others. What it was is in the sign.</summary>
    internal readonly struct Top
    {
        public readonly Double3 A, B, C;
        public readonly Slope Height;
        public readonly double MinX, MaxX, MinY, MaxY, MinZ, MaxZ;
        public readonly int Sign;

        public Top(in Triangle triangle, Double3 normal)
        {
            // Seen from above x goes to the right and z down, so a face that looks up goes around the other way in x and z.
            (A, B, C) = normal.Y > 0 ? (triangle.A, triangle.C, triangle.B) : (triangle.A, triangle.B, triangle.C);
            Sign = Math.Sign(normal.Y);
            (MinX, MaxX) = (Math.Min(A.X, Math.Min(B.X, C.X)), Math.Max(A.X, Math.Max(B.X, C.X)));
            (MinY, MaxY) = (Math.Min(A.Y, Math.Min(B.Y, C.Y)), Math.Max(A.Y, Math.Max(B.Y, C.Y)));
            (MinZ, MaxZ) = (Math.Min(A.Z, Math.Min(B.Z, C.Z)), Math.Max(A.Z, Math.Max(B.Z, C.Z)));
            Height = new Slope(-normal.X / normal.Y, -normal.Z / normal.Y, A.X, A.Z, A.Y);
        }
    }
}
