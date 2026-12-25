//
// SolidShading.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace Fluint.Layer.Levels.Geometry;

/// <summary>An edge that is only there because something round is made of flat faces.</summary>
/// <param name="Number">Its position in the edges of <see cref="Solid.Topology" />.</param>
/// <param name="Left">Where the face on one side looks.</param>
/// <param name="Right">Where the one on the other side looks.</param>
/// <param name="Room">
///     0 inside of something round. At a <i>seam</i>, where that ends at a flat face or a round edge at a round corner: how far away the next line is, in metres.
/// </param>
public readonly record struct SoftSolidEdge(int Number, Double3 Left, Double3 Right, double Room)
{
    /// <summary>Whether a drawing without light shows this edge with a thin line, as the plans of machines do.</summary>
    public bool IsSeam => Room > 0;
}

/// <summary>
///     What of a solid is round although it consists of flat parts: where its surface looks at every corner, and which of its edges nobody is meant to see.
///     Whoever draws or exports a solid asks this one, so that all of them agree.
/// </summary>
/// <remarks>
///     <para>
///         Faces with <see cref="SolidFace.Smooth" /> say so themselves. Two of them that share a mark are one surface. A face without a mark beside one goes on
///         into it when both nearly look the same way.
///     </para>
///     <para>
///         Of the others those are round that lie in a row with less than 24 degrees from one to the next: the sides of a cylinder with 16 of them, of an arch, a
///         pipe or a vase. A single bend, such as the ridge of a low roof, is no row, and neither is a low pyramid. A face that is much wider than its
///         neighbour in the row is a flat one where the row ends.
///     </para>
///     <para>
///         Where something round meets something flat, it looks exactly where the flat face does, and there is a seam. Around a rounded block the seams go on
///         over the round edges where those end at a round corner. A pill has none there, because nothing of it is flat. Every other edge is sharp.
///     </para>
/// </remarks>
public sealed class SolidShading
{
    /// <summary>Two faces that look to directions with a product between these can be parts of something round: less than 23.5 degrees, so that a cylinder with 16 sides is round and one with 15 is not, but not flat with each other.</summary>
    public const double Roundest = 0.917, Flattest = 0.9999;

    // A marked face and one without a mark, with less than 40 degrees between them.
    private const double GoesOn = 0.766;

    // Neighbours in a row are about equally wide.
    private const double Wider = 1.5;

    // The parts of a round edge are long, and those of the corner where it ends are short.
    private const double Longer = 3;

    // For solids with nothing round.
    private static readonly SolidShading None = new([], [], []);

    private readonly Dictionary<int, ImmutableArray<Double3>> _normals;
    private readonly Dictionary<SolidEdge, double> _soft;

    private SolidShading(Dictionary<int, ImmutableArray<Double3>> normals, Dictionary<SolidEdge, double> soft, ImmutableArray<SoftSolidEdge> edges)
    {
        (_normals, _soft, Edges) = (normals, soft, edges);
    }

    /// <summary>All edges that are soft, in the order of <see cref="Solid.Topology" />.</summary>
    public ImmutableArray<SoftSolidEdge> Edges
    {
        get;
    }

    /// <summary>Null when the solid has nothing round. Worked out once for each solid.</summary>
    public static SolidShading? Of(Solid solid)
    {
        ArgumentNullException.ThrowIfNull(solid);
        var shading = solid.Shading ??= new Finder(solid).Find();
        return shading == None ? null : shading;
    }

    /// <summary>For a round face: the direction of length 1 at each of its corners, in their order. Null for a flat one, which looks the same way everywhere.</summary>
    public ImmutableArray<Double3>? NormalsOf(SolidFace face)
    {
        ArgumentNullException.ThrowIfNull(face);
        return _normals.TryGetValue(face.Id, out var normals) ? normals : null;
    }

    /// <summary>Whether the surface goes on over an edge without a bend that anybody should see. That is so at a seam too.</summary>
    public bool IsSoft(SolidEdge edge)
    {
        return _soft.ContainsKey(edge);
    }

    /// <summary>See <see cref="SoftSolidEdge.IsSeam" />.</summary>
    public bool IsSeam(SolidEdge edge)
    {
        return _soft.TryGetValue(edge, out var room) && room > 0;
    }

    private sealed class Finder(Solid solid)
    {
        private readonly SolidHalfEdge[] _halfEdges = [.. solid.Topology.HalfEdges];
        private readonly Double3[] _areas = new Double3[solid.Faces.Length], _units = new Double3[solid.Faces.Length];

        // By half edge: the position of its face. By face: its first half edge, and whether it is a part of something round.
        private readonly int[] _faceOf = new int[solid.Topology.HalfEdges.Length], _first = new int[solid.Faces.Length];
        private readonly bool[] _isRound = new bool[solid.Faces.Length];

        public SolidShading Find()
        {
            var isMarked = false;
            for (var (face, at) = (0, 0); face < _first.Length; face++)
            {
                var own = solid.Faces[face];
                _first[face] = at;
                _areas[face] = PolygonMath.AreaVector(solid.Corners(own));
                _units[face] = _areas[face].Normalized();
                isMarked |= _isRound[face] = own.Smooth != 0;
                for (var end = at + own.Vertices.Length; at < end; at++)
                {
                    _faceOf[at] = face;
                }
            }

            var creases = Enumerable.Range(0, _halfEdges.Length).Where(IsCrease).ToList();
            if (creases.Count == 0 && !isMarked)
            {
                return None;
            }

            FindRows(creases);
            if (!isMarked && !Array.Exists(_isRound, isRound => isRound))
            {
                return None;
            }

            var isSoft = new bool[_halfEdges.Length];
            var previous = new int[_halfEdges.Length];
            for (var i = 0; i < _halfEdges.Length; i++)
            {
                previous[_halfEdges[i].Next] = i;
                isSoft[i] = _halfEdges[i].Twin >= 0 && IsOne(_faceOf[i], _faceOf[_halfEdges[i].Twin]);
            }

            var rooms = RoomsOf(isSoft);
            var (soft, edges) = (new Dictionary<SolidEdge, double>(), new List<SoftSolidEdge>());
            for (var i = 0; i < _halfEdges.Length; i++)
            {
                if (isSoft[i] && _halfEdges[i].Twin > i)
                {
                    var (edge, twin) = (new SolidEdge(_halfEdges[i].From, _halfEdges[i].To), _halfEdges[i].Twin);
                    if (soft.TryAdd(edge, rooms[i]))
                    {
                        edges.Add(new SoftSolidEdge(solid.Topology.Edges.AsSpan().BinarySearch(edge), _units[_faceOf[i]], _units[_faceOf[twin]], rooms[i]));
                    }
                }
            }

            var normals = new Dictionary<int, ImmutableArray<Double3>>();
            for (var face = 0; face < _first.Length; face++)
            {
                if (_isRound[face])
                {
                    normals.Add(solid.Faces[face].Id, [.. Enumerable.Range(_first[face], solid.Faces[face].Vertices.Length).Select(corner => NormalAt(corner, isSoft, previous))]);
                }
            }

            return new SolidShading(normals, soft, [.. edges.OrderBy(edge => edge.Number)]);
        }

        // Whether two faces without marks bend a little there.
        private bool IsCrease(int half)
        {
            if (_halfEdges[half].Twin < 0)
            {
                return false;
            }

            var (one, other) = (_faceOf[half], _faceOf[_halfEdges[half].Twin]);
            return one != other && solid.Faces[one].Smooth == 0 && solid.Faces[other].Smooth == 0 && Double3.Dot(_units[one], _units[other]) is > Roundest and < Flattest;
        }

        private void FindRows(List<int> creases)
        {
            // A face is in the middle of a row when it bends on two opposite sides that run in nearly the same direction.
            var round = new Queue<int>();
            foreach (var own in creases.GroupBy(half => _faceOf[half]))
            {
                var sides = own.ToArray();
                if (HasRow(sides))
                {
                    _isRound[own.Key] = true;
                    round.Enqueue(own.Key);
                }
            }

            // Those at its ends bend only on one side.
            var beside = creases.ToLookup(half => _faceOf[half]);
            while (round.TryDequeue(out var face))
            {
                foreach (var half in beside[face])
                {
                    var twin = _halfEdges[half].Twin;
                    if (!_isRound[_faceOf[twin]] && Width(twin) <= Width(half) * Wider)
                    {
                        _isRound[_faceOf[twin]] = true;
                        round.Enqueue(_faceOf[twin]);
                    }
                }
            }
        }

        private bool HasRow(int[] sides)
        {
            for (var i = 0; i < sides.Length; i++)
            {
                for (var j = i + 1; j < sides.Length; j++)
                {
                    if (Math.Abs(Double3.Dot(WayOf(sides[i]), WayOf(sides[j]))) > Roundest && Distance(sides[i], MiddleOf(sides[j])) > Solid.Tolerance
                        && Width(sides[i]) <= Wider * Math.Max(Width(_halfEdges[sides[i]].Twin), Width(_halfEdges[sides[j]].Twin)))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private bool IsOne(int a, int b)
        {
            if (a == b || (!_isRound[a] && !_isRound[b]))
            {
                return false;
            }

            var (one, other) = (solid.Faces[a].Smooth, solid.Faces[b].Smooth);
            return one != 0 && other != 0 ? (one & other) != 0 : Double3.Dot(_units[a], _units[b]) > (one == other ? Roundest : GoesOn);
        }

        // Finds the seams, and how far it is from each to the next line. For every other edge that is 0.
        private double[] RoomsOf(bool[] isSoft)
        {
            var (rooms, isSeam) = (new double[_halfEdges.Length], new bool[_halfEdges.Length]);
            var ends = new Queue<int>();
            var corners = new Dictionary<int, List<int>>();
            for (var i = 0; i < _halfEdges.Length; i++)
            {
                if (!isSoft[i])
                {
                    continue;
                }

                var (own, other) = (_faceOf[i], _faceOf[_halfEdges[i].Twin]);
                if (_isRound[own] != _isRound[other])
                {
                    Add(i);
                }
                else if (solid.Faces[own].Smooth != 0 && solid.Faces[other].Smooth != 0 && Width(i) > Width(_halfEdges[i].Twin) * Longer)
                {
                    foreach (var end in (ReadOnlySpan<int>)[_halfEdges[i].From, _halfEdges[i].To])
                    {
                        if (!corners.TryGetValue(end, out var there))
                        {
                            corners.Add(end, there = []);
                        }

                        there.Add(i);
                    }
                }
            }

            // From the seams at flat faces on over the round edges that end there. All seams around one round corner belong together: they come close to each
            // other at its tips, and a line with gaps there would look torn.
            var around = new List<List<int>>();
            while (ends.TryDequeue(out var start))
            {
                var (corner, next) = (new List<int>(), new Queue<int>([start]));
                while (next.TryDequeue(out var end))
                {
                    if (corners.Remove(end, out var there))
                    {
                        foreach (var half in there.Where(half => !isSeam[half]))
                        {
                            Add(half);
                            corner.Add(half);
                            next.Enqueue(_halfEdges[half].From);
                            next.Enqueue(_halfEdges[half].To);
                        }
                    }
                }

                if (corner.Count > 0)
                {
                    around.Add(corner);
                }
            }

            for (var i = 0; i < rooms.Length; i++)
            {
                if (isSeam[i] && _halfEdges[i].Twin > i)
                {
                    var room = Math.Min(RoomAt(i, isSoft, isSeam), RoomAt(_halfEdges[i].Twin, isSoft, isSeam));
                    rooms[i] = rooms[_halfEdges[i].Twin] = Math.Max(room, Solid.Tolerance);
                }
            }

            foreach (var corner in around)
            {
                // From its middle, because which side of a small face is opposite depends on the order of its corners, and that is another one behind a mirror.
                var middle = corner.Aggregate(Double3.Zero, (sum, half) => sum + MiddleOf(half)) / corner.Count;
                var most = Math.Max(corner.Max(half => Distance(half, middle)), Solid.Tolerance);
                corner.ForEach(half => rooms[half] = rooms[_halfEdges[half].Twin] = most);
            }

            return rooms;

            void Add(int half)
            {
                isSeam[half] = isSeam[_halfEdges[half].Twin] = true;
                ends.Enqueue(_halfEdges[half].From);
                ends.Enqueue(_halfEdges[half].To);
            }
        }

        // How far it is from a seam to the next line, on this side of it.
        private double RoomAt(int half, bool[] isSoft, bool[] isSeam)
        {
            if (!_isRound[_faceOf[half]])
            {
                return Width(half);
            }

            var at = half;
            for (var i = 0; i < _first.Length; i++)
            {
                at = Opposite(at);
                if (!isSoft[at] || isSeam[at])
                {
                    break;
                }

                at = _halfEdges[at].Twin;
            }

            return Distance(half, MiddleOf(at));
        }

        // The side of the same face that is farthest away.
        private int Opposite(int half)
        {
            var (first, count) = (_first[_faceOf[half]], solid.Faces[_faceOf[half]].Vertices.Length);
            return Enumerable.Range(first, count).MaxBy(other => Distance(half, MiddleOf(other)));
        }

        // How far a face reaches from one of its sides.
        private double Width(int half)
        {
            var (first, count, most) = (_first[_faceOf[half]], solid.Faces[_faceOf[half]].Vertices.Length, 0.0);
            for (var i = first; i < first + count; i++)
            {
                most = Math.Max(most, Distance(half, solid.Position(_halfEdges[i].From)));
            }

            return most;
        }

        private double Distance(int half, Double3 point)
        {
            return Double3.Cross(WayOf(half), point - solid.Position(_halfEdges[half].From)).Length;
        }

        private Double3 WayOf(int half)
        {
            return ((Double3)solid.Position(_halfEdges[half].To) - solid.Position(_halfEdges[half].From)).Normalized();
        }

        private Double3 MiddleOf(int half)
        {
            return ((Double3)solid.Position(_halfEdges[half].To) + solid.Position(_halfEdges[half].From)) / 2;
        }

        // From face to face around the corner, both ways, as long as the surface goes on. Large faces count more, so that a long flat part stays as it
        // is where it ends at many small ones. At the tip of a cone only the faces nearby count, or it would look like a ball.
        private Double3 NormalAt(int start, bool[] isSoft, int[] previous)
        {
            var own = _faceOf[start];
            var (round, flat) = (_areas[own], Double3.Zero);
            if (Walk(true))
            {
                Walk(false);
            }

            var sum = (flat == Double3.Zero ? round : flat).Normalized();
            return sum == Double3.Zero ? _units[own] : sum;

            // False when it came back to where it began.
            bool Walk(bool isForward)
            {
                var at = start;
                while (true)
                {
                    // The edge to the next face around this corner is the one that leaves here, or the one that arrives.
                    var over = isForward ? at : previous[at];
                    if (!isSoft[over])
                    {
                        return true;
                    }

                    at = isForward ? _halfEdges[_halfEdges[over].Twin].Next : _halfEdges[over].Twin;
                    if (at == start)
                    {
                        return false;
                    }

                    var face = _faceOf[at];
                    if (!_isRound[face])
                    {
                        flat += _units[face];
                        return true;
                    }

                    if (Double3.Dot(_units[face], _units[own]) > 0.5)
                    {
                        round += _areas[face];
                    }
                }
            }
        }
    }
}
