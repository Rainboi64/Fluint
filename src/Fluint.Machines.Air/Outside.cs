//
// Outside.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;

namespace Fluint.Machines.Air;

/// <summary>Finds what of some blocks the air can reach, and what of it belongs together.</summary>
/// <remarks>
///     A wing may be one block, or ten in a row, or have a bend in the middle, and the air does not care. So faces that lie beside each other and look nearly the same way become one
///     <see cref="Sheet" />, whoever they belong to. That says how wide it is across the air. Then it is divided into places, because the end of a wing goes faster than its middle when it
///     turns.
/// </remarks>
internal sealed class Outside
{
    // 25 degrees. What is bent more than this has two sides.
    private static readonly double SameWay = Math.Cos(25 * Math.PI / 180);

    // 3 degrees.
    private static readonly double Parallel = Math.Cos(3 * Math.PI / 180);

    // Nearer than this, blocks touch. In metres.
    private const double Touches = 0.005;

    // Something between two halves of a wing, such as a body, does not make two short wings of it, when they are at least so much of the whole.
    private const double Filled = 0.6;

    // What has more faces than this is seen as the box around it.
    private const int MostFaces = 3000;

    // What is a smaller part of all of the surface than this is only looked at in one place.
    private const double Small = 0.01;

    // As far away as this many times its size, a block shelters nothing any more. As near as its size it shelters all.
    private const double Reaches = 5;

    private readonly List<Block> _blocks = [];
    private readonly List<Face> _faces = [];
    private double _area;

    private sealed class Face
    {
        public required int Block;
        public required Double3[] Corners;
        public required Double3 Area, Normal, Min, Max;
        public required double Size;
        public readonly List<(Face Other, bool IsSoft)> Beside = [];
        public Patch? Patch;
        public bool IsTaken;
    }

    /// <summary>What nobody is meant to see an edge in.</summary>
    private sealed class Patch
    {
        public readonly List<Face> Faces = [];
        public double Bends;
        public float[]? InFront;

        public double AreaFrom(Double3 direction)
        {
            return Faces.Sum(face => Math.Max(0, Double3.Dot(face.Area, direction)));
        }

        // How much of it looks that way.
        public double PartTowards(Double3 direction)
        {
            return Faces.Sum(face => Double3.Dot(face.Normal, direction) > 1e-9 ? face.Size : 0) / Faces.Sum(face => face.Size);
        }
    }

    private sealed class Group(List<Face> faces)
    {
        public readonly List<Face> Faces = faces;
        public Double3 Normal, U, V, Corner, Min, Max;
        public double Width, Height, Area;

        /// <summary>How much of the rectangle around it there is.</summary>
        public double Fill => Math.Max(1e-9, Area / Math.Max(1e-12, Width * Height));

        public Group Measure()
        {
            Normal = Faces.Aggregate(Double3.Zero, (sum, face) => sum + face.Area).Normalized();
            Area = Faces.Sum(face => face.Size);
            var corners = Faces.SelectMany(face => face.Corners).ToArray();
            Min = new Double3(Faces.Min(face => face.Min.X), Faces.Min(face => face.Min.Y), Faces.Min(face => face.Min.Z));
            Max = new Double3(Faces.Max(face => face.Max.X), Faces.Max(face => face.Max.Y), Faces.Max(face => face.Max.Z));
            var edges = Faces.SelectMany(face => face.Corners.Select((corner, i) => Flat(face.Corners[(i + 1) % face.Corners.Length] - corner))).OrderByDescending(edge => edge.Length).Take(16);
            var best = double.MaxValue;
            foreach (var edge in edges.Where(edge => edge.Length > 1e-6))
            {
                var u = edge.Normalized();
                var v = Double3.Cross(Normal, u);
                var (minU, maxU, minV, maxV) = (double.MaxValue, double.MinValue, double.MaxValue, double.MinValue);
                foreach (var corner in corners)
                {
                    var (a, b) = (Double3.Dot(corner, u), Double3.Dot(corner, v));
                    (minU, maxU, minV, maxV) = (Math.Min(minU, a), Math.Max(maxU, a), Math.Min(minV, b), Math.Max(maxV, b));
                }

                if ((maxU - minU) * (maxV - minV) < best * (1 - 1e-6))
                {
                    best = (maxU - minU) * (maxV - minV);
                    (U, V, Width, Height, Corner) = (u, v, maxU - minU, maxV - minV, u * minU + v * minV);
                }
            }

            return this;
        }

        private Double3 Flat(Double3 way)
        {
            return way - Normal * Double3.Dot(way, Normal);
        }
    }

    public Outside(IReadOnlyList<LevelPiece> pieces)
    {
        List<LevelPiece> all = [.. pieces.Where(piece => !piece.IsPoint && piece.Solid is { Orientation: SolidOrientation.Outward, Topology.IsClosed: true })];
        if (all.Sum(piece => piece.Solid!.Faces.Length) > MostFaces)
        {
            var first = all[0].Pose;
            var box = LevelBounds.Around(all.SelectMany(piece => piece.Solid!.Vertices.Select(vertex => first.ToLocal(piece.Pose.ToWorld(vertex.Position)).ToVector3())))!.Value;
            // Such a box stands on its place.
            all = [all[0] with { Box = new PieceBox(box.Size, ""), Pose = first.ToWorld(Pose.Identity with { Position = new Vector3(box.Center.X, box.Min.Y, box.Center.Z) }) }];
        }

        all.ForEach(Add);
    }

    private void Add(LevelPiece piece)
    {
        var solid = piece.Solid!;
        var (shading, own) = (SolidShading.Of(solid), new Dictionary<int, Face>());
        foreach (var face in solid.Faces)
        {
            Double3[] corners = [.. solid.Corners(face).Select(corner => piece.Pose.ToWorld(corner))];
            var area = PolygonMath.AreaVector(corners);
            if (area.Length < 1e-10)
            {
                continue;
            }

            own.Add(face.Id, new Face
            {
                Block = _blocks.Count, Corners = corners, Area = area, Normal = area.Normalized(), Size = area.Length,
                Min = new Double3(corners.Min(one => one.X), corners.Min(one => one.Y), corners.Min(one => one.Z)), Max = new Double3(corners.Max(one => one.X), corners.Max(one => one.Y), corners.Max(one => one.Z))
            });
        }

        if (own.Count == 0)
        {
            return;
        }

        var edges = solid.Topology.HalfEdges;
        foreach (var half in edges)
        {
            if (half.Twin >= 0 && own.TryGetValue(half.FaceId, out var one) && own.TryGetValue(edges[half.Twin].FaceId, out var other) && one != other)
            {
                one.Beside.Add((other, shading?.IsSoft(new SolidEdge(half.From, half.To)) == true));
            }
        }

        _faces.AddRange(own.Values);
        _blocks.Add(new Block(own.Values.Select(face => face.Corners)));
    }

    public AirShape Look()
    {
        var (sheets, places) = (new List<Sheet>(), new List<Place>());
        if (_faces.Count > 0)
        {
            _area = _faces.Sum(face => face.Size);
            FindPatches();
            var groups = FindGroups();
            var size = SizeOf();
            foreach (var group in groups)
            {
                Divide(group, size, sheets, places);
            }
        }

        return new AirShape([.. sheets], [.. places]);
    }

    // Twice as far as it goes from its middle. The box around it would be another one when it is turned.
    private double SizeOf()
    {
        var middle = _faces.Aggregate(Double3.Zero, (sum, face) => sum + PolygonMath.Center(face.Corners) * face.Size) / _faces.Sum(face => face.Size);
        return 2 * _faces.Max(face => face.Corners.Max(corner => (corner - middle).Length));
    }

    private void FindPatches()
    {
        foreach (var face in _faces)
        {
            if (face.Patch != null)
            {
                continue;
            }

            var patch = face.Patch = new Patch();
            patch.Faces.Add(face);
            for (var i = 0; i < patch.Faces.Count; i++)
            {
                var one = patch.Faces[i];
                foreach (var (other, isSoft) in one.Beside)
                {
                    if (!isSoft)
                    {
                        continue;
                    }

                    // Less than nothing when it bends away, as on a ball.
                    patch.Bends += Double3.Dot(PolygonMath.Center(other.Corners) - PolygonMath.Center(one.Corners), one.Normal) * Math.Min(one.Size, other.Size);
                    if (other.Patch == null)
                    {
                        other.Patch = patch;
                        patch.Faces.Add(other);
                    }
                }
            }
        }
    }

    private List<Group> FindGroups()
    {
        // The largest first, so that small ones join it and not the other way around.
        var groups = new List<Group>();
        List<Face> ordered = [.. _faces.OrderByDescending(face => face.Size)];
        foreach (var first in ordered)
        {
            if (first.IsTaken)
            {
                continue;
            }

            first.IsTaken = true;
            List<Face> all = [first];
            for (var i = 0; i < all.Count; i++)
            {
                foreach (var (other, _) in all[i].Beside)
                {
                    Join(other);
                }
            }

            groups.Add(new Group(all).Measure());

            void Join(Face other)
            {
                if (!other.IsTaken && Double3.Dot(other.Normal, first.Normal) > SameWay)
                {
                    other.IsTaken = true;
                    all.Add(other);
                }
            }
        }

        for (var i = 0; i < groups.Count && _blocks.Count > 1; i++)
        {
            for (var j = groups.Count - 1; j > i; j--)
            {
                if (Together(groups[i], groups[j]) is { } both)
                {
                    groups[i] = both;
                    groups.RemoveAt(j);
                    j = groups.Count;
                }
            }
        }

        return groups;
    }

    // What is made of several blocks that touch, or has something between its two halves. A stick under a wing is not a part of the wing, because the two together would leave most of the
    // rectangle around them empty.
    private static Group? Together(Group a, Group b)
    {
        var straight = Double3.Dot(a.Normal, b.Normal);
        if (straight < SameWay || !b.Faces.TrueForAll(face => Double3.Dot(face.Normal, a.Faces[0].Normal) > SameWay) || !(AreTouching(a, b) || (straight > Parallel && AreInLine(a, b))))
        {
            return null;
        }

        var both = new Group([.. a.Faces, .. b.Faces]).Measure();
        return both.Area >= Math.Min(Filled, 0.95 * (a.Area + b.Area) / (a.Area / a.Fill + b.Area / b.Fill)) * both.Width * both.Height ? both : null;
    }

    private static bool AreInLine(Group a, Group b)
    {
        return !a.Faces.Concat(b.Faces).Any(face => face.Patch!.Faces.Count > 1)
               && Math.Abs(Double3.Dot(b.Faces[0].Corners[0] - a.Faces[0].Corners[0], a.Normal)) <= Touches + 0.02 * Math.Max(a.Width, a.Height);
    }

    private static bool AreTouching(Group a, Group b)
    {
        return IsNear(a.Min, a.Max, b.Min, b.Max) && a.Faces.Exists(one => IsNear(one.Min, one.Max, b.Min, b.Max) && b.Faces.Exists(other => IsNear(one.Min, one.Max, other.Min, other.Max) && AreTouching(one, other)));

        static bool IsNear(Double3 min, Double3 max, Double3 otherMin, Double3 otherMax)
        {
            return min.X < otherMax.X + Touches && otherMin.X < max.X + Touches && min.Y < otherMax.Y + Touches && otherMin.Y < max.Y + Touches && min.Z < otherMax.Z + Touches && otherMin.Z < max.Z + Touches;
        }
    }

    // The boxes around two faces say nothing about that: they are larger when the same thing is turned.
    private static bool AreTouching(Face a, Face b)
    {
        for (var i = 0; i < a.Corners.Length; i++)
        {
            for (var j = 0; j < b.Corners.Length; j++)
            {
                if (Between(a.Corners[i], a.Corners[(i + 1) % a.Corners.Length], b.Corners[j], b.Corners[(j + 1) % b.Corners.Length]) < Touches)
                {
                    return true;
                }
            }
        }

        return IsOn(a.Corners[0], b) || IsOn(b.Corners[0], a);

        // When no edges are near each other, one can still lie on the other as a whole.
        static bool IsOn(Double3 point, Face face)
        {
            return Math.Abs(Double3.Dot(point - face.Corners[0], face.Normal)) < Touches && Block.IsIn(face.Corners, point, Block.DropOf(face.Area));
        }
    }

    // How near two edges come to each other.
    private static double Between(Double3 a, Double3 toA, Double3 b, Double3 toB)
    {
        var (u, v, w) = (toA - a, toB - b, a - b);
        var (uu, uv, vv, uw, vw) = (Double3.Dot(u, u), Double3.Dot(u, v), Double3.Dot(v, v), Double3.Dot(u, w), Double3.Dot(v, w));
        var across = uu * vv - uv * uv;
        var s = across > 1e-12 * uu * vv ? Math.Clamp((uv * vw - vv * uw) / across, 0, 1) : 0;
        var t = vv > 0 ? Math.Clamp((uv * s + vw) / vv, 0, 1) : 0;
        s = uu > 0 ? Math.Clamp((uv * t - uw) / uu, 0, 1) : 0;
        return (w + u * s - v * t).Length;
    }

    // ---------------------------------------------------------------------------------------------------------
    // One group
    // ---------------------------------------------------------------------------------------------------------

    private sealed class Cell
    {
        public Double3 Area, Middle;
        public double Size;
        public (double Min, double Max) U = (double.MaxValue, double.MinValue), V = (double.MaxValue, double.MinValue);
        public int Block;
        public double Free = 1, Thickness;
        public Double3 Back;

        // Where a wing goes from thick to thin, its two sides lean to each other, and what is between them goes on straight. A real bend has both of them lean the same way.
        public Double3 Lies => Double3.Dot(Back, Area.Normalized()) < -0.5 ? (Area.Normalized() - Back).Normalized() : Area.Normalized();
        public readonly List<Double3[]> Parts = [];
    }

    private void Divide(Group group, double size, List<Sheet> sheets, List<Place> places)
    {
        if (!(group.Width > 1e-6 && group.Height > 1e-6))
        {
            return;
        }

        var patch = group.Faces[0].Patch!;
        var single = group.Area / Math.Max(1e-12, group.Faces.Select(face => face.Patch!).Distinct().Sum(one => one.AreaFrom(group.Normal)));
        var roundness = Math.Clamp((0.7 - single) / 0.2, 0, 1);
        var thickness = Behind(PolygonMath.Center(group.Faces[0].Corners), group.Normal).Thickness;
        var isPlate = roundness < 1 && PressureRule.IsThin(thickness / Math.Min(group.Width, group.Height)) > 0;
        var isFlat = group.Faces.TrueForAll(face => Double3.Dot(face.Normal, group.Normal) > 1 - 1e-6);
        var (across, down) = (CountOf(group.Width, group.Height), CountOf(group.Height, group.Width));
        var cells = new Cell?[across, down];
        for (var i = 0; i < across; i++)
        {
            for (var j = 0; j < down; j++)
            {
                cells[i, j] = Cut(group, i / (double)across, (i + 1) / (double)across, j / (double)down, (j + 1) / (double)down);
            }
        }

        var all = cells.Cast<Cell?>().OfType<Cell>().ToList();
        foreach (var cell in all)
        {
            cell.Free = FreeOf(cell);
            (cell.Thickness, cell.Back) = Behind(InsideOf(cell), cell.Area.Normalized());
        }

        if (!all.Exists(cell => cell.Free > 0))
        {
            return; // Nothing of it is outside.
        }

        var ordered = all.Where(cell => cell.Free > 0).OrderBy(cell => cell.Thickness).ToList();
        var (half, sum) = (ordered.Sum(cell => cell.Size) / 2, 0.0);
        thickness = ordered.First(cell => (sum += cell.Size) >= half * (1 - 1e-9)).Thickness;
        if (roundness > 0)
        {
            patch.InFront ??= [.. Directions.All.Select(way => (float)patch.PartTowards(way))];
        }

        var firsts = FirstsOf(cells, across, down);
        var number = sheets.Count;
        sheets.Add(new Sheet(group.U, group.V, group.Width, group.Height, group.Area, thickness, roundness, patch.Bends > 0, patch.InFront));
        foreach (var cell in all.Where(cell => cell.Free > 0))
        {
            var normal = cell.Area.Normalized();
            var (along, over) = SidesOf(group, cell);
            places.Add(new Place(number, cell.Middle, normal, cell.Lies, isPlate ? BentOf(cells, cell) : null, cell.Area.Length * cell.Free, firsts[cell], OpenOf(cell, normal), along, over));
        }

        // Air that follows something bent goes on where that ends. So how its end lies counts most for how hard it is pushed, although the push itself is near the beginning. (For a thin
        // wing the weights are exactly those of the push, seen from the other end.)
        Double3[]? BentOf(Cell?[,] field, Cell cell)
        {
            var (column, row) = (0, 0);
            for (var i = 0; i < across; i++)
            {
                for (var j = 0; j < down; j++)
                {
                    (column, row) = field[i, j] == cell ? (i, j) : (column, row);
                }
            }

            List<Cell> alongU = [.. Enumerable.Range(0, across).Select(i => field[i, row]).OfType<Cell>()], alongV = [.. Enumerable.Range(0, down).Select(j => field[column, j]).OfType<Cell>()];
            Double3[] bent =
            [
                Whole(alongU, one => firsts[one].BeginU), Whole(alongU, one => firsts[one].EndU), Whole(alongV, one => firsts[one].BeginV), Whole(alongV, one => firsts[one].EndV)
            ];
            return Array.TrueForAll(bent, one => Double3.Dot(one, cell.Lies) > 1 - 1e-9) ? null : bent;
        }

        static Double3 Whole(List<Cell> cells, Func<Cell, double> weightOf)
        {
            return cells.Aggregate(Double3.Zero, (sum, one) => sum + one.Lies * (one.Size * weightOf(one))).Normalized();
        }

        int CountOf(double length, double other)
        {
            return group.Area < Small * _area ? 1
                : isPlate ? length >= other ? Math.Clamp((int)Math.Ceiling(length / other), 4, 6) : isFlat && length < size * 0.1 ? 2 : 4
                : roundness >= 1 ? length < size * 0.5 ? 1 : 3
                : length < size * 0.1 ? 1 : length < size * 0.7 ? 2 : 3;
        }
    }

    // What of the faces lies in one field of the rectangle around them.
    private static Cell? Cut(Group group, double fromU, double toU, double fromV, double toV)
    {
        var cell = new Cell();
        foreach (var face in group.Faces)
        {
            var part = face.Corners;
            part = Behind(part, group.U, Double3.Dot(group.Corner, group.U) + group.Width * toU);
            part = Behind(part, -group.U, -Double3.Dot(group.Corner, group.U) - group.Width * fromU);
            part = Behind(part, group.V, Double3.Dot(group.Corner, group.V) + group.Height * toV);
            part = Behind(part, -group.V, -Double3.Dot(group.Corner, group.V) - group.Height * fromV);
            var area = part.Length < 3 ? Double3.Zero : PolygonMath.AreaVector(part);
            var own = area.Length;
            if (own < 1e-10)
            {
                continue;
            }

            cell.Area += area;
            cell.Middle += MiddleOf(part, area / own) * own;
            cell.Size += own;
            cell.Block = face.Block;
            cell.Parts.Add(part);
            foreach (var corner in part)
            {
                var (u, v) = (Double3.Dot(corner, group.U), Double3.Dot(corner, group.V));
                (cell.U, cell.V) = ((Math.Min(cell.U.Min, u), Math.Max(cell.U.Max, u)), (Math.Min(cell.V.Min, v), Math.Max(cell.V.Max, v)));
            }
        }

        if (cell.Size <= 0 || cell.Area.Length < 1e-10)
        {
            return null;
        }

        cell.Middle /= cell.Size;
        return cell;
    }

    // Half of both sides of the four corners that fit a field best. A wing that gets narrower or goes back has slanted ones.
    private static (Double3 Along, Double3 Across) SidesOf(Group group, Cell cell)
    {
        var (wide, high) = (Math.Max(1e-12, cell.U.Max - cell.U.Min), Math.Max(1e-12, cell.V.Max - cell.V.Min));
        var corners = cell.Parts.SelectMany(part => part).ToList();
        var (a, b, c, d) = (Furthest(-1, -1), Furthest(1, -1), Furthest(1, 1), Furthest(-1, 1));
        return ((b + c - a - d) / 4, (c + d - a - b) / 4);

        Double3 Furthest(int u, int v)
        {
            return corners.MaxBy(corner => Double3.Dot(corner, group.U) / wide * u + Double3.Dot(corner, group.V) / high * v);
        }
    }

    // What of a polygon has at most this value along a direction.
    private static Double3[] Behind(Double3[] corners, Double3 way, double most)
    {
        if (corners.Length == 0 || Array.TrueForAll(corners, corner => Double3.Dot(corner, way) <= most + 1e-12))
        {
            return corners;
        }

        var left = new List<Double3>(corners.Length + 2);
        for (var i = 0; i < corners.Length; i++)
        {
            var (a, b) = (corners[i], corners[(i + 1) % corners.Length]);
            var (from, to) = (Double3.Dot(a, way) - most, Double3.Dot(b, way) - most);
            if (from <= 0)
            {
                left.Add(a);
            }

            if (from < 0 != to < 0 && from != to)
            {
                left.Add(a + (b - a) * (from / (from - to)));
            }
        }

        return [.. left];
    }

    private static Double3 MiddleOf(Double3[] corners, Double3 normal)
    {
        var (sum, all) = (Double3.Zero, 0.0);
        for (var i = 2; i < corners.Length; i++)
        {
            var area = Double3.Dot(Double3.Cross(corners[i - 1] - corners[0], corners[i] - corners[0]), normal);
            sum += (corners[i - 1] - corners[0] + corners[i] - corners[0]) * (area / 3);
            all += area;
        }

        return corners[0] + sum / all;
    }

    // How the push on a plate is spread over a row of its places, from each of its four sides.
    private static Dictionary<Cell, (double EndU, double BeginU, double EndV, double BeginV)> FirstsOf(Cell?[,] cells, int across, int down)
    {
        var firsts = new Dictionary<Cell, (double EndU, double BeginU, double EndV, double BeginV)>();
        for (var j = 0; j < down; j++)
        {
            Spread([.. Enumerable.Range(0, across).Select(i => cells[i, j]).OfType<Cell>()], cell => cell.U, (cell, end, begin) => firsts[cell] = (end, begin, 1, 1));
        }

        for (var i = 0; i < across; i++)
        {
            Spread([.. Enumerable.Range(0, down).Select(j => cells[i, j]).OfType<Cell>()], cell => cell.V, (cell, end, begin) => firsts[cell] = firsts[cell] with { EndV = end, BeginV = begin });
        }

        return firsts;

        static void Spread(List<Cell> row, Func<Cell, (double Min, double Max)> spanOf, Action<Cell, double, double> set)
        {
            if (row.Count == 0)
            {
                return;
            }

            var (min, max, all) = (row.Min(cell => spanOf(cell).Min), row.Max(cell => spanOf(cell).Max), row.Sum(cell => cell.Size));
            var parts = row.ConvertAll(cell =>
            {
                var (from, to) = ((spanOf(cell).Min - min) / (max - min), (spanOf(cell).Max - min) / (max - min));
                return (Cell: cell, End: PressureRule.FirstPart(1 - from) - PressureRule.FirstPart(1 - to), Begin: PressureRule.FirstPart(to) - PressureRule.FirstPart(from));
            });
            var (ends, begins) = (parts.Sum(part => part.End), parts.Sum(part => part.Begin));
            foreach (var (cell, end, begin) in parts)
            {
                set(cell, end / ends * all / cell.Size, begin / begins * all / cell.Size);
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // What is around it
    // ---------------------------------------------------------------------------------------------------------

    // A point that is on one of its parts, which the middle of a ring is not.
    private static Double3 InsideOf(Cell cell)
    {
        var part = cell.Parts.MaxBy(part => PolygonMath.AreaVector(part).Length)!;
        return MiddleOf(part, PolygonMath.AreaVector(part).Normalized());
    }

    // How much of it no other block covers, looked at in some points.
    private double FreeOf(Cell cell)
    {
        if (_blocks.Count == 1)
        {
            return 1;
        }

        var (free, all, own) = (0.0, 0.0, _blocks[cell.Block]);
        foreach (var part in cell.Parts)
        {
            var normal = PolygonMath.AreaVector(part).Normalized();
            for (var i = 2; i < part.Length; i++)
            {
                var (a, b, c) = (part[0], part[i - 1], part[i]);
                var area = Double3.Dot(Double3.Cross(b - a, c - a), normal) / 2;
                const int rows = 4;
                for (var k = 0; k < rows; k++)
                {
                    for (var l = 0; l < rows - k; l++)
                    {
                        var (x, y) = ((k + 1 / 3.0) / rows, (l + 1 / 3.0) / rows);
                        var point = a + (b - a) * x + (c - a) * y + normal * (Touches / 2);
                        all += area;
                        free += _blocks.Exists(block => block != own && block.Contains(point)) ? 0 : area;
                    }
                }
            }
        }

        var left = all > 0 ? free / all : 1;
        return left < 1e-3 ? 0 : left;
    }

    // How far it goes on behind a face, and where the other side looks.
    private (double Thickness, Double3 Back) Behind(Double3 from, Double3 normal)
    {
        var (deep, isIn, back) = (Touches / 5, true, -normal);
        for (var i = 0; i < 16 && isIn; i++)
        {
            isIn = false;
            foreach (var block in _blocks)
            {
                if (block.Contains(from - normal * deep) && block.DistanceTo(from - normal * deep, -normal) is var (more, looks))
                {
                    (deep, isIn, back) = (deep + more + Touches / 5, true, looks);
                }
            }
        }

        return (Math.Max(0, deep - Touches / 5), back);
    }

    // Whatever lies near in a direction keeps the air away from there, or the pull behind.
    private float[]? OpenOf(Cell cell, Double3 normal)
    {
        if (_blocks.Count == 1 && _blocks[0].IsConvex)
        {
            return null;
        }

        var from = InsideOf(cell) + normal * Touches;
        var (open, isFree) = (new float[Directions.Count], true);
        Array.Fill(open, 1);
        for (var i = 0; i < Directions.Count; i++)
        {
            var way = Directions.All[i];
            if (way == Double3.Zero || Double3.Dot(way, normal) < -1e-6)
            {
                continue;
            }

            var closed = 0.0;
            var (u, v) = PolygonMath.PlaneAxes(way);
            const double wide = 0.14; // 8 degrees.
            ReadOnlySpan<Double3> rays = [way, (way + u * wide).Normalized(), (way - u * wide).Normalized(), (way + v * wide).Normalized(), (way - v * wide).Normalized()];
            foreach (var ray in rays)
            {
                if (Double3.Dot(ray, normal) < -1e-6)
                {
                    continue;
                }

                var most = 0.0;
                foreach (var block in _blocks)
                {
                    if (!(block.IsConvex && _blocks[cell.Block] == block) && block.DistanceTo(from, ray) is var (far, _))
                    {
                        var size = Math.Sqrt(block.AreaFrom(way));
                        most = Math.Max(most, Math.Clamp((Reaches - far / size) / (Reaches - 1), 0, 1));
                    }
                }

                closed += most / rays.Length;
            }

            open[i] = (float)(1 - closed);
            isFree &= closed <= 0;
        }

        return isFree ? null : open;
    }
}
