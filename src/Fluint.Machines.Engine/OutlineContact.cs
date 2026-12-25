//
// OutlineContact.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Machines.Engine;

/// <summary>A place where two outlines are near each other or touch.</summary>
/// <param name="Gap">How far apart they are there, less than 0 when they are inside each other.</param>
/// <param name="Own">The place on the first outline.</param>
/// <param name="Other">The place on the second.</param>
/// <param name="Looks">Where the first outline looks there, which is straight against the second.</param>
internal readonly record struct NearPlace(double Gap, Double2 Own, Double2 Other, Double2 Looks);

/// <summary>Finds where two outlines touch.</summary>
/// <remarks>
///     Where they are nearest, both look straight at each other. For two bows that is on the line through their middles, and for a bow and a line on the line through the
///     middle of the bow at right angles. Corners are bows without a radius. Two lines can only touch along a piece, and that ends at corners.
/// </remarks>
internal static class OutlineContact
{
    // Farther inside than this it has to be seen whether it is inside at all, or only on the other side of the material.
    private const double Shallow = 1e-5;

    // So deep the first one can be in the second and is still found, as a part of the size of the smaller one.
    private const double Deep = 0.25;

    /// <summary>Finds the places where they are nearest, the nearest first.</summary>
    /// <param name="own">The first outline.</param>
    /// <param name="other">The second.</param>
    /// <param name="cos">How far the first one is turned against the second.</param>
    /// <param name="sin">The same.</param>
    /// <param name="shift">Where the origin of the first one is, seen from the second.</param>
    /// <param name="beyond">Also places that are farther apart than the nearest by this.</param>
    /// <param name="into">Gets the places as the second outline sees them. No more than fit.</param>
    /// <param name="last">Where it was the last time, or null. It is only quicker with it: what is found is the same without. Gets where it is now.</param>
    /// <returns>How many.</returns>
    public static int Find(Outline own, Outline other, double cos, double sin, Double2 shift, double beyond, Span<NearPlace> into, ref (int Own, int Other)? last)
    {
        // What is inside is as far from the surface as it is deep.
        var deep = Math.Min(own.Size, other.Size) * Deep;
        var around = beyond + deep;
        // Two pieces only touch where they look at each other. That leaves out nearly all, and costs less than their distance.
        var turned = Ways.Against(cos, sin);
        var (count, best, limit, most) = (0, double.PositiveInfinity, double.PositiveInfinity, deep);
        (int, int)? place = null;
        if (last is var (before, there))
        {
            // It has hardly moved since then. What is found there says at once what is too far away, so that the rest is quick.
            for (var side = -1; side <= 1; side++)
            {
                Compare(before, (there + side + other.Groups.Length) % other.Groups.Length, into);
            }

            (count, limit, best) = (0, best, double.PositiveInfinity);
        }

        All(into);
        if (count == 0)
        {
            // Deeper in each other than anything that rides on something.
            (limit, most) = (double.PositiveInfinity, double.PositiveInfinity);
            All(into);
        }

        last = place;
        while (count > 0 && into[count - 1].Gap > best + beyond)
        {
            count--;
        }

        return count;

        void All(Span<NearPlace> into)
        {
            for (var i = 0; i < own.Groups.Length; i++)
            {
                for (var j = 0; j < other.Groups.Length; j++)
                {
                    Compare(i, j, into);
                }
            }
        }

        void Compare(int ownGroup, int otherGroup, Span<NearPlace> into)
        {
            ref readonly var group = ref own.Groups[ownGroup];
            ref readonly var there = ref other.Groups[otherGroup];
            if (!group.Facing.Turned(turned).Meets(there.Facing) || IsFar(Placed(group.Center), group.Reach, there.Center, there.Reach, Farthest()))
            {
                return;
            }

            for (var i = group.First; i < group.First + group.Count; i++)
            {
                ref readonly var piece = ref own.Pieces[i];
                var opposite = piece.Facing.Turned(turned);
                if (!opposite.Meets(there.Facing))
                {
                    continue;
                }

                var middle = Placed(piece.Center);
                if (IsFar(middle, piece.Reach, there.Center, there.Reach, Farthest()))
                {
                    continue;
                }

                var placed = piece with { Middle = Placed(piece.Middle), From = Turned(piece.From), To = piece.IsLine ? Placed(piece.To) : Turned(piece.To) };
                for (var j = there.First; j < there.First + there.Count; j++)
                {
                    ref readonly var against = ref other.Pieces[j];
                    if (!opposite.Meets(against.Facing) || IsFar(middle, piece.Reach, against.Center, against.Reach, Farthest()))
                    {
                        continue;
                    }

                    for (var side = 0; side < 2; side++)
                    {
                        if (Between(placed, against, side == 1) is { } found && found.Gap <= best + beyond && found.Gap >= -most && IsReal(found))
                        {
                            place = found.Gap < best ? (ownGroup, otherGroup) : place;
                            Enter(found, into);
                        }
                    }
                }
            }
        }

        double Farthest()
        {
            return Math.Max(Math.Min(best, limit), 0) + around;
        }

        Double2 Turned(Double2 way)
        {
            return new Double2(way.X * cos - way.Y * sin, way.X * sin + way.Y * cos);
        }

        Double2 Placed(Double2 point)
        {
            return Turned(point) + shift;
        }

        // On the far side of a thin wall the two look at each other as well.
        bool IsReal(NearPlace one)
        {
            if (one.Gap > -Math.Max(Shallow, 2 * (own.Bulge + other.Bulge)))
            {
                return true;
            }

            var back = one.Other - shift;
            return other.IsInside(one.Own) && own.IsInside(new Double2(back.X * cos + back.Y * sin, back.Y * cos - back.X * sin));
        }

        void Enter(NearPlace one, Span<NearPlace> into)
        {
            const double same = 1e-7;
            best = Math.Min(best, one.Gap);
            for (var i = 0; i < count; i++)
            {
                // The end of one piece is the beginning of the next.
                if ((into[i].Own - one.Own).Length < same && (into[i].Looks - one.Looks).Length < 1e-6)
                {
                    into[i] = one.Gap < into[i].Gap ? one : into[i];
                    return;
                }
            }

            if (count == into.Length && one.Gap >= into[count - 1].Gap)
            {
                return;
            }

            var at = count < into.Length ? count++ : count - 1;
            for (; at > 0 && into[at - 1].Gap > one.Gap; at--)
            {
                into[at] = into[at - 1];
            }

            into[at] = one;
        }
    }

    private static bool IsFar(Double2 a, double reach, Double2 b, double otherReach, double most)
    {
        var (x, y, all) = (b.X - a.X, b.Y - a.Y, reach + otherReach + most);
        return x * x + y * y > all * all;
    }

    // Two bows can look at each other in two directions.
    private static NearPlace? Between(in OutlinePiece own, in OutlinePiece other, bool isBack)
    {
        if (own.IsLine)
        {
            return isBack || other.IsLine || other.Radius < 0 || OnLine(own, other) is not { } turned ? null
                : new NearPlace(turned.Gap, turned.Other, turned.Own, turned.Looks * -1);
        }

        if (other.IsLine)
        {
            return isBack || own.Radius < 0 ? null : OnLine(other, own);
        }

        if (own.Radius < 0 && other.Radius < 0)
        {
            return null;
        }

        var line = other.Middle - own.Middle;
        var (length, sum) = (line.Length, own.Radius + other.Radius);
        // What lies in a hollow of its own size touches it everywhere.
        var way = length > 1e-12 ? line * ((isBack ? -1 : 1) / length) : own.Turn < other.Turn ? Unit(own.From + own.To, own.From) : Unit(other.From + other.To, other.From) * -1;
        return own.Looks(way) && other.Looks(way * -1)
            ? new NearPlace((isBack ? -length : length) - sum, own.Middle + way * own.Radius, other.Middle - way * other.Radius, way) : null;
    }

    // The place as the bow sees it: it is the first, and the line is the second.
    private static NearPlace? OnLine(in OutlinePiece line, in OutlinePiece bow)
    {
        const double nearly = 1e-9;
        var way = line.From * -1;
        if (!bow.Looks(way))
        {
            return null;
        }

        var place = bow.Middle + way * bow.Radius;
        var (from, along) = (place - line.Middle, line.To - line.Middle);
        var part = Double2.Dot(from, along) / Double2.Dot(along, along);
        if (part < -nearly || part > 1 + nearly)
        {
            return null;
        }

        var gap = Double2.Dot(from, line.From);
        return new NearPlace(gap, place, place + way * gap, way);
    }

    private static Double2 Unit(Double2 way, Double2 otherwise)
    {
        var length = way.Length;
        return length > 1e-9 ? way * (1 / length) : otherwise;
    }
}
