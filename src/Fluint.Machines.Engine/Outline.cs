//
// Outline.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Machines.Engine;

/// <summary>Directions in a plane, as one bit for each 64th of a turn. So it takes a moment to see whether two pieces cannot look at each other.</summary>
internal readonly record struct Ways(ulong Bits)
{
    private const int Count = 64;

    /// <summary>All directions from one on, counter-clockwise. What lies near the end of a 64th also has the next, because <see cref="OutlinePiece.Looks" /> is not strict.</summary>
    public static Ways Between(Double2 from, double turn)
    {
        const double nearly = 1e-6;
        var (first, last) = (Part(Math.Atan2(from.Y, from.X) - nearly), Part(Math.Atan2(from.Y, from.X) + turn + nearly));
        return new Ways(last - first >= Count - 1 ? ulong.MaxValue : BitOperations.RotateLeft((1UL << (last - first + 1)) - 1, first));
    }

    /// <summary>How far something has to be turned so that it looks straight against where it would look without this turn, for <see cref="Turned" />.</summary>
    public static int Against(double cos, double sin)
    {
        return Part(Math.Atan2(-sin, -cos));
    }

    /// <summary>All of them turned by a number of parts and by one more, because an angle is somewhere between two of them.</summary>
    public Ways Turned(int parts)
    {
        return new Ways(BitOperations.RotateLeft(Bits, parts) | BitOperations.RotateLeft(Bits, parts + 1));
    }

    public bool Meets(Ways other)
    {
        return (Bits & other.Bits) != 0;
    }

    public static Ways operator |(Ways a, Ways b)
    {
        return new Ways(a.Bits | b.Bits);
    }

    private static int Part(double angle)
    {
        return (int)Math.Floor(angle * (Count / Math.Tau));
    }
}

/// <summary>
///     A piece of an outline. A bow has the same middle and the same radius all along; a corner is a bow without a radius that looks into all directions between its
///     two sides. So every place on it is its middle and then <see cref="Radius" /> into the direction in which the outline looks there.
/// </summary>
/// <param name="Middle">Of a bow, or where a line begins.</param>
/// <param name="Radius">Of a bow. Less than 0 where the outline bends inwards.</param>
/// <param name="From">The direction in which it looks at one end. For a line that is so everywhere.</param>
/// <param name="To">At the other end, counter-clockwise from <paramref name="From" />. For a line: where that ends.</param>
/// <param name="Turn">How far it is from <paramref name="From" /> to <paramref name="To" />, in radians. -1 for a line.</param>
/// <param name="Center">The middle of a circle around the piece.</param>
/// <param name="Reach">The radius of that circle.</param>
internal readonly record struct OutlinePiece(Double2 Middle, double Radius, Double2 From, Double2 To, double Turn, Double2 Center, double Reach)
{
    public bool IsLine => Turn < 0;

    /// <summary>Roughly into which directions it looks, see <see cref="Ways" />. Never too few.</summary>
    public Ways Facing { get; } = Turn < 0 ? Ways.Between(From, 0) : Ways.Between(From, Turn);

    /// <summary>Whether it looks into a direction somewhere.</summary>
    public bool Looks(Double2 way)
    {
        const double nearly = 1e-9;
        if (Turn >= Math.Tau)
        {
            return true;
        }

        var (after, before) = (Double2.Cross(From, way), Double2.Cross(way, To));
        return Turn <= Math.PI ? after >= -nearly && before >= -nearly && Double2.Dot(From, way) + Double2.Dot(way, To) > 0 || Same(From, way) || Same(To, way)
            : !(Double2.Cross(To, way) > nearly && Double2.Cross(way, From) > nearly);

        static bool Same(Double2 a, Double2 b)
        {
            return Math.Abs(Double2.Cross(a, b)) <= nearly && Double2.Dot(a, b) > 0;
        }
    }

    public static OutlinePiece Line(Double2 from, Double2 to, Double2 looks)
    {
        return new OutlinePiece(from, 0, looks, to, -1, (from + to) * 0.5, (to - from).Length / 2);
    }

    public static OutlinePiece Bow(Double2 middle, double radius, Double2 from, Double2 to)
    {
        var turn = Math.Atan2(Double2.Cross(from, to), Double2.Dot(from, to));
        turn = turn < 0 ? turn + Math.Tau : turn;
        var half = from + to;
        var isSmall = turn < Math.PI - 1e-6 && half.Length > 1e-9;
        // Around the two ends when it is less than half a circle, and around all of it otherwise.
        var center = isSmall ? middle + half * (radius * Math.Cos(turn / 2) / half.Length) : middle;
        return new OutlinePiece(middle, radius, from, to, turn, center, Math.Abs(radius) * (isSmall ? Math.Sin(turn / 2) : 1) + 1e-12
            + (isSmall ? Math.Abs(radius) * (1 - Math.Cos(turn / 2)) : 0));
    }

    public static OutlinePiece Circle(Double2 middle, double radius)
    {
        return new OutlinePiece(middle, radius, new Double2(1, 0), new Double2(1, 0), Math.Tau, middle, Math.Abs(radius));
    }
}

/// <summary>Pieces next to each other.</summary>
/// <param name="First">The first of them.</param>
/// <param name="Count">How many.</param>
/// <param name="Center">The middle of a circle around them.</param>
/// <param name="Reach">The radius of that circle.</param>
/// <param name="Facing">Into which directions any of them looks.</param>
internal readonly record struct OutlineGroup(int First, int Count, Double2 Center, double Reach, Ways Facing);

/// <summary>What one sees of blocks when they are cut by a plane, and round where they are meant to be round.</summary>
/// <remarks>
///     <para>
///         A round block is made of flat sides, and something that rides on it would rattle over each corner. But its corners lie on the true shape, and
///         <see cref="SolidShading" /> knows which of them nobody is meant to see. So where the block is round, the outline here is a smooth curve through the corners: a
///         circle where they lie on one, else a curve that also bends evenly. (<i>A cubic spline with a continuous second derivative, cut into biarcs.</i>) Sides that
///         are flat stay straight, and corners that one sees stay sharp.
///     </para>
///     <para>So it is only made of lines, bows and corners, and where two of them touch each other has a formula, see <see cref="OutlineContact" />.</para>
/// </remarks>
internal sealed class Outline
{
    // Into so many parts each side of something round is divided, with two bows in each.
    private const int Parts = 4;

    // Corners that lie on a circle as exactly as a level can say it, and a whole circle whose corners somebody has written down with four digits.
    private const double OnCircle = 2e-6, OnRoughCircle = 1e-4;

    private const double Shortest = 1e-7;

    private Outline(OutlinePiece[] pieces, OutlineGroup[] groups, Double2[][] around, double bulge)
    {
        (Pieces, Groups, Around, Bulge) = (pieces, groups, around, bulge);
        var middle = groups.Aggregate(new Double2(0, 0), (sum, group) => sum + group.Center) * (1.0 / groups.Length);
        Size = groups.Max(group => (group.Center - middle).Length + group.Reach);
    }

    public OutlinePiece[] Pieces { get; }

    /// <summary>Its pieces in groups, so that most of them need not be looked at.</summary>
    public OutlineGroup[] Groups { get; }

    /// <summary>Points on it, close to each other, for finding out what is inside. One row for each closed line.</summary>
    public Double2[][] Around { get; }

    /// <summary>How far the round shape is away from the flat sides of the block, at most. In metres.</summary>
    public double Bulge { get; }

    /// <summary>The radius of a circle that has all of it inside, in metres.</summary>
    public double Size { get; }

    public bool IsInside(Double2 point)
    {
        var isInside = false;
        foreach (var line in Around)
        {
            isInside ^= PolygonMath.Contains(line, point);
        }

        return isInside;
    }

    /// <summary>Cuts blocks with a plane.</summary>
    /// <param name="blocks">Closed solids and where they are.</param>
    /// <param name="point">On the plane. It becomes the origin of the outline.</param>
    /// <param name="u">In the plane.</param>
    /// <param name="v">In the plane, counter-clockwise from <paramref name="u" />.</param>
    /// <returns>Null when the plane misses all of them.</returns>
    public static Outline? Of(IEnumerable<(Solid Solid, Pose Pose)> blocks, Double3 point, Double3 u, Double3 v)
    {
        var pieces = new List<OutlinePiece>();
        var groups = new List<OutlineGroup>();
        var around = new List<Double2[]>();
        var bulge = 0.0;
        foreach (var (solid, pose) in blocks)
        {
            foreach (var loop in Cut(solid, pose, point, u, v))
            {
                var first = pieces.Count;
                pieces.AddRange(Smooth(loop, ref bulge));
                around.Add(PointsOf(pieces.Skip(first)));
                for (var i = first; i < pieces.Count; i += Parts * 2)
                {
                    var own = pieces.Skip(i).Take(Parts * 2).ToList();
                    var center = own.Aggregate(new Double2(0, 0), (sum, piece) => sum + piece.Center) * (1.0 / own.Count);
                    groups.Add(new OutlineGroup(i, own.Count, center, own.Max(piece => (piece.Center - center).Length + piece.Reach), own.Aggregate(default(Ways), (all, piece) => all | piece.Facing)));
                }
            }
        }

        return pieces.Count == 0 ? null : new Outline([.. pieces], [.. groups], [.. around], bulge);
    }

    // ---------------------------------------------------------------------------------------------------------
    // The cut through a block
    // ---------------------------------------------------------------------------------------------------------

    // A side of the cut: where it begins, whether the block is round there, and whether nobody is meant to see the corner at its beginning.
    private readonly record struct Side(Double2 From, bool IsRound, bool IsSoft);

    private static IEnumerable<Side[]> Cut(Solid solid, Pose pose, Double3 point, Double3 u, Double3 v)
    {
        var normal = Double3.Cross(u, v);
        var heights = new Dictionary<int, double>(solid.Vertices.Length);
        var places = new Dictionary<int, Double3>(solid.Vertices.Length);
        foreach (var vertex in solid.Vertices)
        {
            var place = pose.ToWorld(vertex.Position) - point;
            var height = Double3.Dot(place, normal);
            places.Add(vertex.Id, place);
            // A corner exactly in the plane counts as above it, so that no side is there twice.
            heights.Add(vertex.Id, Math.Abs(height) < 1e-9 ? 1e-9 : height);
        }

        var shading = SolidShading.Of(solid);
        var begins = new Dictionary<SolidEdge, List<int>>();
        var sides = new List<(Double2 From, Double2 To, SolidEdge First, SolidEdge Last, bool IsRound)>();
        var crossed = new List<(double Along, Double2 Place, SolidEdge Edge)>();
        foreach (var face in solid.Faces)
        {
            crossed.Clear();
            var looks = pose.DirectionToWorld(solid.Normal(face));
            // Material is on the left of the outline.
            var way = Double3.Cross(normal, looks);
            for (var i = 0; i < face.Vertices.Length; i++)
            {
                var (a, b) = (face.Vertices[i], face.Vertices[(i + 1) % face.Vertices.Length]);
                if (heights[a] > 0 == heights[b] > 0)
                {
                    continue;
                }

                // From the same end for both faces, so that both find the same place to the last digit.
                var edge = new SolidEdge(a, b);
                var (low, high) = (heights[edge.A], heights[edge.B]);
                var place = places[edge.A] + (places[edge.B] - places[edge.A]) * (low / (low - high));
                if (crossed.FindIndex(one => one.Edge == edge) is var twice and >= 0)
                {
                    crossed.RemoveAt(twice); // The bridge to a hole, which is walked there and back.
                    continue;
                }

                crossed.Add((Double3.Dot(place, way), new Double2(Double3.Dot(place, u), Double3.Dot(place, v)), edge));
            }

            crossed.Sort((a, b) => a.Along.CompareTo(b.Along));
            for (var i = 0; i + 1 < crossed.Count; i += 2)
            {
                if (!begins.TryGetValue(crossed[i].Edge, out var there))
                {
                    begins.Add(crossed[i].Edge, there = []);
                }

                there.Add(sides.Count);
                sides.Add((crossed[i].Place, crossed[i + 1].Place, crossed[i].Edge, crossed[i + 1].Edge, shading?.NormalsOf(face) != null));
            }
        }

        var isUsed = new bool[sides.Count];
        for (var start = 0; start < sides.Count; start++)
        {
            var loop = new List<Side>();
            for (var at = start; at >= 0 && !isUsed[at];)
            {
                isUsed[at] = true;
                var (from, to, first, last, isRound) = sides[at];
                if ((to - from).Length > Shortest)
                {
                    loop.Add(new Side(from, isRound, shading?.IsSoft(first) == true));
                }

                at = begins.TryGetValue(last, out var next) && next.FindIndex(one => !isUsed[one]) is var index and >= 0 ? next[index] : -1;
            }

            if (loop.Count >= 3)
            {
                yield return [.. loop];
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Round where it is round
    // ---------------------------------------------------------------------------------------------------------

    private static List<OutlinePiece> Smooth(Side[] loop, ref double bulge)
    {
        loop = WithFineSides(loop);
        var count = loop.Length;
        var pieces = new List<OutlinePiece>();
        // Where something round begins or ends, or a corner is sharp.
        var start = Enumerable.Range(0, count).FirstOrDefault(i => !(loop[i].IsRound && loop[(i + count - 1) % count].IsRound && loop[i].IsSoft), -1);
        if (start < 0)
        {
            Round([.. loop.Select(side => side.From), loop[0].From], true, null, null, pieces, ref bulge);
        }

        for (var i = 0; i < count && start >= 0;)
        {
            var side = loop[(start + i) % count];
            var next = loop[(start + i + 1) % count];
            if (!side.IsRound)
            {
                pieces.Add(OutlinePiece.Line(side.From, next.From, Right(Unit(next.From - side.From))));
                i++;
                continue;
            }

            var points = new List<Double2> { side.From };
            do
            {
                i++;
                points.Add(loop[(start + i) % count].From);
            } while (i < count && loop[(start + i) % count] is { IsRound: true, IsSoft: true });

            // It goes on from something flat into the same direction, unless one sees the corner.
            var (before, after) = (loop[(start + i - points.Count + 1 + count - 1) % count], loop[(start + i) % count]);
            var from = side.IsSoft && !before.IsRound ? Unit(side.From - before.From) : (Double2?)null;
            var to = after is { IsSoft: true, IsRound: false } ? Unit(loop[(start + i + 1) % count].From - after.From) : (Double2?)null;
            Round([.. points], false, from, to, pieces, ref bulge);
        }

        return Corners(pieces);
    }

    // Where something round bends from outwards to inwards, or has very many sides, two of them look so nearly into the same direction that the shading takes them for
    // flat. They are round all the same when they are no longer than what is beside them and go on into it.
    private static Side[] WithFineSides(Side[] loop)
    {
        const double wider = 1.5, straight = 1e-5;
        var count = loop.Length;
        var ways = Enumerable.Range(0, count).Select(i => loop[(i + 1) % count].From - loop[i].From).ToArray();
        // At the beginning of each side.
        var bends = Enumerable.Range(0, count).Select(i => BendAt(ways[(i + count - 1) % count], ways[i])).ToArray();
        var finest = Math.Acos(SolidShading.Flattest);
        var soft = loop.Select((side, i) => side.IsSoft || bends[i] <= finest).ToArray();
        return [.. loop.Select((side, i) =>
        {
            var (before, after) = ((i + count - 1) % count, (i + 1) % count);
            var isRound = side.IsRound || (soft[i] && soft[after] && Math.Max(bends[i], bends[after]) > straight
                && ways[i].Length <= wider * Math.Max(ways[before].Length, ways[after].Length));
            return side with { IsRound = isRound, IsSoft = soft[i] };
        })];

        static double BendAt(Double2 before, Double2 after)
        {
            return Math.Abs(Math.Atan2(Double2.Cross(before, after), Double2.Dot(before, after)));
        }
    }

    // Between two pieces that do not look into the same direction is a corner. What bends inwards there touches nothing.
    private static List<OutlinePiece> Corners(List<OutlinePiece> pieces)
    {
        var all = new List<OutlinePiece>();
        for (var i = 0; i < pieces.Count; i++)
        {
            all.Add(pieces[i]);
            var (one, next) = (pieces[i], pieces[(i + 1) % pieces.Count]);
            var (_, looks) = EndsOf(one);
            var (place, then) = (EndsOf(next).At, LooksOf(next));
            if (one.Turn < Math.Tau && Double2.Cross(looks.Looks, then) is var bend && (bend > 1e-13 || (bend > -1e-9 && Double2.Dot(looks.Looks, then) < 0)))
            {
                all.Add(OutlinePiece.Bow(place, 0, looks.Looks, then));
            }
        }

        return all;

        static Double2 LooksOf(OutlinePiece piece)
        {
            return piece.IsLine || piece.Radius >= 0 ? piece.From : piece.To;
        }

        // Where it begins, and where it ends. An inward bow is walked from its second direction to its first.
        static (Double2 At, (Double2 At, Double2 Looks) End) EndsOf(OutlinePiece piece)
        {
            return piece.IsLine ? (piece.Middle, (piece.To, piece.From))
                : piece.Radius >= 0 ? (piece.Middle + piece.From * piece.Radius, (piece.Middle + piece.To * piece.Radius, piece.To))
                : (piece.Middle + piece.To * piece.Radius, (piece.Middle + piece.From * piece.Radius, piece.From));
        }
    }

    private static void Round(Double2[] points, bool isClosed, Double2? from, Double2? to, List<OutlinePiece> pieces, ref double bulge)
    {
        var sides = points.Length - 1;
        if (isClosed && CircleOf(points.AsSpan(0, sides), OnRoughCircle) is { } whole)
        {
            pieces.Add(OutlinePiece.Circle(whole.Middle, whole.IsInwards ? -whole.Radius : whole.Radius));
            bulge = Math.Max(bulge, whole.Radius * (1 - Math.Cos(Math.PI / sides)));
            return;
        }

        var bows = BowsIn(points);
        if (isClosed && bows.Count > 0)
        {
            // Begins again where one of them ends, so that none is cut in two.
            var shift = bows[0].Last % sides;
            points = [.. Enumerable.Range(0, sides + 1).Select(i => points[(i + shift) % sides])];
            bows = BowsIn(points);
        }

        // The bows, and curves between them.
        var isWhole = isClosed && bows.Count == 0;
        var (at, comes) = (0, isClosed && bows.Count > 0 && bows[^1].Last == sides ? WayAt(points[sides], bows[^1].Middle, bows[^1].IsInwards) : from);
        foreach (var (first, last, middle, radius, isInwards) in bows)
        {
            var (begin, end) = (Unit(points[first] - middle), Unit(points[last] - middle));
            var (enters, leaves) = (WayAt(points[first], middle, isInwards), WayAt(points[last], middle, isInwards));
            if (first > at)
            {
                Curve(points.AsSpan(at, first - at + 1), false, comes, enters, pieces);
            }

            pieces.Add(isInwards ? OutlinePiece.Bow(middle, -radius, end * -1, begin * -1) : OutlinePiece.Bow(middle, radius, begin, end));
            (at, comes) = (last, leaves);
        }

        if (at < sides)
        {
            Curve(points.AsSpan(at), isWhole, comes, to, pieces);
        }

        for (var i = 0; i < sides; i++)
        {
            // How much a bow over this side rises, from how much the outline bends at its ends.
            var before = i > 0 ? points[i] - points[i - 1] : isClosed ? points[0] - points[sides - 1] : points[1] - points[0];
            var after = i + 2 <= sides ? points[i + 2] - points[i + 1] : isClosed ? points[1] - points[0] : points[sides] - points[sides - 1];
            var bend = Math.Abs(Math.Atan2(Double2.Cross(before, after), Double2.Dot(before, after)));
            bulge = Math.Max(bulge, (points[i + 1] - points[i]).Length * Math.Tan(Math.Min(bend, 2) / 8) / 2);
        }

        // The direction in which one goes along a circle there.
        static Double2 WayAt(Double2 place, Double2 middle, bool isInwards)
        {
            var outwards = Unit(place - middle);
            return isInwards ? new Double2(outwards.Y, -outwards.X) : new Double2(-outwards.Y, outwards.X);
        }
    }

    private static List<(int First, int Last, Double2 Middle, double Radius, bool IsInwards)> BowsIn(Double2[] points)
    {
        const int fewest = 4;
        const double leastBend = 40 * Math.PI / 180;
        var found = new List<(int, int, Double2, double, bool)>();
        for (var first = 0; first + fewest < points.Length;)
        {
            var last = first + fewest;
            (Double2 Middle, double Radius, bool IsInwards)? best = null;
            while (last < points.Length && CircleOf(points.AsSpan(first, last - first + 1), OnCircle) is { } circle)
            {
                (best, last) = (circle, last + 1);
            }

            last--;
            if (best is var (middle, radius, isInwards) && BendOf(points, first, last) > leastBend)
            {
                found.Add((first, last, middle, radius, isInwards));
                first = last;
            }
            else
            {
                first++;
            }
        }

        return found;

        static double BendOf(Double2[] points, int first, int last)
        {
            var bend = 0.0;
            for (var i = first + 1; i < last; i++)
            {
                var (one, next) = (points[i] - points[i - 1], points[i + 1] - points[i]);
                bend += Math.Atan2(Double2.Cross(one, next), Double2.Dot(one, next));
            }

            return Math.Abs(bend);
        }
    }

    // The circle on which all of these are, or null. (Least squares.)
    private static (Double2 Middle, double Radius, bool IsInwards)? CircleOf(ReadOnlySpan<Double2> points, double within)
    {
        var middle = new Double2(0, 0);
        foreach (var point in points)
        {
            middle += point * (1.0 / points.Length);
        }

        double xx = 0, xy = 0, yy = 0, xr = 0, yr = 0, r = 0, around = 0;
        foreach (var point in points)
        {
            var (x, y) = (point.X - middle.X, point.Y - middle.Y);
            var square = x * x + y * y;
            (xx, xy, yy, xr, yr, r) = (xx + x * x, xy + x * y, yy + y * y, xr + x * square, yr + y * square, r + square);
        }

        var determinant = 2 * (xx * yy - xy * xy);
        if (!(determinant > 1e-12 * r * r))
        {
            return null;
        }

        var (a, b) = ((xr * yy - yr * xy) / determinant, (yr * xx - xr * xy) / determinant);
        var radius = Math.Sqrt(r / points.Length + a * a + b * b);
        middle += new Double2(a, b);
        within = Math.Min(within, radius * 2e-3);
        foreach (var point in points)
        {
            if (!(Math.Abs((point - middle).Length - radius) <= within))
            {
                return null;
            }
        }

        for (var i = 1; i + 1 < points.Length; i++)
        {
            around += Double2.Cross(points[i] - points[i - 1], points[i + 1] - points[i]);
        }

        return (middle, radius, around < 0);
    }

    // A curve through the points whose bend also changes evenly.
    private static void Curve(ReadOnlySpan<Double2> points, bool isClosed, Double2? from, Double2? to, List<OutlinePiece> pieces)
    {
        var sides = points.Length - 1;
        if (sides == 1 && (from == null || to == null))
        {
            var way = Unit(points[1] - points[0]);
            pieces.Add(OutlinePiece.Line(points[0], points[1], Right(way)));
            return;
        }

        var lengths = new double[sides];
        var slopes = new Double2[sides];
        for (var i = 0; i < sides; i++)
        {
            lengths[i] = (points[i + 1] - points[i]).Length;
            slopes[i] = (points[i + 1] - points[i]) * (1 / lengths[i]);
        }

        var ways = new Double2[sides + 1];
        ways[0] = from ?? EndOf(slopes[0], slopes[Math.Min(1, sides - 1)], lengths[0], lengths[Math.Min(1, sides - 1)]);
        ways[sides] = to ?? EndOf(slopes[sides - 1], slopes[Math.Max(0, sides - 2)], lengths[sides - 1], lengths[Math.Max(0, sides - 2)]);
        for (var i = 1; i < sides; i++)
        {
            ways[i] = (slopes[i - 1] * lengths[i] + slopes[i] * lengths[i - 1]) * (1 / (lengths[i - 1] + lengths[i]));
        }

        // Each round halves what is wrong at least.
        for (var round = 0; round < 60; round++)
        {
            for (var i = isClosed ? 0 : 1; i < sides; i++)
            {
                var before = (i + sides - 1) % sides;
                var share = lengths[i] / (lengths[before] + lengths[i]);
                ways[i] = (slopes[before] * share + slopes[i] * (1 - share)) * 1.5 - (ways[i == 0 ? sides - 1 : i - 1] * share + ways[i + 1] * (1 - share)) * 0.5;
            }

            ways[sides] = isClosed ? ways[0] : ways[sides];
        }

        for (var i = 0; i < sides; i++)
        {
            var (place, way) = (points[i], Unit(ways[i]));
            for (var k = 1; k <= Parts; k++)
            {
                var t = (double)k / Parts;
                var (nextPlace, nextWay) = k == Parts ? (points[i + 1], Unit(ways[i + 1])) : At(points[i], ways[i], points[i + 1], ways[i + 1], lengths[i], t);
                TwoBows(place, way, nextPlace, nextWay, pieces);
                (place, way) = (nextPlace, nextWay);
            }
        }

        // As a circle through the last three points goes on.
        static Double2 EndOf(Double2 own, Double2 next, double length, double nextLength)
        {
            var bend = Math.Atan2(Double2.Cross(own, next), Double2.Dot(own, next)) * length / (length + nextLength);
            var (sin, cos) = Math.SinCos(-bend);
            return new Double2(own.X * cos - own.Y * sin, own.X * sin + own.Y * cos);
        }

        static (Double2, Double2) At(Double2 a, Double2 wayA, Double2 b, Double2 wayB, double length, double t)
        {
            var (t2, t3) = (t * t, t * t * t);
            return (a * (2 * t3 - 3 * t2 + 1) + wayA * ((t3 - 2 * t2 + t) * length) + b * (3 * t2 - 2 * t3) + wayB * ((t3 - t2) * length),
                Unit((b - a) * ((6 * t - 6 * t2) / length) + wayA * (3 * t2 - 4 * t + 1) + wayB * (3 * t2 - 2 * t)));
        }
    }

    // Two bows that begin and end in these directions and go on into each other. (A biarc.)
    private static void TwoBows(Double2 from, Double2 way, Double2 to, Double2 wayTo, List<OutlinePiece> pieces)
    {
        var line = to - from;
        var (both, square) = (way + wayTo, Double2.Dot(line, line));
        var along = Double2.Dot(line, both);
        var far = square / (along + Math.Sqrt(along * along + 2 * (1 - Double2.Dot(way, wayTo)) * square));
        var between = (from + to + (way - wayTo) * far) * 0.5;
        var half = between - from;
        var wayBetween = Unit(half * (2 * Double2.Dot(half, way) / Double2.Dot(half, half)) - way);
        Add(from, way, between, wayBetween);
        Add(between, wayBetween, to, wayTo);

        void Add(Double2 a, Double2 wayA, Double2 b, Double2 wayB)
        {
            var (chord, left) = (b - a, new Double2(-wayA.Y, wayA.X));
            var rise = Double2.Dot(left, chord);
            if (Math.Abs(Double2.Cross(wayA, wayB)) < 1e-10 || rise == 0)
            {
                pieces.Add(OutlinePiece.Line(a, b, Right(Unit(chord))));
                return;
            }

            var radius = Double2.Dot(chord, chord) / (2 * rise);
            var middle = a + left * radius;
            pieces.Add(radius > 0 ? OutlinePiece.Bow(middle, radius, Right(wayA), Right(wayB)) : OutlinePiece.Bow(middle, radius, Right(wayB), Right(wayA)));
        }
    }

    private static Double2[] PointsOf(IEnumerable<OutlinePiece> pieces)
    {
        const double step = 2 * Math.PI / 180;
        var points = new List<Double2>();
        foreach (var piece in pieces)
        {
            if (piece.IsLine)
            {
                points.Add(piece.Middle);
                continue;
            }

            var count = piece.Radius == 0 ? 1 : (int)Math.Ceiling(piece.Turn / step);
            for (var i = 0; i < count; i++)
            {
                var (sin, cos) = Math.SinCos(piece.Turn * (piece.Radius < 0 ? 1 - (double)i / count : (double)i / count));
                points.Add(piece.Middle + new Double2(piece.From.X * cos - piece.From.Y * sin, piece.From.X * sin + piece.From.Y * cos) * piece.Radius);
            }
        }

        return [.. points];
    }

    private static Double2 Unit(Double2 way)
    {
        return way * (1 / way.Length);
    }

    // Where an outline looks that goes this way with its material on the left.
    private static Double2 Right(Double2 way)
    {
        return new Double2(way.Y, -way.X);
    }
}
