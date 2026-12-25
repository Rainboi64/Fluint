//
// SolidDivider.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Levels.Operations.Geometry;

/// <summary>Divides the faces of a solid along planes at even distances. It stays one solid of the same shape.</summary>
/// <remarks>
///     <para>
///         <b>How.</b> One direction after the other. Every face is divided from its lowest plane to its highest. An edge
///         that a plane crosses gets one new vertex, and both faces beside the edge use the same one: they meet the planes in
///         the same order, so they ask for the same piece of the edge. That is why no crack and no T-shaped joint can come up.
///     </para>
///     <para>
///         <b>Ids.</b> All vertices and faces stay. The first piece of a face keeps its id, and all pieces keep its material
///         and texture settings.
///     </para>
/// </remarks>
internal static class SolidDivider
{
    /// <summary>More faces than this are refused. A block in 32 × 32 × 32 parts has about 6000.</summary>
    public const int MostFaces = 50_000;

    // Lines nearer to each other than this would run into the same corners.
    private const double LeastDistance = 10 * Solid.Tolerance;

    /// <param name="solid">Hollow, concave and open ones are fine too.</param>
    /// <param name="directions">The length of each is 1; relative to the solid. And into how many parts it is divided along it.</param>
    /// <param name="name">For the messages.</param>
    /// <exception cref="LevelEditException">The parts would be too small, or too many.</exception>
    public static Solid Divide(Solid solid, IEnumerable<(Double3 Along, int Parts)> directions, string name)
    {
        var positions = solid.Vertices.ToDictionary(vertex => vertex.Id, vertex => (Double3)vertex.Position);
        var (nextVertex, nextFace) = (solid.NextVertexId, solid.NextFaceId);
        var faces = solid.Faces.ToList();
        foreach (var (along, parts) in directions.Where(direction => direction.Parts > 1))
        {
            var pass = new Pass(positions, along, solid.Vertices.Select(vertex => vertex.Id), parts, nextVertex, nextFace);
            if (pass.Distance < LeastDistance)
            {
                throw new LevelEditException("too_small", FormattableString.Invariant($"{parts} parts of {name} would be {pass.Distance * 1000:0.##} mm each."), "Use fewer parts.");
            }

            var divided = new List<SolidFace>(faces.Count * 2);
            foreach (var face in faces)
            {
                pass.Divide(face, divided);
                if (divided.Count > MostFaces)
                {
                    throw new LevelEditException("too_many", $"{name} would have more than {MostFaces} faces.", "Use fewer parts.");
                }
            }

            (faces, nextVertex, nextFace) = (divided, pass.NextVertex, pass.NextFace);
        }

        return faces.Count == solid.Faces.Length ? solid
            : new Solid(positions.Select(pair => new SolidVertex(pair.Key, pair.Value.ToVector3())), faces, solid.Orientation, nextVertex, nextFace);
    }

    /// <summary>All planes of one direction.</summary>
    private sealed class Pass
    {
        private readonly Double3 _along;
        private readonly Dictionary<(SolidEdge Edge, int Plane), int> _crossings = [];

        // How far each vertex is along the direction, and for the new ones the plane they are in.
        private readonly Dictionary<int, double> _heights;
        private readonly double _least;
        private readonly int _parts;
        private readonly Dictionary<int, int> _planes = [];
        private readonly Dictionary<int, Double3> _positions;

        public Pass(Dictionary<int, Double3> positions, Double3 along, IEnumerable<int> all, int parts, int nextVertex, int nextFace)
        {
            (_positions, _along, _parts, NextVertex, NextFace) = (positions, along, parts, nextVertex, nextFace);
            _heights = positions.ToDictionary(pair => pair.Key, pair => Double3.Dot(pair.Value, along));
            var (least, most) = (double.PositiveInfinity, double.NegativeInfinity);
            foreach (var vertex in all)
            {
                (least, most) = (Math.Min(least, _heights[vertex]), Math.Max(most, _heights[vertex]));
            }

            (_least, Distance) = (least, (most - least) / parts);
        }

        /// <summary>From one plane to the next.</summary>
        public double Distance { get; }

        public int NextFace { get; private set; }

        public int NextVertex { get; private set; }

        public void Divide(SolidFace face, List<SolidFace> into)
        {
            // Below: the pieces that reach the plane at which the loop is. Everything under it is done.
            List<IReadOnlyList<int>> rest = [face.Vertices];
            var isFirst = true;
            var (from, to) = (face.Vertices.Min(vertex => _heights[vertex]), face.Vertices.Max(vertex => _heights[vertex]));
            var last = Math.Min(_parts - 1, (int)Math.Ceiling((to - _least) / Distance));
            for (var plane = Math.Max(1, (int)Math.Floor((from - _least) / Distance)); plane <= last && rest.Count > 0; plane++)
            {
                var above = new List<IReadOnlyList<int>>();
                foreach (var piece in rest)
                {
                    var (hasFront, hasBack) = (false, false);
                    foreach (var vertex in piece)
                    {
                        var side = SideOf(vertex, plane);
                        (hasFront, hasBack) = (hasFront || side > 0, hasBack || side < 0);
                    }

                    if (hasFront && hasBack)
                    {
                        Divide(piece, plane, above, Done);
                    }
                    else if (hasFront)
                    {
                        above.Add(piece);
                    }
                    else
                    {
                        Done(piece);
                    }
                }

                rest = above;
            }

            rest.ForEach(Done);

            void Done(IReadOnlyList<int> piece)
            {
                into.Add(ReferenceEquals(piece, face.Vertices) || piece.Count == face.Vertices.Length && piece.SequenceEqual(face.Vertices)
                    ? face : face with { Id = isFirst ? face.Id : NextFace++, Vertices = [.. piece] });
                isFirst = false;
            }
        }

        private void Divide(IReadOnlyList<int> piece, int plane, List<IReadOnlyList<int>> above, Action<IReadOnlyList<int>> done)
        {
            var loops = Solid.SeparateLoops(piece).Select(loop => WithCrossings(loop, plane)).ToList();
            if (loops is [var outline] && outline.Count(vertex => SideOf(vertex, plane) == 0) == 2)
            {
                // Nearly always: the line goes in at one place and out at another.
                var first = outline.FindIndex(vertex => SideOf(vertex, plane) == 0);
                var second = outline.FindIndex(first + 1, vertex => SideOf(vertex, plane) == 0);
                var between = outline.GetRange(first, second - first + 1);
                List<int> around = [.. outline.Skip(second), .. outline.Take(first + 1)];
                var isAbove = SideOf(between[1], plane) > 0;
                above.Add(isAbove ? between : around);
                done(isAbove ? around : between);
                return;
            }

            var sides = loops.SelectMany(loop => loop).Distinct().ToDictionary(vertex => vertex, vertex => SideOf(vertex, plane));
            var (front, back, normal) = SolidSplitter.DivideFace(loops, sides, _positions, _along);
            above.AddRange(FaceRegions.ToOutlines(front, _positions, normal));
            FaceRegions.ToOutlines(back, _positions, normal).ForEach(done);
        }

        private List<int> WithCrossings(IReadOnlyList<int> loop, int plane)
        {
            var all = new List<int>(loop.Count + 2);
            foreach (var (from, to) in FaceRegions.EdgesOf(loop))
            {
                all.Add(from);
                if (SideOf(from, plane) * SideOf(to, plane) < 0)
                {
                    all.Add(Crossing(new SolidEdge(from, to), plane));
                }
            }

            return all;
        }

        private int Crossing(SolidEdge edge, int plane)
        {
            if (_crossings.TryGetValue((edge, plane), out var known))
            {
                return known;
            }

            // Always from the smaller id to the larger, so the rounding does not depend on the face.
            var (a, b) = (_heights[edge.A], _heights[edge.B]);
            Double3 at = (_positions[edge.A] + (_positions[edge.B] - _positions[edge.A]) * ((HeightOf(plane) - a) / (b - a))).ToVector3();
            var vertex = NextVertex++;
            _crossings.Add((edge, plane), vertex);
            (_positions[vertex], _heights[vertex], _planes[vertex]) = (at, Double3.Dot(at, _along), plane);
            return vertex;
        }

        private double HeightOf(int plane)
        {
            return _least + plane * Distance;
        }

        /// <summary>1 above a plane, -1 below it, 0 in it.</summary>
        private int SideOf(int vertex, int plane)
        {
            if (_planes.TryGetValue(vertex, out var own))
            {
                return Math.Sign(own - plane);
            }

            var above = _heights[vertex] - HeightOf(plane);
            return above > Solid.Tolerance ? 1 : above < -Solid.Tolerance ? -1 : 0;
        }
    }
}
