//
// ClearHoles.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Levels.Operations.Geometry;

/// <summary>Makes many straight holes in a solid at once, where that is simple.</summary>
/// <remarks>
///     A hole that begins inside one flat face, ends inside the solid or inside one opposite face, and touches nothing on
///     its way changes nothing but those faces. So its walls can be written down, and nothing has to be sawn. That is what
///     almost all holes of a row are like, and it makes a hundred of them as quick as one. The others are for the
///     <see cref="ISolidSubtractor" />.
/// </remarks>
internal static class ClearHoles
{
    // Less than this between a hole and something else is for the subtractor.
    private const double Gap = 1e-3;

    /// <param name="solid">A closed solid that faces outwards.</param>
    /// <param name="holes">Where each begins, on the surface, and how it goes in, in the space of the solid.</param>
    /// <param name="isThrough">Whether they come out on the other side, or have a floor.</param>
    /// <param name="material">Of the walls and floors.</param>
    /// <returns>The solid with the simple ones in it, and the numbers of those that are not in it.</returns>
    public static (Solid Solid, List<int> Left) Cut(Solid solid, IReadOnlyList<(Double3[] Outline, Double3 By)> holes, bool isThrough, string material)
    {
        var faces = solid.Faces.Select(face => (Face: face, Corners: solid.Corners(face))).Select(it => (it.Face, it.Corners, Box: Box.Around(it.Corners))).ToList();
        var made = new List<Hole>();
        var left = new List<int>();
        for (var i = 0; i < holes.Count; i++)
        {
            if (Find(holes[i].Outline, holes[i].By) is { } hole)
            {
                made.Add(hole);
            }
            else
            {
                left.Add(i);
            }
        }

        if (made.Count > 0 && Build(solid, made, material) is { } result)
        {
            return (result, left);
        }

        return (solid, [.. Enumerable.Range(0, holes.Count)]);

        Hole? Find(Double3[] outline, Double3 by)
        {
            var depth = by.Length;
            var normal = by / -depth;
            if (Double3.Dot(PolygonMath.AreaVector(outline), normal) < 0)
            {
                outline = [.. outline.Reverse()];
            }

            var (u, v) = PolygonMath.PlaneAxes(normal);
            var start = outline[0];
            var flat = Array.ConvertAll(outline, Flat);
            var box = Box.Around([.. outline, .. outline.Select(corner => corner + by)]);
            int? top = null, bottom = null;
            foreach (var (face, corners, around) in faces)
            {
                if (!box.Meets(around))
                {
                    continue;
                }

                var heights = Array.ConvertAll(corners, corner => Double3.Dot(corner - start, normal));
                var (lowest, highest) = (heights.Min(), heights.Max());
                if (lowest > Gap || highest < -depth - Gap)
                {
                    continue;
                }

                var shape = Array.ConvertAll(corners, Flat);
                if (Touch(shape, flat))
                {
                    return null;
                }

                var isAround = PolygonMath.Contains(shape, flat[0]);
                if (!isAround && !PolygonMath.Contains(flat, shape[0]))
                {
                    continue;
                }

                var looks = Double3.Dot(solid.Normal(face), normal);
                if (isAround && looks > 0.999999 && lowest > -Solid.Tolerance && highest < Solid.Tolerance && top == null)
                {
                    top = face.Id;
                }
                else if (isAround && isThrough && looks < -0.999999 && lowest > -depth - Solid.Tolerance && highest < -depth + Solid.Tolerance && bottom == null)
                {
                    bottom = face.Id;
                }
                else
                {
                    return null;
                }
            }

            if (top == null || bottom == null == isThrough || made.Exists(other => box.Meets(other.Box) && IsInTheWay(other)))
            {
                return null;
            }

            return new Hole(outline, by, box, top.Value, bottom);

            Double2 Flat(Double3 point)
            {
                return new Double2(Double3.Dot(point - start, u), Double3.Dot(point - start, v));
            }

            bool IsInTheWay(Hole other)
            {
                if (Math.Abs(Double3.Dot(other.By.Normalized(), normal)) < 0.999999)
                {
                    return true;
                }

                var shape = Array.ConvertAll(other.Outline, Flat);
                return Touch(shape, flat) || PolygonMath.Contains(shape, flat[0]) || PolygonMath.Contains(flat, shape[0]);
            }
        }
    }

    private static Solid? Build(Solid solid, List<Hole> holes, string material)
    {
        var vertices = solid.Vertices.ToList();
        var positions = vertices.ToDictionary(vertex => vertex.Id, vertex => (Double3)vertex.Position);
        var added = new List<SolidFace>();
        var openings = new Dictionary<int, List<IReadOnlyList<int>>>();
        var (nextVertex, nextFace) = (solid.NextVertexId, solid.NextFaceId);
        foreach (var hole in holes)
        {
            // Seen from outside, the outline goes round to the left.
            var above = Array.ConvertAll(hole.Outline, Add);
            var below = Array.ConvertAll(hole.Outline, corner => Add(corner + hole.By));
            for (var i = 0; i < above.Length; i++)
            {
                var next = (i + 1) % above.Length;
                added.Add(new SolidFace(nextFace++, [above[i], above[next], below[next], below[i]], material, TextureMapping.Default));
            }

            Open(hole.Top, [.. above.Reverse()]);
            if (hole.Bottom is { } bottom)
            {
                Open(bottom, below);
            }
            else
            {
                added.Add(new SolidFace(nextFace++, [.. below], material, TextureMapping.Default));
            }
        }

        var faces = solid.Faces.Select(face => openings.TryGetValue(face.Id, out var inFace)
            ? face with { Vertices = [.. FaceRegions.Join(face.Vertices, inFace, positions, solid.Normal(face))] }
            : face);
        var result = new Solid(vertices, [.. faces, .. added], solid.Orientation, nextVertex, nextFace);
        return result.Topology.IsClosed && result.Topology.CrowdedEdges.IsEmpty ? result : null;

        int Add(Double3 position)
        {
            var vertex = new SolidVertex(nextVertex++, position.ToVector3());
            vertices.Add(vertex);
            positions.Add(vertex.Id, vertex.Position);
            return vertex.Id;
        }

        void Open(int face, IReadOnlyList<int> outline)
        {
            if (!openings.TryGetValue(face, out var list))
            {
                openings.Add(face, list = []);
            }

            list.Add(outline);
        }
    }

    /// <summary>Whether two outlines cross or come closer than the gap.</summary>
    private static bool Touch(Double2[] some, Double2[] others)
    {
        var (left, right, low, high) = (others.Min(p => p.X) - Gap, others.Max(p => p.X) + Gap, others.Min(p => p.Y) - Gap, others.Max(p => p.Y) + Gap);
        for (var i = 0; i < some.Length; i++)
        {
            var (a, b) = (some[i], some[(i + 1) % some.Length]);
            if (Math.Max(a.X, b.X) < left || Math.Min(a.X, b.X) > right || Math.Max(a.Y, b.Y) < low || Math.Min(a.Y, b.Y) > high)
            {
                continue;
            }

            for (var j = 0; j < others.Length; j++)
            {
                var (c, d) = (others[j], others[(j + 1) % others.Length]);
                if ((Double2.Turn(a, b, c) > 0 != Double2.Turn(a, b, d) > 0 && Double2.Turn(c, d, a) > 0 != Double2.Turn(c, d, b) > 0)
                    || IsNear(a, c, d) || IsNear(b, c, d) || IsNear(c, a, b) || IsNear(d, a, b))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsNear(Double2 point, Double2 from, Double2 to)
    {
        var (x, y) = (to.X - from.X, to.Y - from.Y);
        var length = x * x + y * y;
        var at = length > 0 ? Math.Clamp(((point.X - from.X) * x + (point.Y - from.Y) * y) / length, 0, 1) : 0;
        var (dx, dy) = (point.X - from.X - at * x, point.Y - from.Y - at * y);
        return dx * dx + dy * dy < Gap * Gap;
    }

    private sealed record Hole(Double3[] Outline, Double3 By, Box Box, int Top, int? Bottom);

    private readonly record struct Box(Double3 Min, Double3 Max)
    {
        public static Box Around(Double3[] points)
        {
            return new Box(new Double3(points.Min(p => p.X), points.Min(p => p.Y), points.Min(p => p.Z)),
                new Double3(points.Max(p => p.X), points.Max(p => p.Y), points.Max(p => p.Z)));
        }

        public bool Meets(Box other)
        {
            return Min.X < other.Max.X + Gap && other.Min.X < Max.X + Gap && Min.Y < other.Max.Y + Gap && other.Min.Y < Max.Y + Gap
                   && Min.Z < other.Max.Z + Gap && other.Min.Z < Max.Z + Gap;
        }
    }
}
