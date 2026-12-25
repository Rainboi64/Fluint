//
// EdgeRounding.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Levels.Operations.Geometry;

/// <summary>Some edges of one solid, looked at once, and built with as many sizes as somebody wants to try.</summary>
/// <remarks>
///     <para>
///         <b>How it works.</b> Every edge becomes a strip of faces between two lines, one on each face beside it, where the ball touches. All
///         points on old faces lie in their planes and all points on old edges on these, so a flat face stays flat and only gets another outline.
///         What happens at the ends of the edges is decided corner by corner, by going once around it (<see cref="Turn" />):
///     </para>
///     <list type="bullet">
///         <item>One round edge that ends at a face: the face is cut off along the curve. Where there is no such face, a small wall stops the edge.</item>
///         <item>Two round edges: they meet in a mitre and share the curve.</item>
///         <item>Three and more: <see cref="RoundedCorner" /> fills the hole.</item>
///     </list>
///     <para>
///         <b>When it fits.</b> With one step the same surface is as simple as it gets, and with more steps it never leaves the space between that
///         and the old one. So every size is checked with one step: no line on an old face may have turned around, no outline crosses itself, and
///         the surface does not go through itself. Points that have come together become one, so an edge can also use up a face completely.
///     </para>
/// </remarks>
internal sealed class EdgeRounding
{
    // In metres. Below that, points would come together that should not.
    public const double Smallest = 0.001;

    // In radians: less than that is no edge, and more is a blade.
    private const double Flat = 0.002, Sharpest = 3.05;

    // Between the edges of a face, in radians. A line that is nearly the other one's continuation is met too far away, or never.
    private const double Straight = 0.5;

    private readonly Dictionary<SolidEdge, Strip> _strips = [];
    private readonly Dictionary<int, Turn> _turns = [];
    private readonly List<Outline> _outlines = [];
    private readonly Dictionary<int, Double3> _normals;
    private readonly Dictionary<int, double> _areas;
    private readonly Dictionary<int, int> _indexOf;
    private readonly Solid _solid;

    /// <exception cref="LevelEditException">Some of the edges cannot be rounded.</exception>
    public EdgeRounding(Solid solid, IReadOnlyCollection<SolidEdge> edges)
    {
        _solid = solid;
        _indexOf = solid.Vertices.Select((vertex, i) => (vertex.Id, i)).ToDictionary(pair => pair.Id, pair => pair.i);
        var areas = solid.Faces.ToDictionary(face => face.Id, face => PolygonMath.AreaVector(solid.Corners(face)));
        _normals = areas.ToDictionary(pair => pair.Key, pair => pair.Value.Normalized());
        _areas = areas.ToDictionary(pair => pair.Key, pair => pair.Value.Length);
        var sides = new Dictionary<(int From, int To), (Outline Outline, int At)>();
        var several = new HashSet<(int, int)>();
        foreach (var face in solid.Faces)
        {
            foreach (var loop in solid.Loops(face))
            {
                var outline = new Outline(face, loop);
                _outlines.Add(outline);
                for (var i = 0; i < loop.Length; i++)
                {
                    if (!sides.TryAdd((loop[i], loop[(i + 1) % loop.Length]), (outline, i)))
                    {
                        several.Add((loop[i], loop[(i + 1) % loop.Length]));
                    }
                }
            }
        }

        foreach (var edge in edges.Distinct().Order())
        {
            if (!sides.TryGetValue((edge.A, edge.B), out var left) || !sides.TryGetValue((edge.B, edge.A), out var right)
                || several.Contains((edge.A, edge.B)) || several.Contains((edge.B, edge.A)))
            {
                throw new LevelEditException("open_edge", $"The edge {edge} does not have one face on each side, so it cannot be round.", "Close the block there first.");
            }

            var (one, two) = (_normals[left.Outline.Face.Id], _normals[right.Outline.Face.Id]);
            var along = At(edge.B) - At(edge.A);
            var cross = Double3.Cross(one, two);
            var bend = Math.Atan2(cross.Length, Double3.Dot(one, two));
            if (bend < Flat)
            {
                continue;
            }

            if (bend > Sharpest)
            {
                throw new LevelEditException("too_sharp", $"The faces beside the edge {edge} nearly lie on each other, and nothing round fits between them.", "Leave this edge out.");
            }

            _strips.Add(edge, new Strip(_strips.Count, edge, left.Outline.Face, right.Outline.Face, bend, Double3.Dot(cross, along) > 0));
        }

        if (_strips.Count == 0)
        {
            throw new LevelEditException("flat_edge", "There is no edge to round: the faces beside it lie in one plane.", "Choose an edge where the surface bends.");
        }

        var uses = _outlines.SelectMany(outline => outline.Corners).GroupBy(corner => corner).ToDictionary(group => group.Key, group => group.Count());
        foreach (var corner in _strips.Keys.SelectMany(edge => new[] { edge.A, edge.B }).Distinct())
        {
            _turns.Add(corner, Around(corner, sides, uses[corner]));
        }
    }

    private Double3 At(int vertex)
    {
        return _solid.Position(vertex);
    }

    // Once around a corner, counter-clockwise seen from outside: an edge, the face behind it, the next edge.
    private Turn Around(int corner, Dictionary<(int From, int To), (Outline Outline, int At)> sides, int faces)
    {
        var start = _strips.Keys.First(edge => edge.A == corner || edge.B == corner);
        var first = start.A == corner ? start.B : start.A;
        var spokes = new List<Spoke>();
        var to = first;
        do
        {
            if (!sides.TryGetValue((corner, to), out var side) || spokes.Count == faces)
            {
                throw new LevelEditException("open_edge", $"The block is open or touches itself at the corner {corner}, so its edges cannot be round there.", "Close the block there first.");
            }

            var way = (At(to) - At(corner)).Normalized();
            var normal = _normals[side.Outline.Face.Id];
            var loop = side.Outline.Corners;
            var next = loop[(side.At + loop.Length - 1) % loop.Length];
            var nextWay = (At(next) - At(corner)).Normalized();
            var angle = Math.Atan2(Double3.Dot(normal, Double3.Cross(way, nextWay)), Double3.Dot(way, nextWay));
            spokes.Add(new Spoke(way, _strips.GetValueOrDefault(new SolidEdge(corner, to)), side.Outline, side.At, normal, angle < 0 ? angle + 2 * Math.PI : angle));
            to = next;
        } while (to != first);

        return spokes.Count == faces ? new Turn(corner, [.. spokes])
            : throw new LevelEditException("open_edge", $"The block touches itself at the corner {corner}, so its edges cannot be round there.", "Pull the parts that touch a little apart first.");
    }

    // ---------------------------------------------------------------------------------------------------------
    // Trying sizes
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Whether a size fits.</summary>
    public bool Fits(double size, ISolidTriangulator triangulator)
    {
        return Bevel(size) is { } bevel && IsApart(bevel, triangulator);
    }

    /// <summary>The largest size that fits and is not above a limit, or null when none does.</summary>
    public double? Largest(double limit, ISolidTriangulator triangulator)
    {
        // What the outlines say is quick to see. The rest nearly always agrees.
        var size = Search(limit, 40, candidate => Bevel(candidate) != null);
        if (size is { } found && Fits(found, triangulator))
        {
            return Neat(found);
        }

        return size == null ? null : Search(size.Value, 14, candidate => Fits(candidate, triangulator)) is { } less ? Neat(less) : null;

        // Half of a width of 1 m is 0.5 and not 0.499998.
        double Neat(double value)
        {
            foreach (var digits in (int[])[2, 3, 4])
            {
                var neat = Math.Round(value, digits);
                if (Math.Abs(neat - value) < 2 * Solid.Tolerance && neat <= limit && Fits(neat, triangulator))
                {
                    return neat;
                }
            }

            var lower = Math.Floor(value * 1000) / 1000;
            return lower >= Smallest && Fits(lower, triangulator) ? lower : value;
        }

        static double? Search(double most, int tries, Predicate<double> fits)
        {
            if (most < Smallest || !fits(Smallest))
            {
                return null;
            }

            var (yes, no) = (Smallest, most);
            for (var i = 0; i < tries && no - yes > 1e-6; i++)
            {
                var middle = (yes + no) / 2;
                (yes, no) = fits(middle) ? (middle, no) : (yes, middle);
            }

            return yes;
        }
    }

    private Solid? Bevel(double size)
    {
        var build = new Build(this, size, 1, null);
        return build.HasRoom() ? build.Finish() : null;
    }

    private bool IsApart(Solid after, ISolidTriangulator triangulator)
    {
        var changed = SurfaceCrossings.Changed(_solid, after);
        var crossings = SurfaceCrossings.Count(after, changed, triangulator);
        return crossings == 0 || crossings <= SurfaceCrossings.Count(_solid, _strips.Keys.SelectMany(edge => new[] { edge.A, edge.B }).ToHashSet(), triangulator);
    }

    /// <summary>The solid with round edges, or null when that did not work.</summary>
    public Solid? Make(double size, int steps, string? material)
    {
        // Parts of a circle that are too short would become one point.
        var shortest = _strips.Values.Min(strip => size * strip.Bend / steps);
        return shortest < 2 * Solid.Tolerance
            ? throw new LevelEditException("too_many_steps", $"{steps} steps are too many for something this small.", $"Use {Math.Max(1, (int)(steps * shortest / (2 * Solid.Tolerance)))} or fewer.")
            : new Build(this, size, steps, material).Finish();
    }

    // ---------------------------------------------------------------------------------------------------------

    /// <summary>One round edge. Seen along it from its first corner to the second, the left face is on the left.</summary>
    /// <param name="Bend">How far the surface turns there, in radians.</param>
    /// <param name="IsOuter">Whether the block sticks out there.</param>
    private sealed record Strip(int Number, SolidEdge Edge, SolidFace Left, SolidFace Right, double Bend, bool IsOuter);

    /// <summary>One outline of an old face: the one around it or that of a hole.</summary>
    private sealed record Outline(SolidFace Face, IReadOnlyList<int> Loop)
    {
        public int[] Corners
        {
            get;
        } = [.. Loop];
    }

    /// <summary>An edge that leaves a corner, and the face behind it, up to the next edge.</summary>
    /// <param name="Way">Where the edge goes, with length 1.</param>
    /// <param name="Strip">Null when the edge stays.</param>
    /// <param name="Outline">Of the face.</param>
    /// <param name="Place">Which of its corners this is.</param>
    /// <param name="Normal">Of the face.</param>
    /// <param name="Angle">From this edge to the next one through the face, up to a whole turn.</param>
    private sealed record Spoke(Double3 Way, Strip? Strip, Outline Outline, int Place, Double3 Normal, double Angle);

    private sealed record Turn(int Corner, Spoke[] Spokes);

    /// <summary>A new face, before points that came together are one.</summary>
    private readonly record struct NewFace(int[] Corners, SolidFace Like, int Smooth);

    /// <summary>One size and number of steps.</summary>
    private sealed class Build
    {
        private readonly EdgeRounding _of;
        private readonly double _size;
        private readonly int _steps;
        private readonly string? _material;
        private readonly List<Double3> _points;
        private readonly int _old;
        private readonly Dictionary<(Outline, int), int[]> _corners = [];
        private readonly Dictionary<(Strip, int Corner), int[]> _ends = [];
        private readonly List<NewFace> _faces = [];
        private readonly int[] _marks;

        public Build(EdgeRounding of, double size, int steps, string? material)
        {
            (_of, _size, _steps, _material) = (of, size, steps, material);
            _points = [.. of._solid.Vertices.Select(vertex => (Double3)vertex.Position)];
            _old = _points.Count;
            _marks = steps == 1 ? new int[of._strips.Count] : MarksOf();
            foreach (var turn in of._turns.Values)
            {
                Close(turn);
            }

            foreach (var strip in of._strips.Values)
            {
                // Both ends are seen from their own corner, so they run in opposite directions.
                var (from, to) = (_ends[(strip, strip.Edge.A)], _ends[(strip, strip.Edge.B)]);
                var like = LikeOf([strip]);
                for (var i = 0; i < steps; i++)
                {
                    var smooth = steps == 1 ? 0 : _marks[strip.Number] | (i == 0 ? strip.Right.Smooth : 0) | (i == steps - 1 ? strip.Left.Smooth : 0);
                    _faces.Add(new NewFace([from[i], to[steps - i], to[steps - i - 1], from[i + 1]], like, smooth));
                }
            }
        }

        private double SetbackOf(Strip strip)
        {
            return _size * Math.Tan(strip.Bend / 2);
        }

        private int Add(Double3 point)
        {
            _points.Add(point);
            return _points.Count - 1;
        }

        // The larger face has the say, so that a rounded table top is still made of wood at its rim.
        private SolidFace LikeOf(IEnumerable<Strip> strips)
        {
            return strips.SelectMany(strip => new[] { strip.Left, strip.Right }).OrderByDescending(face => Math.Round(_of._areas[face.Id], 4)).ThenBy(face => face.Id).First();
        }

        // -----------------------------------------------------------------------------------------------------
        // A corner
        // -----------------------------------------------------------------------------------------------------

        private void Close(Turn turn)
        {
            var spokes = turn.Spokes;
            var count = spokes.Length;
            var place = _of.At(turn.Corner);
            var round = Enumerable.Range(0, count).Where(i => spokes[i].Strip != null).ToArray();

            // Flat edges between two round ones, as an inset leaves them, end where the lines beside the round ones meet.
            var joined = new int?[count];
            for (var i = 0; i < round.Length && round.Length > 1; i++)
            {
                var (one, other) = (round[i], round[(i + 1) % round.Length]);
                if (FlatBetween(spokes, one, other) is { } angle)
                {
                    var meeting = Add(Between(place, spokes[one] with { Angle = angle }, spokes[other].Way, SetbackOf(spokes[one].Strip!), SetbackOf(spokes[other].Strip!)));
                    for (var j = one; j != other; j = (j + 1) % count)
                    {
                        joined[j] = meeting;
                    }
                }
            }

            // Then, how far away the lines on the faces meet the edges that stay: seen from the face before the edge, and from the one behind it.
            var (before, behind) = (new double?[count], new double?[count]);
            var (feet, feetNext) = (new int?[count], new int?[count]);
            for (var i = 0; i < count; i++)
            {
                var (one, next) = (spokes[i], (i + 1) % count);
                var canMeet = count > 2 && one.Angle > 0.05 && one.Angle < Math.PI - Straight;
                if (one.Strip is { } strip && spokes[next].Strip == null)
                {
                    if (canMeet)
                    {
                        before[next] = SetbackOf(strip) / Math.Sin(one.Angle);
                    }
                    else
                    {
                        feet[i] = Add(place + Double3.Cross(one.Normal, one.Way) * SetbackOf(strip));
                    }
                }
                else if (one.Strip == null && spokes[next].Strip is { } other)
                {
                    if (canMeet)
                    {
                        behind[i] = SetbackOf(other) / Math.Sin(one.Angle);
                    }
                    else
                    {
                        feetNext[i] = Add(place + Double3.Cross(spokes[next].Way, one.Normal) * SetbackOf(other));
                    }
                }
            }

            var isCapped = round.Length == 1 && count == 3 && before[(round[0] + 1) % count] != null && behind[(round[0] + 2) % count] != null;
            var on = new (int Before, int Behind, bool IsBeforeFurther)[count];
            for (var i = 0; i < count; i++)
            {
                if (spokes[i].Strip != null)
                {
                    continue;
                }

                var (a, b) = Distances(i);
                var near = a == 0 ? _of._indexOf[turn.Corner] : Add(place + spokes[i].Way * a);
                on[i] = (near, a == b ? near : b == 0 ? _of._indexOf[turn.Corner] : Add(place + spokes[i].Way * b), a > b);
            }

            // And the points of every face at this corner, from its edge to the next.
            var all = new int[count][];
            for (var i = 0; i < count; i++)
            {
                all[i] = PointsOf(i);
            }

            Close(turn, round, all, isCapped);
            for (var i = 0; i < count; i++)
            {
                _corners.Add((spokes[i].Outline, spokes[i].Place), [.. all[i].Reverse()]);
            }

            return;

            (double Before, double Behind) Distances(int i)
            {
                var isAlone = round.Length == 1 && !isCapped;
                switch (before[i], behind[i])
                {
                    case ({ } a, { } b):
                        // Two that meet the edge at nearly the same place do meet there. Others are joined by the corner between them.
                        return Math.Abs(a - b) <= 0.1 * Math.Max(a, b) ? ((a + b) / 2, (a + b) / 2) : (a, b);
                    case ({ } a, null):
                        return (a, isAlone ? 0 : a);
                    case (null, { } b):
                        return (isAlone ? 0 : b, b);
                    default:
                        var isBetween = spokes[(i + 1) % count].Strip != null && spokes[(i + count - 1) % count].Strip != null;
                        var middle = isAlone || isBetween ? 0 : round.Average(k => SetbackOf(spokes[k].Strip!));
                        return (middle, middle);
                }
            }

            int[] PointsOf(int i)
            {
                if (joined[i] is { } meeting)
                {
                    return [meeting];
                }

                var next = (i + 1) % count;
                var points = new List<int>();
                Take(feet[i]);
                if (spokes[i].Strip == null)
                {
                    Take(on[i].IsBeforeFurther ? on[i].Before : null);
                    Take(on[i].Behind);
                }

                if (spokes[next].Strip == null)
                {
                    Take(on[next].Before);
                    Take(on[next].IsBeforeFurther ? null : on[next].Behind);
                }

                Take(feetNext[i]);
                return [.. points];

                void Take(int? point)
                {
                    if (point is { } there && (points.Count == 0 || points[^1] != there))
                    {
                        points.Add(there);
                    }
                }
            }
        }

        /// <summary>How far it is from one edge to another through faces that lie in one plane, or null when they do not.</summary>
        private static double? FlatBetween(Spoke[] spokes, int one, int other)
        {
            var angle = 0.0;
            for (var j = one; j != other; j = (j + 1) % spokes.Length)
            {
                if (Double3.Dot(spokes[j].Normal, spokes[one].Normal) < 1 - 1e-7)
                {
                    return null;
                }

                angle += spokes[j].Angle;
            }

            return angle;
        }

        /// <summary>Where the lines beside two edges of a face meet.</summary>
        private static Double3 Between(Double3 place, Spoke one, Double3 other, double fromOne, double fromOther)
        {
            var sin = Math.Sin(one.Angle);
            var isStraight = Math.Abs(one.Angle - Math.PI) < Straight / 2;
            return Math.Abs(sin) < 1e-3 || (isStraight && Math.Abs(fromOne - fromOther) > 0.01 * fromOne)
                ? place + (Double3.Cross(one.Normal, one.Way) * fromOne + Double3.Cross(other, one.Normal) * fromOther) * 0.5
                : place + (one.Way * fromOther + other * fromOne) / sin;
        }

        // What is left between the ends of the strips.
        private void Close(Turn turn, int[] round, int[][] all, bool isCapped)
        {
            var spokes = turn.Spokes;
            var count = spokes.Length;
            var place = _of.At(turn.Corner);
            var strips = round.Select(k => spokes[k].Strip!).ToArray();
            if (round.Length == 3 && strips.Select(strip => strip.IsOuter).Distinct().Count() == 2 && IsRing(turn, round, all, strips))
            {
                return;
            }

            // From the end of a strip on to the beginning of the next.
            var between = round.Select((k, i) =>
            {
                var points = new List<int>();
                for (var j = k; ; j = (j + 1) % count)
                {
                    if (spokes[j].Strip != null && j != k)
                    {
                        break;
                    }

                    points.AddRange(all[j].Where(point => points.Count == 0 || points[^1] != point));
                    if ((j + 1) % count == round[(i + 1) % round.Length])
                    {
                        break;
                    }
                }

                return points;
            }).ToArray();
            var isMitre = round.Length == 2 && between.All(points => points.Count == 1);
            var arcs = new int[round.Length][];
            for (var i = 0; i < round.Length; i++)
            {
                var (from, to) = (between[(i + round.Length - 1) % round.Length][^1], between[i][0]);
                if (isMitre && i == 1)
                {
                    arcs[1] = [.. arcs[0].Reverse()];
                    break;
                }

                // Where the edge goes through the plane of the curve. A mitre and the end of a single edge go through the corner itself.
                var way = spokes[round[i]].Way;
                var tip = round.Length == 1 || isMitre ? place : place + way * (Double3.Dot(_points[from] + _points[to] - place * 2, way) / 2);
                arcs[i] = Arc(from, to, tip, isMitre ? strips.Average(strip => strip.Bend) : strips[i].Bend);
            }

            for (var i = 0; i < round.Length; i++)
            {
                _ends.Add((strips[i], turn.Corner), arcs[i]);
            }

            if (isMitre)
            {
                return;
            }

            if (isCapped)
            {
                all[(round[0] + 1) % count] = [.. arcs[0].Reverse()];
                return;
            }

            var like = LikeOf(strips);
            var smooth = strips.Aggregate(0, (marks, strip) => marks | _marks[strip.Number]);
            if (round.Length > 2 && between.All(points => points.Count == 1))
            {
                _faces.AddRange(RoundedCorner.Fill(arcs, _points, Add).Select(face => new NewFace(face, like, smooth)));
                return;
            }

            var rim = new List<int>();
            for (var i = 0; i < round.Length; i++)
            {
                rim.AddRange(arcs[i].Skip(1));
                rim.AddRange(between[i].Skip(1));
            }

            _faces.Add(new NewFace([.. rim], like, round.Length == 1 ? 0 : smooth));
        }

        private int[] Arc(int from, int to, Double3 tip, double turn)
        {
            var arc = new int[_steps + 1];
            var profile = new RoundProfile(turn);
            (arc[0], arc[_steps]) = (from, to);
            for (var i = 1; i < _steps; i++)
            {
                arc[i] = Add(profile.Point(tip, _points[from], _points[to], (double)i / _steps));
            }

            return arc;
        }

        // Two of a kind that turn around the third edge. The face between those two gets a round corner of its own.
        private bool IsRing(Turn turn, int[] round, int[][] all, Strip[] strips)
        {
            var spokes = turn.Spokes;
            var alone = Array.FindIndex(strips, strip => strips.Count(other => other.IsOuter == strip.IsOuter) == 1);
            var (odd, first, second) = (round[alone], round[(alone + 1) % 3], round[(alone + 2) % 3]);
            strips = [strips[alone], strips[(alone + 1) % 3], strips[(alone + 2) % 3]];

            // Flat edges may only be in the face between the two.
            if ((odd + 1) % spokes.Length != first || (second + 1) % spokes.Length != odd || FlatBetween(spokes, first, second) is not { } angle || angle <= Math.PI + 0.05)
            {
                return false;
            }

            var place = _of.At(turn.Corner);
            var normal = spokes[first].Normal;
            var (wallOne, wallTwo) = (all[odd][0], all[second][0]);
            var (one, two) = (Double3.Dot(_points[wallOne] - place, spokes[first].Way), Double3.Dot(_points[wallTwo] - place, spokes[second].Way));
            if (one < Solid.Tolerance || two < Solid.Tolerance)
            {
                return false;
            }

            var (footOne, footTwo) = (place + spokes[first].Way * one, place + spokes[second].Way * two);
            var tip = _points[all[first][0]];
            var (floorOne, floorTwo) = (footOne + Double3.Cross(normal, spokes[first].Way) * SetbackOf(strips[1]), footTwo + Double3.Cross(spokes[second].Way, normal) * SetbackOf(strips[2]));
            var bend = Math.Acos(Math.Clamp(Double3.Dot((tip - floorOne).Normalized(), (floorTwo - tip).Normalized()), -1, 1));
            var up = spokes[odd].Way;
            var wallTip = place + up * (Double3.Dot(_points[wallOne] + _points[wallTwo] - place * 2, up) / 2);
            var (around, floor, side) = (new RoundProfile(strips[0].Bend), new RoundProfile(bend), new RoundProfile((strips[1].Bend + strips[2].Bend) / 2));
            var rows = new int[_steps + 1][];
            for (var i = 0; i <= _steps; i++)
            {
                var part = (double)i / _steps;
                var foot = around.Point(place, footOne, footTwo, part);
                rows[i] = new int[_steps + 1];
                rows[i][0] = i == 0 ? wallOne : i == _steps ? wallTwo : Add(around.Point(wallTip, _points[wallOne], _points[wallTwo], part));
                rows[i][_steps] = Add(floor.Point(tip, floorOne, floorTwo, part));
                for (var j = 1; j < _steps; j++)
                {
                    rows[i][j] = Add(side.Point(foot, _points[rows[i][0]], _points[rows[i][_steps]], (double)j / _steps));
                }
            }

            _ends.Add((strips[0], turn.Corner), [.. rows.Reverse().Select(row => row[0])]);
            _ends.Add((strips[1], turn.Corner), rows[0]);
            _ends.Add((strips[2], turn.Corner), [.. rows[_steps].Reverse()]);

            // Each flat edge ends at the point of the curve that lies most in its way.
            var curve = rows.Select(row => row[_steps]).ToArray();
            var at = 0;
            for (var j = first; j != second; j = (j + 1) % spokes.Length)
            {
                var next = (j + 1) % spokes.Length;
                var until = next == second ? _steps : Enumerable.Range(at, _steps + 1 - at).MaxBy(i => Double3.Dot((_points[curve[i]] - place).Normalized(), spokes[next].Way));
                all[j] = curve[at..(until + 1)];
                at = until;
            }

            var like = LikeOf(strips);
            var smooth = strips.Aggregate(0, (marks, strip) => marks | _marks[strip.Number]);
            _faces.AddRange(RoundedCorner.Ring(rows).Select(face => new NewFace(face, like, smooth)));
            return true;
        }

        // -----------------------------------------------------------------------------------------------------
        // Which of the new faces are one surface
        // -----------------------------------------------------------------------------------------------------

        // Strips that go on into each other, as around the end of a cylinder, get the same mark. Where two meet in a mitre that can be seen, theirs differ.
        private int[] MarksOf()
        {
            var strips = _of._strips.Values.ToArray();
            var group = Enumerable.Range(0, strips.Length).ToArray();
            var sharp = new List<(int, int)>();
            var taken = new int[strips.Length];
            foreach (var turn in _of._turns.Values)
            {
                var round = turn.Spokes.Where(spoke => spoke.Strip != null).ToArray();
                foreach (var spoke in round)
                {
                    taken[spoke.Strip!.Number] |= turn.Spokes.Aggregate(0, (marks, other) => marks | other.Outline.Face.Smooth);
                }

                if (round is not [var one, var two])
                {
                    continue;
                }

                var (a, b) = (one.Strip!.Number, two.Strip!.Number);
                if (one.Strip.IsOuter == two.Strip.IsOuter && Double3.Dot(one.Way, two.Way) < -0.76)
                {
                    var (from, to) = (Math.Max(Root(a), Root(b)), Math.Min(Root(a), Root(b)));
                    group[from] = to;
                }
                else
                {
                    sharp.Add((a, b));
                }
            }

            var used = new int[strips.Length];
            for (var i = 0; i < strips.Length; i++)
            {
                used[Root(i)] |= taken[i];
            }

            var marks = new int[strips.Length];
            for (var i = 0; i < strips.Length; i++)
            {
                if (Root(i) != i)
                {
                    marks[i] = marks[Root(i)]; // The root is the smallest of its group, so it has its mark already.
                    continue;
                }

                var not = used[i];
                foreach (var (a, b) in sharp)
                {
                    not |= Root(a) == i ? marks[Root(b)] : Root(b) == i ? marks[Root(a)] : 0;
                }

                var mark = 1;
                while ((not & mark) != 0 && mark < 1 << 30)
                {
                    mark <<= 1;
                }

                marks[i] = mark;
            }

            return marks;

            int Root(int i)
            {
                while (group[i] != i)
                {
                    i = group[i];
                }

                return i;
            }
        }

        // -----------------------------------------------------------------------------------------------------
        // The result
        // -----------------------------------------------------------------------------------------------------

        /// <summary>Whether what is left of every old edge still goes the way it went.</summary>
        public bool HasRoom()
        {
            foreach (var outline in _of._outlines)
            {
                var corners = outline.Corners;
                for (var i = 0; i < corners.Length; i++)
                {
                    var next = (i + 1) % corners.Length;
                    var (from, to) = (PointsAt(outline, i), PointsAt(outline, next));
                    var way = _of.At(corners[next]) - _of.At(corners[i]);
                    // Corners are floats: a block that is 1 m wide is a hair less, and half a metre still fits. Such points become one.
                    if ((from != null || to != null) && Double3.Dot((to == null ? _of.At(corners[next]) : _points[to[0]]) - (from == null ? _of.At(corners[i]) : _points[from[^1]]), way) < -0.1 * Solid.Tolerance * way.Length)
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        private int[]? PointsAt(Outline outline, int corner)
        {
            return _corners.GetValueOrDefault((outline, corner));
        }

        /// <summary>The solid, or null when a face would cross itself or something would be open.</summary>
        public Solid? Finish()
        {
            var solid = _of._solid;
            SplitBent();
            var one = Together();
            var ids = one.Select((_, i) => i < _old ? solid.Vertices[i].Id : solid.NextVertexId + i - _old).ToArray();
            var positions = new Dictionary<int, Double3>();
            var faces = new List<SolidFace>();
            foreach (var group in _of._outlines.GroupBy(outline => outline.Face))
            {
                if (group.All(outline => !Enumerable.Range(0, outline.Corners.Length).Any(i => PointsAt(outline, i) != null)))
                {
                    faces.Add(group.Key);
                    continue;
                }

                var loops = group.Select(outline => Clean(outline.Corners.SelectMany((corner, i) => PointsAt(outline, i) ?? [_of._indexOf[corner]]))).ToList();
                if (loops[0].Count < 3)
                {
                    if (loops.Count > 1)
                    {
                        return null;
                    }

                    continue; // Used up.
                }

                loops.RemoveAll(loop => loop.Count < 3);
                var normal = _of._normals[group.Key.Id];
                if (!AreApart(loops, normal))
                {
                    return null;
                }

                var named = loops.ConvertAll(loop => loop.ConvertAll(point => ids[point]));
                foreach (var point in loops.SelectMany(loop => loop))
                {
                    positions[ids[point]] = _points[point];
                }

                var outlined = FaceRegions.Join(named[0], named.Skip(1), positions, normal);
                if (outlined.Count < named.Sum(loop => loop.Count))
                {
                    return null;
                }

                faces.Add(group.Key with { Vertices = [.. outlined] });
            }

            var nextFace = solid.NextFaceId;
            foreach (var face in _faces)
            {
                var corners = Clean(face.Corners);
                if (corners.Count >= 3)
                {
                    faces.Add(new SolidFace(nextFace++, [.. corners.Select(point => ids[point])], _material ?? face.Like.Material, face.Like.Mapping) { Smooth = face.Smooth });
                }
            }

            // Numbered without gaps.
            var used = faces.SelectMany(face => face.Vertices).ToHashSet();
            var numbers = new Dictionary<int, int>();
            var vertices = new List<SolidVertex>();
            for (var i = 0; i < ids.Length; i++)
            {
                if (one[i] == i && used.Contains(ids[i]))
                {
                    var id = i < _old ? ids[i] : solid.NextVertexId + numbers.Count;
                    if (i >= _old)
                    {
                        numbers.Add(ids[i], id);
                    }

                    vertices.Add(new SolidVertex(id, i < _old ? solid.Vertices[i].Position : _points[i].ToVector3()));
                }
            }

            var result = new Solid(vertices, faces.Select(face => face.Vertices.Any(id => id >= solid.NextVertexId)
                ? face with { Vertices = [.. face.Vertices.Select(id => numbers.GetValueOrDefault(id, id))] } : face), solid.Orientation, solid.NextVertexId, nextFace);
            return IsSound(result) ? result : null;

            // Without points that are the same as the one before.
            List<int> Clean(IEnumerable<int> loop)
            {
                var kept = new List<int>();
                foreach (var point in loop)
                {
                    if (kept.Count == 0 || kept[^1] != one[point])
                    {
                        kept.Add(one[point]);
                    }
                }

                while (kept.Count > 1 && kept[^1] == kept[0])
                {
                    kept.RemoveAt(kept.Count - 1);
                }

                return kept;
            }
        }

        private bool IsSound(Solid result)
        {
            var (before, after) = (_of._solid.Topology, result.Topology);
            if (after.OpenEdges.Length > before.OpenEdges.Length || after.CrowdedEdges.Length > before.CrowdedEdges.Length || after.InconsistentEdges.Length > before.InconsistentEdges.Length)
            {
                return false;
            }

            var (was, volume) = (_of._solid.SignedVolume(), result.SignedVolume());
            return !before.IsClosed || (Math.Abs(volume) > 1e-9 && volume > 0 == was > 0);
        }

        // The place in the list of points that each one is the same as. Old points stay apart from each other.
        private int[] Together()
        {
            var same = new int[_points.Count];
            var cells = new Dictionary<(long, long, long), List<int>>();
            for (var i = 0; i < same.Length; i++)
            {
                same[i] = i;
                var point = _points[i];
                var (x, y, z) = (CellOf(point.X), CellOf(point.Y), CellOf(point.Z));
                for (var near = 0; near < 27 && i >= _old && same[i] == i; near++)
                {
                    if (cells.TryGetValue((x + near % 3 - 1, y + near / 3 % 3 - 1, z + near / 9 - 1), out var others))
                    {
                        foreach (var other in others)
                        {
                            if ((_points[other] - point).Length < Solid.Tolerance)
                            {
                                same[i] = other;
                                break;
                            }
                        }
                    }
                }

                if (same[i] != i)
                {
                    continue;
                }

                if (!cells.TryGetValue((x, y, z), out var cell))
                {
                    cells.Add((x, y, z), cell = []);
                }

                cell.Add(i);
            }

            return same;

            static long CellOf(double value)
            {
                return (long)Math.Floor(value / Solid.Tolerance);
            }
        }

        // A hole can only be cut through flat faces.
        private void SplitBent()
        {
            for (var i = _faces.Count - 1; i >= 0; i--)
            {
                var face = _faces[i];
                var corners = Array.ConvertAll(face.Corners, corner => _points[corner]);
                if (corners.Length < 4 || PolygonMath.Unevenness(corners) < Solid.Tolerance)
                {
                    continue;
                }

                if (corners.Length == 4)
                {
                    var (a, b, c, d) = (face.Corners[0], face.Corners[1], face.Corners[2], face.Corners[3]);
                    var isFirst = (corners[0] - corners[2]).Length <= (corners[1] - corners[3]).Length;
                    _faces[i] = face with { Corners = isFirst ? [a, b, c] : [a, b, d] };
                    _faces.Add(face with { Corners = isFirst ? [a, c, d] : [b, c, d] });
                    continue;
                }

                var middle = Add(PolygonMath.Center(corners));
                for (var j = 0; j < corners.Length; j++)
                {
                    var part = face with { Corners = [face.Corners[j], face.Corners[(j + 1) % corners.Length], middle] };
                    if (j == 0)
                    {
                        _faces[i] = part;
                    }
                    else
                    {
                        _faces.Add(part);
                    }
                }
            }
        }

        // Whether the outlines of a face are around an area, and neither cross nor touch themselves or each other.
        private bool AreApart(List<List<int>> loops, Double3 normal)
        {
            var points = PolygonMath.Flatten([.. loops.SelectMany(loop => loop).Select(point => _points[point])], normal);
            var lines = new List<(int Loop, int At, int Count, Double2 From, Double2 To)>();
            var start = 0;
            for (var i = 0; i < loops.Count; i++)
            {
                var count = loops[i].Count;
                var outline = points.AsSpan(start, count);
                var area = PolygonMath.SignedArea(outline);
                if (i == 0 ? area <= Solid.Tolerance * Solid.Tolerance : area >= 0)
                {
                    return false;
                }

                if (i > 0 && !PolygonMath.Contains(points.AsSpan(0, loops[0].Count), outline[0]))
                {
                    return false;
                }

                for (var j = 0; j < count; j++)
                {
                    lines.Add((i, j, count, outline[j], outline[(j + 1) % count]));
                }

                start += count;
            }

            for (var i = 0; i < lines.Count; i++)
            {
                var a = lines[i];
                for (var j = i + 1; j < lines.Count; j++)
                {
                    var b = lines[j];
                    if (a.Loop == b.Loop && (b.At == a.At + 1 || (a.At == 0 && b.At == b.Count - 1)))
                    {
                        continue; // Neighbours.
                    }

                    if (Math.Max(a.From.X, a.To.X) < Math.Min(b.From.X, b.To.X) - Solid.Tolerance || Math.Max(b.From.X, b.To.X) < Math.Min(a.From.X, a.To.X) - Solid.Tolerance
                        || Math.Max(a.From.Y, a.To.Y) < Math.Min(b.From.Y, b.To.Y) - Solid.Tolerance || Math.Max(b.From.Y, b.To.Y) < Math.Min(a.From.Y, a.To.Y) - Solid.Tolerance)
                    {
                        continue;
                    }

                    if ((Double2.Turn(a.From, a.To, b.From) > 0 != Double2.Turn(a.From, a.To, b.To) > 0 && Double2.Turn(b.From, b.To, a.From) > 0 != Double2.Turn(b.From, b.To, a.To) > 0)
                        || Touches(a.From, b.From, b.To) || Touches(a.To, b.From, b.To) || Touches(b.From, a.From, a.To) || Touches(b.To, a.From, a.To))
                    {
                        return false;
                    }
                }
            }

            return true;

            // Closer to a line than two points may be to each other.
            static bool Touches(Double2 point, Double2 from, Double2 to)
            {
                var (x, y) = (to.X - from.X, to.Y - from.Y);
                var part = Math.Clamp(((point.X - from.X) * x + (point.Y - from.Y) * y) / Math.Max(x * x + y * y, 1e-18), 0, 1);
                var (dx, dy) = (from.X + x * part - point.X, from.Y + y * part - point.Y);
                return dx * dx + dy * dy < Solid.Tolerance * Solid.Tolerance;
            }
        }
    }
}
