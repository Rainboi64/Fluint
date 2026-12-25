//
// FollowedLine.cs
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

/// <summary>A line in space, and what a flat area passes that is pulled along it: a pipe, a rail, a cornice.</summary>
/// <remarks>
///     At every corner the solid is cut by the plane halfway between both directions (a <i>mitre</i>), and the area is carried on from
///     there straight along the next piece. So all sides are flat, and it never twists around the line.
/// </remarks>
internal sealed class FollowedLine
{
    private const int MostPoints = 1000;

    // Shorter than this, in metres, a side has no length.
    private const double Shortest = 5 * Solid.Tolerance;

    // The cosine of the sharpest corner. Turning back by more than 170 degrees would make a needle.
    private const double Sharpest = -0.985;

    // Between the first piece and the plane of an area that stays where it is: at least 10 degrees.
    private const double LeastSlope = 0.17;

    private readonly Double3[] _points;
    private readonly Double3[] _ways;

    private FollowedLine(Double3[] points, Double3[] ways, bool isClosed)
    {
        (_points, _ways, IsClosed) = (points, ways, isClosed);
    }

    /// <summary>Whether it ends where it begins.</summary>
    public bool IsClosed
    {
        get;
    }

    public Double3 Start => _points[0];

    /// <summary>The direction of the first piece.</summary>
    public Double3 Way => _ways[0];

    /// <param name="path">The points in order. The last can be the first one again, and the line is closed then.</param>
    /// <param name="isClosed">Whether it goes from the last point back to the first.</param>
    public static FollowedLine Of(IReadOnlyList<Vector3> path, bool isClosed)
    {
        if (path.Count > MostPoints)
        {
            throw new LevelEditException("too_many", $"The line has {path.Count} points.", $"Use at most {MostPoints}.");
        }

        if (!path.All(PulledOutline.IsPlace))
        {
            throw new LevelEditException("out_of_range", "A point of the line is not a place.", "Use metres as [x, y, z].");
        }

        var points = new List<Double3>();
        foreach (Double3 point in path)
        {
            if (points.Count == 0 || (point - points[^1]).Length >= Shortest)
            {
                points.Add(point);
            }
        }

        if (points.Count > 2 && (points[^1] - points[0]).Length < Shortest)
        {
            isClosed = true;
            points.RemoveAt(points.Count - 1);
        }

        // Points on a straight piece say nothing. The ends of an open line stay.
        for (var i = isClosed ? 0 : 1; i < points.Count - (isClosed ? 0 : 1) && points.Count > 2;)
        {
            var (into, on) = (points[i] - points[(i + points.Count - 1) % points.Count], points[(i + 1) % points.Count] - points[i]);
            if (Double3.Dot(into, on) > 0 && Double3.Cross((into + on).Normalized(), into).Length < Solid.Tolerance / 4)
            {
                points.RemoveAt(i);
                i = Math.Max(i - 1, isClosed ? 0 : 1);
            }
            else
            {
                i++;
            }
        }

        if (points.Count < (isClosed ? 3 : 2))
        {
            throw new LevelEditException("no_line", isClosed ? "A closed line needs three points that are not on one line." : "The line has no length.", "Give more points, in metres as [x, y, z].");
        }

        var ways = Enumerable.Range(0, isClosed ? points.Count : points.Count - 1).Select(i => (points[(i + 1) % points.Count] - points[i]).Normalized()).ToArray();
        for (var i = isClosed ? 0 : 1; i < ways.Length; i++)
        {
            if (Double3.Dot(ways[(i + ways.Length - 1) % ways.Length], ways[i]) < Sharpest)
            {
                throw new LevelEditException("turns_back", $"The line turns straight back at {Named(points[i])}.", "Turn by at most 170 degrees at one point. Two corners, or a bend, get further.");
            }
        }

        return new FollowedLine([.. points], ways, isClosed);
    }

    /// <summary>What is to the right and up at the beginning for whoever goes along the line, so that up is up on every level piece.</summary>
    public (Double3 Right, Double3 Up) Frame()
    {
        Double3 up = new(0, 1, 0);
        if (Math.Abs(Way.Y) > 0.99999)
        {
            // It begins upright. Up is what becomes up after the first corner.
            var level = _ways.Select(way => new Double3(way.X, 0, way.Z)).FirstOrDefault(way => way.Length > 1e-3);
            up = level == default ? new Double3(0, 0, -1) : level.Normalized() * -Math.Sign(Way.Y);
        }

        var right = Double3.Cross(Way, up).Normalized();
        return (right, Double3.Cross(right, Way));
    }

    /// <summary>Puts an area at the beginning of the line and square to it. What was up when it was drawn is up.</summary>
    /// <param name="profile">The area.</param>
    /// <param name="on">The point of it that runs on the line.</param>
    public Profile Stand(Profile profile, Double3 on)
    {
        var (right, up) = Profile.Axes(profile.Normal);
        var (newRight, newUp) = Frame();
        var result = profile with
        {
            Loops = [.. profile.Loops.Select(loop => Array.ConvertAll(loop, point => Start + newRight * Double3.Dot(point - on, right) + newUp * Double3.Dot(point - on, up)))],
            Normal = Double3.Cross(newRight, newUp) * Math.Sign(Double3.Dot(profile.Normal, Double3.Cross(right, up)))
        };
        return result;
    }

    /// <param name="profile">What is pulled along, where it begins.</param>
    /// <param name="material">For all faces.</param>
    /// <param name="triangulator">For finding out whether it meets itself.</param>
    /// <param name="size">The size of the area in one number, such as a radius, when it has one. It is used to say what would fit.</param>
    public Solid Pull(Profile profile, string material, ISolidTriangulator triangulator, double? size = null)
    {
        var slope = Double3.Dot(profile.Normal, Way);
        if (Math.Abs(slope) < LeastSlope)
        {
            throw new LevelEditException("in_plane", "The line begins in the plane of the outline, so nothing would come out of it.", "Let it leave the outline at an angle, or leave out \"stay\": the outline is then turned to the line.");
        }

        // The corners have to be counter-clockwise seen from where it goes.
        profile = slope > 0 ? profile : profile.Reversed();
        var counts = profile.Loops.Select(loop => loop.Length).ToList();
        var here = profile.Loops.SelectMany(loop => loop).ToArray();
        if (IsClosed)
        {
            // It begins at the cut of the first corner, which is also the last.
            here = Array.ConvertAll(here, point => point + Way * Travel(point, _points[0], CutAt(0), Way));
        }

        var rings = new List<Double3[]> { here };
        var most = double.PositiveInfinity;
        (double Missing, Double3 At) worst = default;
        for (var i = 0; i < _ways.Length; i++)
        {
            var (at, cut, way) = (_points[(i + 1) % _points.Length], CutAt(i + 1), _ways[i]);
            var length = (at - _points[i]).Length;
            var next = new Double3[here.Length];
            for (var corner = 0; corner < here.Length; corner++)
            {
                var travel = Travel(here[corner], at, cut, way);
                next[corner] = here[corner] + way * travel;
                most = travel < length ? Math.Min(most, (length - Shortest) / (length - travel)) : most;
                if (travel < Shortest && Shortest - travel > worst.Missing)
                {
                    // Of the two ends of the piece, the one with the sharper corner is to blame.
                    var isBefore = i > 0 && (i + 1 == _ways.Length && !IsClosed || Double3.Dot(_ways[i - 1], way) < Double3.Dot(way, _ways[(i + 1) % _ways.Length]));
                    worst = (Shortest - travel, isBefore ? _points[i] : at);
                }
            }

            rings.Add(next);
            here = next;
        }

        if (worst.Missing > 0)
        {
            var fits = size is { } now ? FormattableString.Invariant($"At most {Math.Floor(now * most * 1000) / 1000:0.###} m fits here. ")
                : FormattableString.Invariant($"It would fit at {Math.Floor(most * 100):0} % of its size. ");
            throw new LevelEditException("too_tight", $"The line bends too tightly at {Named(worst.At)} for something this wide.", fits + "Or make the bend wider and the pieces longer.");
        }

        var shift = 0;
        if (IsClosed)
        {
            shift = ShiftOf(rings[0], rings[^1], counts);
            rings.RemoveAt(rings.Count - 1);
        }

        return Build(rings, counts, shift, profile, material, triangulator);
    }

    // The normal of the plane that ends a piece: halfway to the next one, or straight across at the end.
    private Double3 CutAt(int point)
    {
        return !IsClosed && point == _points.Length - 1 ? _ways[^1] : (_ways[(point + _ways.Length - 1) % _ways.Length] + _ways[point % _ways.Length]).Normalized();
    }

    private static double Travel(Double3 from, Double3 at, Double3 cut, Double3 way)
    {
        return Double3.Dot(at - from, cut) / Double3.Dot(way, cut);
    }

    // Around a line that leaves its plane an area can come back turned. It still fits when it looks the same then, as a square after a quarter turn.
    private static int ShiftOf(Double3[] first, Double3[] last, List<int> counts)
    {
        const double same = 1e-3;
        for (var shift = 0; shift < (counts.Count == 1 ? first.Length : 1); shift++)
        {
            if (Enumerable.Range(0, first.Length).All(i => (last[i] - first[(i + shift) % first.Length]).Length < same))
            {
                return shift;
            }
        }

        throw new LevelEditException("comes_back_turned", "This closed line does not stay in one plane, and the outline would come back turned to where it began.",
            "Leave a gap, keep the line in one plane, or use an outline that looks the same after the turn.");
    }

    private Solid Build(List<Double3[]> rings, List<int> counts, int shift, Profile profile, string material, ISolidTriangulator triangulator)
    {
        var builder = new SolidBuilder { Material = material };
        var ids = rings.ConvertAll(ring => Array.ConvertAll(ring, builder.AddVertex));
        if (IsClosed)
        {
            ids.Add([.. Enumerable.Range(0, ids[0].Length).Select(i => ids[0][(i + shift) % ids[0].Length])]);
        }

        var pieces = new List<int[]>();
        for (var piece = 0; piece + 1 < ids.Count; piece++)
        {
            var (near, far, faces) = (ids[piece], ids[piece + 1], new List<int>());
            foreach (var loop in LoopsOf(Enumerable.Range(0, near.Length)))
            {
                faces.AddRange(FaceRegions.EdgesOf(loop).Select(edge => builder.AddFace([near[edge.From], near[edge.To], far[edge.To], far[edge.From]], material, profile.Mapping)));
            }

            pieces.Add([.. faces]);
        }

        if (!IsClosed)
        {
            pieces[0] = [.. pieces[0], builder.AddFace([.. EndOf(0, profile.Normal).AsEnumerable().Reverse()], material, profile.Mapping)];
            pieces[^1] = [.. pieces[^1], builder.AddFace([.. EndOf(ids.Count - 1, _ways[^1])], material, profile.Mapping)];
        }

        var solid = builder.Build();
        CheckApart(solid, pieces, rings, counts, profile.Normal, triangulator);
        return solid;

        List<int> EndOf(int ring, Double3 normal)
        {
            var loops = LoopsOf(ids[ring]);
            return FaceRegions.Join(loops[0], loops.Skip(1), ids[ring].Zip(rings[ring]).ToDictionary(pair => pair.First, pair => pair.Second), normal);
        }

        List<IReadOnlyList<int>> LoopsOf(IEnumerable<int> ring)
        {
            var (loops, all, start) = (new List<IReadOnlyList<int>>(), ring.ToArray(), 0);
            foreach (var count in counts)
            {
                loops.Add(all[start..(start + count)]);
                start += count;
            }

            return loops;
        }
    }

    // Neighbouring pieces are on both sides of the cut between them. Only others can meet.
    private void CheckApart(Solid solid, List<int[]> pieces, List<Double3[]> rings, List<int> counts, Double3 first, ISolidTriangulator triangulator)
    {
        var boxes = pieces.Select((_, i) => LevelBounds.Around(rings[i].Concat(rings[(i + 1) % rings.Count]).Select(point => point.ToVector3()))!.Value)
            .Select(box => new LevelBounds(box.Min - new Vector3(1e-3f, 1e-3f, 1e-3f), box.Max + new Vector3(1e-3f, 1e-3f, 1e-3f))).ToList();
        for (var i = 0; i < pieces.Count; i++)
        {
            for (var j = i + 2; j < pieces.Count; j++)
            {
                if ((IsClosed && i == 0 && j == pieces.Count - 1) || !boxes[i].Overlaps(boxes[j]))
                {
                    continue;
                }

                if (Gap(i, j) < 1e-3 || SurfaceCrossings.Meet(solid, pieces[i], pieces[j], triangulator) || IsAgainst(i, j) || IsAgainst(j, i))
                {
                    throw new LevelEditException("crosses_itself", $"It would touch or go through itself near {Named((_points[i] + _points[(i + 1) % _points.Length]) / 2)}.",
                        "Make it thinner, or keep the parts of the line further apart.");
                }
            }
        }

        // Whether a side of one piece has the other right in front of it. Two ducts of one height can touch without an edge that goes
        // through the inside of a side.
        bool IsAgainst(int one, int other)
        {
            return pieces[one].Any(id =>
            {
                var face = solid.Face(id);
                var (corners, front) = (solid.Corners(face), solid.Normal(face) * Shortest);
                return triangulator.Triangulate(solid, face).Chunk(3).Any(three => IsInside(other, (corners[three[0]] + corners[three[1]] + corners[three[2]]) * (1 / 3.0) + front));
            });
        }

        bool IsInside(int piece, Double3 point)
        {
            var (near, far, way) = (rings[piece], rings[(piece + 1) % rings.Count], _ways[piece]);
            if (Double3.Dot(point - near[0], piece == 0 && !IsClosed ? first : CutAt(piece)) <= 0 || Double3.Dot(point - far[0], CutAt(piece + 1)) >= 0)
            {
                return false;
            }

            var right = Double3.Cross(way, Math.Abs(way.Y) < 0.9 ? new Double3(0, 1, 0) : new Double3(1, 0, 0)).Normalized();
            var up = Double3.Cross(right, way);
            var (isInside, start) = (false, 0);
            foreach (var count in counts)
            {
                for (var i = 0; i < count; i++)
                {
                    var (a, b) = (near[start + i] - point, near[start + (i + 1) % count] - point);
                    var (from, to) = (Double3.Dot(a, up), Double3.Dot(b, up));
                    if (from > 0 != to > 0 && Double3.Dot(a, right) + (Double3.Dot(b, right) - Double3.Dot(a, right)) * from / (from - to) > 0)
                    {
                        isInside = !isInside;
                    }
                }

                start += count;
            }

            return isInside;
        }
    }

    // How close two pieces of the line itself come.
    private double Gap(int one, int other)
    {
        var (a, b) = (_points[one], _points[other]);
        var (u, v, w) = (_points[(one + 1) % _points.Length] - a, _points[(other + 1) % _points.Length] - b, a - b);
        var (uu, uv, vv, uw, vw) = (u.LengthSquared, Double3.Dot(u, v), v.LengthSquared, Double3.Dot(u, w), Double3.Dot(v, w));
        var square = uu * vv - uv * uv;
        var s = square < 1e-12 * uu * vv ? 0 : Math.Clamp((uv * vw - vv * uw) / square, 0, 1);
        var t = (uv * s + vw) / vv;
        if (t is < 0 or > 1)
        {
            t = Math.Clamp(t, 0, 1);
            s = Math.Clamp((uv * t - uw) / uu, 0, 1);
        }

        return (w + u * s - v * t).Length;
    }

    private static string Named(Double3 point)
    {
        return FormattableString.Invariant($"[{point.X:0.##}, {point.Y:0.##}, {point.Z:0.##}]");
    }
}
