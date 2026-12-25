//
// SolidMeeting.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Levels.Operations.Geometry;

/// <summary>Where a piece of the surface of one solid is, as the other solid sees it.</summary>
internal enum SurfacePlace
{
    Outside,
    Inside,

    /// <summary>On the surface of the other one, and both face the same way there.</summary>
    OnSame,

    /// <summary>On the surface of the other one, back to back: the two solids touch there.</summary>
    OnOpposite
}

/// <summary>A piece of a face that is in one place as a whole.</summary>
/// <param name="Solid">0 or 1: whose face it is.</param>
/// <param name="Face">The id of that face.</param>
/// <param name="Edges">Around the piece, which is on their left.</param>
/// <param name="Place">Where it is.</param>
internal sealed record SurfacePiece(int Solid, int Face, List<(int From, int To)> Edges, SurfacePlace Place);

/// <summary>Finds where the surfaces of two solids meet, and cuts every face along that line.</summary>
/// <remarks>
///     <para>
///         <b>How.</b> Two faces meet along a line, or they lie in one plane. In the first case both are cut along the part of
///         the line that is in both of them. In the second case each is cut along the edges of the other. After that no piece of a
///         face goes through the surface of the other solid, so one point of a piece says where all of it is.
///     </para>
///     <para>
///         <b>Corners are shared.</b> Closed surfaces stay closed because of one rule: a place has one number, whoever calculates
///         it. An edge that goes through a face gets one corner there for both faces beside the edge. Two edges that meet have one
///         corner for all four faces. An edge that somebody has put a corner on has it for everybody (<see cref="Divided" />).
///     </para>
///     <para>
///         <b>Close counts as touching.</b> What is nearer to a face than <c>near</c> lies in it. So faces that are meant to be in
///         one plane are, although turning a block has moved its corners by a hair.
///     </para>
///     Faces that nothing meets are not cut. Those that hang together are all in the same place, so one of them is asked.
/// </remarks>
internal sealed class SolidMeeting
{
    private readonly Dictionary<(SolidEdge Edge, Flat Face), int> _crossings = [];
    private readonly Dictionary<SolidEdge, List<int>> _divided = [];
    private readonly Dictionary<(SolidEdge, SolidEdge), int> _edgeCrossings = [];
    private readonly Dictionary<(long, long, long), List<int>> _grid = [];
    private readonly Dictionary<SolidEdge, HashSet<int>> _known = [];
    private readonly double _near;
    private readonly Dictionary<SolidEdge, int> _ownerOfEdge = [];
    private readonly Dictionary<int, int> _ownerOfVertex = [];
    private readonly Dictionary<int, Double3> _positions = [];
    private readonly Side[] _sides;
    private readonly List<Flat>?[] _surfaces = new List<Flat>?[2];
    private readonly ISolidTriangulator _triangulator;
    private int _nextVertex;
    private (double At, int Vertex)[]? _sorted;

    /// <param name="first">Its corners keep their ids.</param>
    /// <param name="second">In the same frame. Its corners get new ids, or those of the first one where both have a corner.</param>
    /// <param name="near">Closer than this is touching, in metres.</param>
    /// <param name="triangulator">For bent faces: those are cut triangle by triangle.</param>
    public SolidMeeting(Solid first, Solid second, double near, ISolidTriangulator triangulator)
    {
        (_near, _triangulator) = (near, triangulator);
        _nextVertex = first.NextVertexId;
        foreach (var vertex in first.Vertices)
        {
            Add(vertex.Id, vertex.Position, 1);
        }

        var numbers = new Dictionary<int, int>();
        foreach (var vertex in second.Vertices)
        {
            var id = Find(vertex.Position, near / 2, 1);
            if (id < 0)
            {
                id = _nextVertex++;
                Add(id, vertex.Position, 2);
            }
            else
            {
                _ownerOfVertex[id] |= 2;
            }

            numbers.Add(vertex.Id, id);
        }

        _sides = [new Side(first, null, _positions), new Side(second, numbers, _positions)];
    }

    public IReadOnlyDictionary<int, Double3> Positions => _positions;

    /// <summary>All pieces of both surfaces. Together those of a face are the face.</summary>
    public List<SurfacePiece> Cut()
    {
        if (!_sides[0].Box.Meets(_sides[1].Box, _near))
        {
            return [.. Untouched(0, [.. _sides[0].Solid.Faces]), .. Untouched(1, [.. _sides[1].Solid.Faces])];
        }

        var flats = new List<Flat>[2];
        for (var i = 0; i < 2; i++)
        {
            flats[i] = [.. _sides[i].Solid.Faces.SelectMany(face => FlatsOf(i, face))];
            foreach (var edge in flats[i].SelectMany(flat => flat.Edges))
            {
                var key = new SolidEdge(edge.From, edge.To);
                _ownerOfEdge[key] = _ownerOfEdge.GetValueOrDefault(key) | (1 << i);
            }
        }

        foreach (var one in flats[0])
        {
            foreach (var other in flats[1])
            {
                if (one.Box.Meets(other.Box, _near))
                {
                    Meet(one, other);
                }
            }
        }

        foreach (var flat in flats.SelectMany(list => list))
        {
            CrossInPlane(flat);
        }

        foreach (var edge in _ownerOfEdge.Keys.ToList())
        {
            Divided(edge);
        }

        var pieces = new List<SurfacePiece>();
        for (var i = 0; i < 2; i++)
        {
            var cut = flats[i].Where(flat => flat.IsCut).Select(flat => flat.Face).ToHashSet();
            foreach (var flat in flats[i].Where(flat => cut.Contains(flat.Face)))
            {
                pieces.AddRange(Cells(i, flat));
            }

            pieces.AddRange(Untouched(i, [.. _sides[i].Solid.Faces.Where(face => !cut.Contains(face.Id))]));
        }

        return pieces;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Corners
    // ---------------------------------------------------------------------------------------------------------

    private void Add(int id, Double3 position, int owner)
    {
        _positions.Add(id, position);
        _ownerOfVertex.Add(id, owner);
        var cell = CellOf(position);
        if (!_grid.TryGetValue(cell, out var list))
        {
            _grid.Add(cell, list = []);
        }

        list.Add(id);
    }

    private (long X, long Y, long Z) CellOf(Double3 position)
    {
        return ((long)Math.Floor(position.X / _near), (long)Math.Floor(position.Y / _near), (long)Math.Floor(position.Z / _near));
    }

    /// <summary>The closest corner within a distance, or -1.</summary>
    /// <param name="position">Around where.</param>
    /// <param name="within">No more than <c>near</c>.</param>
    /// <param name="owners">Only corners of one of these solids. 0 for any corner.</param>
    private int Find(Double3 position, double within, int owners = 0)
    {
        var (x, y, z) = CellOf(position);
        var (best, distance) = (-1, within * within);
        for (var i = 0; i < 27; i++)
        {
            if (!_grid.TryGetValue((x + i % 3 - 1, y + i / 3 % 3 - 1, z + i / 9 - 1), out var list))
            {
                continue;
            }

            foreach (var id in list)
            {
                var away = (_positions[id] - position).LengthSquared;
                if (away < distance && (owners == 0 || (_ownerOfVertex[id] & owners) != 0))
                {
                    (best, distance) = (id, away);
                }
            }
        }

        return best;
    }

    private int CornerAt(Double3 position)
    {
        position = position.ToVector3(); // As it will be stored, so that everything after this sees the same place.
        var id = Find(position, _near / 2);
        if (id < 0)
        {
            id = _nextVertex++;
            Add(id, position, 0);
        }

        return id;
    }

    private void Know(SolidEdge edge, int vertex)
    {
        if (vertex == edge.A || vertex == edge.B)
        {
            return;
        }

        if (!_known.TryGetValue(edge, out var list))
        {
            _known.Add(edge, list = []);
        }

        list.Add(vertex);
    }

    /// <summary>The corner where an edge goes through a face's plane, given that its ends are on both sides.</summary>
    private int Crossing(SolidEdge edge, Flat face)
    {
        if (_crossings.TryGetValue((edge, face), out var crossing))
        {
            return crossing;
        }

        var (a, b) = (_positions[edge.A], _positions[edge.B]);
        var (da, db) = (face.Plane.DistanceTo(a), face.Plane.DistanceTo(b));
        var point = a + (b - a) * (da / (da - db));

        // On the outline of the face it meets the corner or edge there, which other faces have as well.
        crossing = -1;
        var least = _near * _near;
        foreach (var vertex in face.Loops.SelectMany(loop => loop))
        {
            var away = (_positions[vertex] - point).LengthSquared;
            if (away < least)
            {
                (crossing, least) = (vertex, away);
            }
        }

        if (crossing < 0)
        {
            foreach (var (from, to) in face.Edges)
            {
                if (DistanceTo(point, _positions[from], _positions[to]) < _near)
                {
                    crossing = EdgeCrossing(edge, new SolidEdge(from, to), point);
                    break;
                }
            }
        }

        if (crossing < 0)
        {
            crossing = CornerAt(point);
        }

        Know(edge, crossing);
        _crossings.Add((edge, face), crossing);
        return crossing;
    }

    private int EdgeCrossing(SolidEdge one, SolidEdge other, Double3 about)
    {
        var key = one.CompareTo(other) < 0 ? (one, other) : (other, one);
        if (_edgeCrossings.TryGetValue(key, out var crossing))
        {
            return crossing;
        }

        // The middle of the shortest line between the two.
        Double3 p = _positions[one.A], q = _positions[other.A];
        var (u, v, w) = (_positions[one.B] - p, _positions[other.B] - q, p - q);
        double uu = Double3.Dot(u, u), uv = Double3.Dot(u, v), vv = Double3.Dot(v, v), uw = Double3.Dot(u, w), vw = Double3.Dot(v, w);
        var below = uu * vv - uv * uv;
        if (below > 1e-6 * uu * vv)
        {
            var s = Math.Clamp((uv * vw - vv * uw) / below, 0, 1);
            var t = Math.Clamp((uu * vw - uv * uw) / below, 0, 1);
            about = (p + u * s + q + v * t) / 2;
        }

        crossing = CornerAt(about);
        Know(one, crossing);
        Know(other, crossing);
        _edgeCrossings.Add(key, crossing);
        return crossing;
    }

    /// <summary>The corners on an edge, from its smaller id to the larger, without the two ends.</summary>
    private List<int> Divided(SolidEdge edge)
    {
        if (_divided.TryGetValue(edge, out var middles))
        {
            return middles;
        }

        _divided.Add(edge, middles = []); // Here already, so that parts of it that lie on each other cannot run in circles.
        var (start, end) = (_positions[edge.A], _positions[edge.B]);
        var length = (end - start).Length;
        var owner = _ownerOfEdge.GetValueOrDefault(edge);
        var known = _known.GetValueOrDefault(edge);
        if (length <= _near || (known == null && !Box.Around([start, end]).Meets(_sides[1].Box, _near)))
        {
            return middles;
        }

        var along = (end - start) / length;
        var found = new SortedSet<(double At, int Vertex)>();
        foreach (var vertex in known ?? [])
        {
            Consider(vertex, 2 * _near);
        }

        _sorted ??= [.. _positions.Select(pair => (pair.Value.X, pair.Key)).Order()];
        var (low, high) = (Math.Min(start.X, end.X) - _near, Math.Max(start.X, end.X) + _near);
        var first = Array.BinarySearch(_sorted, (low, -1));
        for (var i = first < 0 ? ~first : first; i < _sorted.Length && _sorted[i].At <= high; i++)
        {
            // A solid that touches itself is left as it is.
            var other = _ownerOfVertex[_sorted[i].Vertex];
            if (other == 0 || owner == 0 || (other & ~owner) != 0 || other == 3)
            {
                Consider(_sorted[i].Vertex, _near);
            }
        }

        if (found.Count == 0)
        {
            return middles;
        }

        var previous = edge.A;
        foreach (var next in found.Select(item => item.Vertex).Append(edge.B))
        {
            var part = new SolidEdge(previous, next);
            _ownerOfEdge[part] = _ownerOfEdge.GetValueOrDefault(part) | owner;
            var more = Divided(part);
            middles.AddRange(previous == part.A ? more : Enumerable.Reverse(more));
            if (next != edge.B)
            {
                middles.Add(next);
            }

            previous = next;
        }

        return middles;

        void Consider(int vertex, double within)
        {
            if (vertex == edge.A || vertex == edge.B)
            {
                return;
            }

            var offset = _positions[vertex] - start;
            var at = Double3.Dot(offset, along);
            if (at > _near / 4 && at < length - _near / 4 && (offset - along * at).LengthSquared < within * within)
            {
                found.Add((at, vertex));
            }
        }
    }

    private IEnumerable<(int From, int To)> Divide(int from, int to)
    {
        var edge = new SolidEdge(from, to);
        var middles = Divided(edge);
        var previous = from;
        for (var i = 0; i < middles.Count; i++)
        {
            var next = middles[from == edge.A ? i : middles.Count - 1 - i];
            yield return (previous, next);
            previous = next;
        }

        yield return (previous, to);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Two faces
    // ---------------------------------------------------------------------------------------------------------

    private void Meet(Flat one, Flat other)
    {
        var (hereOne, hereOther) = (SidesOf(one, other.Plane), SidesOf(other, one.Plane));
        if (hereOne.IsBeside || hereOther.IsBeside)
        {
            return;
        }

        var facing = Double3.Dot(one.Plane.Normal, other.Plane.Normal);
        if ((hereOne.IsIn || hereOther.IsIn) && Math.Abs(facing) > 0.5)
        {
            one.InPlane.Add(other);
            other.InPlane.Add(one);
            return;
        }

        var along = Double3.Cross(one.Plane.Normal, other.Plane.Normal).Normalized();
        if (along == Double3.Zero)
        {
            return;
        }

        var points = new Dictionary<int, double>();
        var onOne = Along(one, hereOne.Sides, other);
        var onOther = Along(other, hereOther.Sides, one);
        if (points.Count < 2 || onOne.To - onOne.From <= 0 || onOther.To - onOther.From <= 0)
        {
            return;
        }

        var (from, to) = (Math.Max(onOne.From, onOther.From), Math.Min(onOne.To, onOther.To));
        var line = points.Where(pair => pair.Value >= from && pair.Value <= to).OrderBy(pair => pair.Value).ThenBy(pair => pair.Key).ToList();
        for (var i = 0; i + 1 < line.Count; i++)
        {
            var middle = (_positions[line[i].Key] + _positions[line[i + 1].Key]) / 2;
            var at = (line[i].Value + line[i + 1].Value) / 2;
            if (IsIn(one, onOne.Edges) && IsIn(other, onOther.Edges))
            {
                one.Cuts.Add(new SolidEdge(line[i].Key, line[i + 1].Key));
                other.Cuts.Add(new SolidEdge(line[i].Key, line[i + 1].Key));
            }

            bool IsIn(Flat flat, List<(double From, double To)> edges)
            {
                return edges.Exists(edge => edge.From < at && at < edge.To) || flat.Contains(middle);
            }
        }

        return;

        // Where the outline of a face meets the plane of the other one, and the edges that lie in it.
        (double From, double To, List<(double From, double To)> Edges) Along(Flat flat, Dictionary<int, int> sides, Flat through)
        {
            var (least, most) = (double.PositiveInfinity, double.NegativeInfinity);
            var edges = new List<(double, double)>();
            foreach (var (start, end) in flat.Edges)
            {
                if (sides[start] == 0)
                {
                    var first = Put(start);
                    if (sides[end] == 0)
                    {
                        var second = Put(end);
                        edges.Add((Math.Min(first, second), Math.Max(first, second)));
                    }
                }
                else if (sides[start] * sides[end] < 0)
                {
                    Put(Crossing(new SolidEdge(start, end), through));
                }
            }

            return (least, most, edges);

            double Put(int vertex)
            {
                var at = Double3.Dot(_positions[vertex], along);
                points[vertex] = at;
                (least, most) = (Math.Min(least, at), Math.Max(most, at));
                return at;
            }
        }
    }

    private (Dictionary<int, int> Sides, bool IsBeside, bool IsIn) SidesOf(Flat flat, SolidPlane plane)
    {
        var sides = new Dictionary<int, int>();
        var (before, behind, on) = (false, false, false);
        foreach (var vertex in flat.Loops.SelectMany(loop => loop))
        {
            var distance = plane.DistanceTo(_positions[vertex]);
            var side = distance > _near ? 1 : distance < -_near ? -1 : 0;
            sides[vertex] = side;
            before |= side > 0;
            behind |= side < 0;
            on |= side == 0;
        }

        return (sides, !on && before != behind, !before && !behind);
    }

    // The edges of faces in the same plane cross. Each crossing is a corner on both.
    private void CrossInPlane(Flat flat)
    {
        foreach (var other in flat.InPlane)
        {
            foreach (var (from, to) in other.Edges)
            {
                var (c, d) = (flat.Flatten(_positions[from]), flat.Flatten(_positions[to]));
                if (Math.Min(c.X, d.X) > flat.Most.X + _near || Math.Max(c.X, d.X) < flat.Least.X - _near
                    || Math.Min(c.Y, d.Y) > flat.Most.Y + _near || Math.Max(c.Y, d.Y) < flat.Least.Y - _near)
                {
                    continue;
                }

                var edge = new SolidEdge(from, to);
                flat.Cuts.Add(edge);
                foreach (var (start, end) in flat.Edges)
                {
                    if (start == from || start == to || end == from || end == to)
                    {
                        continue;
                    }

                    var (a, b) = (flat.Flatten(_positions[start]), flat.Flatten(_positions[end]));
                    if (AreApart(a, b, c, d) && AreApart(c, d, a, b))
                    {
                        EdgeCrossing(edge, new SolidEdge(start, end), (_positions[start] + _positions[end]) / 2);
                    }
                }
            }
        }

        return;

        // Whether two points are on different sides of a line, and neither is on it.
        bool AreApart(Double2 a, Double2 b, Double2 c, Double2 d)
        {
            var (x, y) = (b.X - a.X, b.Y - a.Y);
            var reach = _near * Math.Sqrt(x * x + y * y);
            var (one, two) = (Double2.Turn(a, b, c), Double2.Turn(a, b, d));
            return Math.Abs(one) > reach && Math.Abs(two) > reach && one > 0 != two > 0;
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Pieces
    // ---------------------------------------------------------------------------------------------------------

    private IEnumerable<SurfacePiece> Cells(int solid, Flat flat)
    {
        var outline = flat.Edges.SelectMany(edge => Divide(edge.From, edge.To)).ToList();
        var known = outline.Select(edge => new SolidEdge(edge.From, edge.To)).ToHashSet();
        var edges = new List<(int From, int To)>(outline);
        foreach (var (from, to) in flat.Cuts.Order().SelectMany(cut => Divide(cut.A, cut.B)))
        {
            if (known.Add(new SolidEdge(from, to)) && flat.Contains((_positions[from] + _positions[to]) / 2))
            {
                edges.Add((from, to));
                edges.Add((to, from));
            }
        }

        var areas = edges.Count == outline.Count
            ? [outline]
            : FaceRegions.ToCells(edges, _positions, flat.Plane.Normal).ConvertAll(cell => cell.Holes.Prepend(cell.Outline).SelectMany(FaceRegions.EdgesOf).ToList());
        foreach (var area in areas)
        {
            yield return new SurfacePiece(solid, flat.Face, area, PlaceOf(1 - solid, InsideOf(flat, _positions, area), flat));
        }
    }

    /// <summary>Where an area is, asked at points inside of it, the best one first.</summary>
    /// <remarks>
    ///     All of them have the same answer, or the area would have been cut. But the other solid may touch it at just one of these points,
    ///     with a corner. That one says nothing.
    /// </remarks>
    private SurfacePlace PlaceOf(int solid, IReadOnlyList<(Double3 Point, double Room)> points, Flat? on)
    {
        var part = 0.0;
        foreach (var (point, _) in points)
        {
            if (on?.InPlane.Find(other => other.Contains(point)) is { } same)
            {
                return Double3.Dot(same.Plane.Normal, on.Plane.Normal) > 0 ? SurfacePlace.OnSame : SurfacePlace.OnOpposite;
            }

            part = PartAround(solid, point);
            if (part is < 0.1 or > 0.9)
            {
                break;
            }
        }

        return part > 0.5 ? SurfacePlace.Inside : SurfacePlace.Outside;
    }

    // How much of the view from a point a solid's surface covers: 1 from inside, 0 from outside, and something between them for a
    // point on it. From the plane of a face the face is a line. Its triangles would each say something else then, because they
    // also cover the holes in the face.
    private double PartAround(int solid, Double3 point)
    {
        if (!_sides[solid].Box.Meets(new Box(point, point), 0))
        {
            return 0;
        }

        var sum = 0.0;
        foreach (var flat in _surfaces[solid] ??= [.. _sides[solid].Solid.Faces.SelectMany(face => FlatsOf(solid, face, false))])
        {
            var above = flat.Plane.DistanceTo(point);
            if (Math.Abs(above) <= _near)
            {
                sum += flat.Contains(point) ? above > 0 ? -Math.PI : Math.PI : 0;
                continue;
            }

            foreach (var corners in flat.Corners)
            {
                var a = corners[0] - point;
                var la = a.Length;
                var b = corners[1] - point;
                var lb = b.Length;
                for (var i = 2; i < corners.Length; i++)
                {
                    var c = corners[i] - point;
                    var lc = c.Length;
                    sum += Math.Atan2(Double3.Dot(a, Double3.Cross(b, c)),
                        la * lb * lc + Double3.Dot(a, b) * lc + Double3.Dot(b, c) * la + Double3.Dot(c, a) * lb);
                    (b, lb) = (c, lc);
                }
            }
        }

        return Math.Abs(sum) / (2 * Math.PI);
    }

    /// <summary>Points well inside of an area with how much room there is around them, the most first.</summary>
    private static List<(Double3 Point, double Room)> InsideOf(Flat flat, IReadOnlyDictionary<int, Double3> positions, IReadOnlyList<(int From, int To)> edges)
    {
        // On a line between two heights with corners the parts that are inside. The tallest few gaps are enough. Not in the
        // middle, because that is where other things on a grid like to be.
        const double part = 0.4371;
        var lines = edges.Select(edge => (A: flat.Flatten(positions[edge.From]), B: flat.Flatten(positions[edge.To]))).ToList();
        var heights = lines.Select(line => line.A.Y).Distinct().Order().ToList();
        var found = new List<(Double3 Point, double Room)>();
        foreach (var (low, high) in heights.Zip(heights.Skip(1)).OrderByDescending(gap => gap.Second - gap.First).Take(6))
        {
            var y = low + (high - low) * part;
            var crossings = lines.Where(line => line.A.Y > y != line.B.Y > y)
                .Select(line => line.A.X + (line.B.X - line.A.X) * (y - line.A.Y) / (line.B.Y - line.A.Y)).Order().ToList();
            for (var i = 0; i + 1 < crossings.Count; i += 2)
            {
                var width = crossings[i + 1] - crossings[i];
                found.Add((flat.Unflatten(new Double2(crossings[i] + width * part, y)), Math.Min(width, high - low)));
                found.Add((flat.Unflatten(new Double2(crossings[i] + width * (1 - part / 2), y)), Math.Min(width / 2, high - low)));
            }
        }

        found.Sort((a, b) => b.Room.CompareTo(a.Room));
        return found;
    }

    // Faces that nothing cuts. Neighbours are in the same place, or there would be a cut between them.
    private IEnumerable<SurfacePiece> Untouched(int solid, List<SolidFace> faces)
    {
        var parent = Enumerable.Range(0, faces.Count).ToArray();
        var firstAt = new Dictionary<SolidEdge, int>();
        var loops = faces.ConvertAll(face => _sides[solid].LoopsOf(face));
        for (var i = 0; i < faces.Count; i++)
        {
            foreach (var (from, to) in loops[i].SelectMany(FaceRegions.EdgesOf))
            {
                if (!firstAt.TryAdd(new SolidEdge(from, to), i))
                {
                    var (a, b) = (Root(firstAt[new SolidEdge(from, to)]), Root(i));
                    parent[Math.Max(a, b)] = Math.Min(a, b);
                }
            }
        }

        var places = new Dictionary<int, SurfacePlace>();
        foreach (var group in Enumerable.Range(0, faces.Count).Where(i => loops[i].Count > 0).GroupBy(Root))
        {
            var box = group.Select(i => Box.Around(loops[i].SelectMany(loop => loop).Select(vertex => _positions[vertex]))).Aggregate((all, next) => all.With(next));
            if (!box.Meets(_sides[1 - solid].Box, 0))
            {
                places[group.Key] = SurfacePlace.Outside;
                continue;
            }

            var points = group.Take(8).SelectMany(i => FlatsOf(solid, faces[i], false)).SelectMany(flat => InsideOf(flat, _positions, flat.Edges)).OrderByDescending(found => found.Room).ToList();
            places[group.Key] = PlaceOf(1 - solid, points, null);
        }

        for (var i = 0; i < faces.Count; i++)
        {
            if (loops[i].Count > 0)
            {
                yield return new SurfacePiece(solid, faces[i].Id, [.. loops[i].SelectMany(FaceRegions.EdgesOf).SelectMany(edge => Divide(edge.From, edge.To))], places[Root(i)]);
            }
        }

        int Root(int i)
        {
            while (parent[i] != i)
            {
                i = parent[i] = parent[parent[i]];
            }

            return i;
        }
    }

    // A face as flat areas: itself, or the triangles of a bent one. None when it is far from the other solid.
    private IEnumerable<Flat> FlatsOf(int solid, SolidFace face, bool onlyNear = true)
    {
        var side = _sides[solid];
        var loops = side.LoopsOf(face);
        if (loops.Count == 0)
        {
            yield break;
        }

        var corners = loops.SelectMany(loop => loop).Select(vertex => _positions[vertex]).ToArray();
        if (onlyNear && !Box.Around(corners).Meets(_sides[1 - solid].Box, _near))
        {
            yield break;
        }

        var normal = loops.Aggregate(Double3.Zero, (sum, loop) => sum + PolygonMath.AreaVector(loop.Select(vertex => _positions[vertex]).ToArray()));
        var plane = SolidPlane.FromPointNormal(PolygonMath.Center(corners), normal);
        if (corners.Length == 3 || corners.All(corner => Math.Abs(plane.DistanceTo(corner)) <= _near))
        {
            if (normal.Length > 0)
            {
                yield return new Flat(face.Id, loops, plane, _positions);
            }

            yield break;
        }

        var ids = side.NumbersOf(face);
        foreach (var triangle in _triangulator.Triangulate(side.Solid, face).Chunk(3))
        {
            List<int> loop = [ids[triangle[0]], ids[triangle[1]], ids[triangle[2]]];
            var area = PolygonMath.AreaVector(loop.Select(vertex => _positions[vertex]).ToArray());
            if (loop.Distinct().Count() == 3 && area.Length > 0)
            {
                yield return new Flat(face.Id, [loop], SolidPlane.FromPointNormal(_positions[loop[0]], area), _positions);
            }
        }
    }

    private static double DistanceTo(Double3 point, Double3 from, Double3 to)
    {
        var line = to - from;
        var at = Math.Clamp(Double3.Dot(point - from, line) / Math.Max(line.LengthSquared, 1e-18), 0, 1);
        return (from + line * at - point).Length;
    }

    private readonly record struct Box(Double3 Min, Double3 Max)
    {
        public static Box Around(IEnumerable<Double3> points)
        {
            Double3 min = new(double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity), max = -min;
            foreach (var p in points)
            {
                min = new Double3(Math.Min(min.X, p.X), Math.Min(min.Y, p.Y), Math.Min(min.Z, p.Z));
                max = new Double3(Math.Max(max.X, p.X), Math.Max(max.Y, p.Y), Math.Max(max.Z, p.Z));
            }

            return new Box(min, max);
        }

        public Box With(Box other)
        {
            return Around([Min, Max, other.Min, other.Max]);
        }

        public bool Meets(Box other, double reach)
        {
            return Min.X <= other.Max.X + reach && other.Min.X <= Max.X + reach && Min.Y <= other.Max.Y + reach && other.Min.Y <= Max.Y + reach
                   && Min.Z <= other.Max.Z + reach && other.Min.Z <= Max.Z + reach;
        }
    }

    /// <summary>One of the two solids, with its corners under the shared numbers.</summary>
    private sealed class Side
    {
        private readonly Dictionary<int, int>? _numbers;
        private readonly Dictionary<int, Double3> _positions;

        public Side(Solid solid, Dictionary<int, int>? numbers, Dictionary<int, Double3> positions)
        {
            (Solid, _numbers, _positions) = (solid, numbers, positions);
            Box = Box.Around(solid.Vertices.Select(vertex => (Double3)vertex.Position));
        }

        public Solid Solid
        {
            get;
        }

        public Box Box
        {
            get;
        }

        public int[] NumbersOf(SolidFace face)
        {
            return [.. face.Vertices.Select(vertex => _numbers?[vertex] ?? vertex)];
        }

        public List<List<int>> LoopsOf(SolidFace face)
        {
            var loops = new List<List<int>>();
            foreach (var outline in Solid.Loops(face))
            {
                var loop = new List<int>(outline.Length);
                foreach (var vertex in outline)
                {
                    var id = _numbers?[vertex] ?? vertex;
                    if (loop.Count == 0 || loop[^1] != id)
                    {
                        loop.Add(id);
                    }
                }

                while (loop.Count > 1 && loop[^1] == loop[0])
                {
                    loop.RemoveAt(loop.Count - 1);
                }

                if (loop.Count >= 3)
                {
                    loops.Add(loop);
                }
            }

            return loops;
        }
    }

    /// <summary>A flat face, or a triangle of a bent one.</summary>
    private sealed class Flat
    {
        private readonly Double2[][] _flat;
        private readonly Double3 _origin, _u, _v;

        public Flat(int face, List<List<int>> loops, SolidPlane plane, Dictionary<int, Double3> positions)
        {
            (Face, Loops, Plane) = (face, loops, plane);
            Edges = [.. loops.SelectMany(FaceRegions.EdgesOf)];
            Box = Box.Around(loops[0].Select(vertex => positions[vertex]));
            (_u, _v) = PolygonMath.PlaneAxes(plane.Normal);
            _origin = positions[loops[0][0]];
            _origin -= plane.Normal * plane.DistanceTo(_origin);
            Corners = [.. loops.Select(loop => loop.Select(vertex => positions[vertex]).ToArray())];
            _flat = Array.ConvertAll(Corners, loop => Array.ConvertAll(loop, Flatten));
            Least = new Double2(_flat[0].Min(p => p.X), _flat[0].Min(p => p.Y));
            Most = new Double2(_flat[0].Max(p => p.X), _flat[0].Max(p => p.Y));
        }

        public int Face
        {
            get;
        }

        public List<List<int>> Loops
        {
            get;
        }

        public SolidPlane Plane
        {
            get;
        }

        public List<(int From, int To)> Edges
        {
            get;
        }

        /// <summary>Where the corners are, loop by loop.</summary>
        public Double3[][] Corners
        {
            get;
        }

        public Box Box
        {
            get;
        }

        public Double2 Least
        {
            get;
        }

        public Double2 Most
        {
            get;
        }

        /// <summary>Where the surface of the other solid meets this one.</summary>
        public HashSet<SolidEdge> Cuts
        {
            get;
        } = [];

        /// <summary>The faces of the other solid that lie in the same plane and are near.</summary>
        public List<Flat> InPlane
        {
            get;
        } = [];

        public bool IsCut => Cuts.Count > 0 || InPlane.Count > 0;

        public Double2 Flatten(Double3 point)
        {
            return new Double2(Double3.Dot(point - _origin, _u), Double3.Dot(point - _origin, _v));
        }

        public Double3 Unflatten(Double2 point)
        {
            return _origin + _u * point.X + _v * point.Y;
        }

        public bool Contains(Double3 point)
        {
            // Inside of an odd number of outlines: the outer one, but no hole.
            var flat = Flatten(point);
            var inside = false;
            foreach (var loop in _flat)
            {
                inside ^= PolygonMath.Contains(loop, flat);
            }

            return inside;
        }
    }
}
