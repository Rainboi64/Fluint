//
// SolidEdits.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Levels.Operations.Geometry;

/// <summary>Changes to a solid as pure functions: a solid goes in, another one comes out.</summary>
internal static class SolidEdits
{
    /// <summary>Moves every point of an object with a function from world space to world space.</summary>
    /// <param name="mirrors">Whether the function mirrors. The faces must then be turned around.</param>
    public static (Solid Solid, Pose Pose) Map(Solid solid, Pose pose, Func<Double3, Double3> map, bool mirrors)
    {
        var moved = pose with { Position = map(pose.Position).ToVector3() };
        var result = solid.WithPositions(vertex => moved.ToLocal(map(pose.ToWorld(vertex.Position))).ToVector3());
        return (mirrors ? result.Reversed(solid.Orientation) : result, moved);
    }

    public static Solid MoveVertices(Solid solid, IReadOnlySet<int> vertices, Double3 offset)
    {
        return Rebridge(solid.WithPositions(vertex => vertices.Contains(vertex.Id)
            ? (vertex.Position + offset).ToVector3()
            : vertex.Position));
    }

    /// <summary>
    ///     Joins the holes of faces to their outlines anew, for after vertices were moved: a hole or a corner may
    ///     have come to lie on the old bridge.
    /// </summary>
    public static Solid Rebridge(Solid solid)
    {
        var positions = Positions(solid);
        return solid.WithFaces(face =>
        {
            var loops = solid.Loops(face);
            var joined = loops.Length < 2 ? null : Join(loops, positions, solid.Normal(face));

            // Shorter means that a hole could not be reached. The old outline stays, and validation reports it.
            return joined == null || joined.Count < face.Vertices.Length ? face : face with { Vertices = [.. joined] };
        });
    }

    private static List<int> Join(ImmutableArray<ImmutableArray<int>> loops, IReadOnlyDictionary<int, Double3> positions,
        Double3 normal)
    {
        return FaceRegions.Join(loops[0], loops.Skip(1).Select(loop => (IReadOnlyList<int>)loop), positions, normal);
    }

    private static Dictionary<int, Double3> Positions(Solid solid)
    {
        return solid.Vertices.ToDictionary(vertex => vertex.Id, vertex => (Double3)vertex.Position);
    }

    /// <summary>
    ///     Moves faces along their normal and puts new faces between where they were and where they are.
    ///     Neighbouring faces move as one piece, along their average normal.
    /// </summary>
    public static Solid Extrude(Solid solid, IReadOnlyList<int> faces, double distance)
    {
        var topology = solid.Topology;
        var builder = new SolidBuilder(solid);
        foreach (var region in Regions(solid, faces))
        {
            var sum = Double3.Zero;
            foreach (var id in region)
            {
                sum += PolygonMath.AreaVector(solid.Corners(solid.Face(id)));
            }

            if (sum.Length < 1e-9)
            {
                throw new LevelEditException("no_direction",
                    $"The faces {string.Join(", ", region)} look in opposite directions, so there is no way \"out\".",
                    "Extrude them one at a time, or use move_elements.");
            }

            var offset = sum.Normalized() * distance;
            var rim = region.SelectMany(topology.Around)
                .Where(half => topology.FaceAcross(half) is not { } other || !region.Contains(other)).ToList();
            foreach (var half in rim)
            {
                CheckFold(solid, half, offset);
            }

            // Vertices that other faces need as well stay behind, and the region gets copies. The rest just move.
            var outside = solid.Faces.Where(face => !region.Contains(face.Id)).SelectMany(face => face.Vertices)
                .Concat(rim.SelectMany(half => new[] { half.From, half.To })).ToHashSet();
            var moved = new Dictionary<int, int>();
            foreach (var vertex in region.SelectMany(id => solid.Face(id).Vertices).Distinct())
            {
                var target = (solid.Position(vertex) + offset).ToVector3();
                if (outside.Contains(vertex))
                {
                    moved.Add(vertex, builder.AddVertex(target));
                }
                else
                {
                    builder.MoveVertex(vertex, target);
                    moved.Add(vertex, vertex);
                }
            }

            foreach (var id in region)
            {
                var face = solid.Face(id);
                builder.SetFace(face with { Vertices = [.. face.Vertices.Select(vertex => moved[vertex])] });
            }

            foreach (var half in rim)
            {
                var face = solid.Face(half.FaceId);
                builder.AddFace([half.From, half.To, moved[half.To], moved[half.From]], face.Material, face.Mapping);
            }
        }

        return builder.Build();
    }

    /// <summary>Shrinks each face within its own plane and fills the space around it with new faces.</summary>
    public static Solid Inset(Solid solid, IReadOnlyList<int> faces, double distance)
    {
        var builder = new SolidBuilder(solid);
        foreach (var id in faces)
        {
            var face = solid.Face(id);
            var loops = solid.Loops(face);
            var outlines = loops.Select(loop => solid.Corners(face with { Vertices = loop })).ToList();
            var normal = solid.Normal(face);
            if (ShrinkAll(outlines, normal, distance) is not { } inner)
            {
                // Find the widest rim that fits by halving the interval; quicker to write than to derive.
                var (fits, tooWide) = (0.0, distance);
                for (var i = 0; i < 30; i++)
                {
                    var middle = (fits + tooWide) / 2;
                    (fits, tooWide) = ShrinkAll(outlines, normal, middle) == null ? (fits, middle) : (middle, tooWide);
                }

                throw new LevelEditException("too_wide", string.Create(CultureInfo.InvariantCulture,
                        $"A rim of {distance} m does not fit into face {id}."),
                    string.Create(CultureInfo.InvariantCulture, $"Use less than {Math.Floor(fits * 1000) / 1000} m."));
            }

            // A rim along the outline and one around every hole.
            var positions = new Dictionary<int, Double3>();
            var innerLoops = ImmutableArray.CreateBuilder<ImmutableArray<int>>();
            foreach (var (loop, points) in loops.Zip(inner))
            {
                var ids = points.Select(builder.AddVertex).ToArray();
                innerLoops.Add([.. ids]);
                for (var i = 0; i < ids.Length; i++)
                {
                    var next = (i + 1) % ids.Length;
                    positions.Add(ids[i], points[i]);
                    builder.AddFace([loop[i], loop[next], ids[next], ids[i]], face.Material, face.Mapping);
                }
            }

            builder.SetFace(face with { Vertices = [.. Join(innerLoops.ToImmutable(), positions, normal)] });
        }

        return builder.Build();
    }

    public static Solid DeleteFaces(Solid solid, IReadOnlyList<int> faces)
    {
        var builder = new SolidBuilder(solid);
        foreach (var id in faces)
        {
            builder.RemoveFace(id);
        }

        return builder.Build();
    }

    /// <summary>Cuts faces into triangles between the corners they have. The first triangle keeps the face's id.</summary>
    /// <returns>The solid, and the faces that were left whole because their outline cannot be cut up.</returns>
    public static (Solid Solid, List<int> Whole) Triangulate(Solid solid, IReadOnlyList<int> faces, ISolidTriangulator triangulator)
    {
        var builder = new SolidBuilder(solid);
        var whole = new List<int>();
        foreach (var id in faces)
        {
            var face = solid.Face(id);
            var triangles = triangulator.Triangulate(solid, face);
            if (triangles.Length != (face.Vertices.Length - 2) * 3)
            {
                whole.Add(id); // Triangles without area were left out. Without them the solid would be open here.
                continue;
            }

            for (var i = 0; i < triangles.Length; i += 3)
            {
                int[] corners = [face.Vertices[triangles[i]], face.Vertices[triangles[i + 1]], face.Vertices[triangles[i + 2]]];
                if (i == 0)
                {
                    builder.SetFace(face with { Vertices = [.. corners] });
                }
                else
                {
                    builder.AddFace(corners, face.Material, face.Mapping);
                }
            }
        }

        return (builder.Build(), whole);
    }

    /// <summary>Replaces several vertices by the first of them, at a new position.</summary>
    public static Solid MergeVertices(Solid solid, IReadOnlyList<int> vertices, Double3 at)
    {
        var keep = vertices[0];
        var gone = vertices.ToHashSet();
        var builder = new SolidBuilder(solid);
        builder.MoveVertex(keep, at.ToVector3());
        var positions = Positions(solid);
        positions[keep] = at;
        foreach (var face in solid.Faces.Where(face => face.Vertices.Any(gone.Contains)))
        {
            // Where the outline now passes the same vertex twice, it falls into several outlines. Those with fewer
            // than three corners are lines and disappear.
            var loops = solid.Loops(face);
            var outlines = loops.SelectMany(loop => Solid.SeparateLoops([.. loop.Select(vertex => gone.Contains(vertex) ? keep : vertex)]))
                .Select(outline => outline.ToList()).ToList();
            if (loops.Length > 1)
            {
                outlines = FaceRegions.ToOutlines(outlines.SelectMany(FaceRegions.EdgesOf), positions, solid.Normal(face));
            }

            builder.RemoveFace(face.Id);
            for (var i = 0; i < outlines.Count; i++)
            {
                if (i == 0)
                {
                    builder.SetFace(face with { Vertices = [.. outlines[i]] });
                }
                else
                {
                    builder.AddFace(outlines[i].ToArray(), face.Material, face.Mapping);
                }
            }
        }

        // Two faces with the same corners and opposite fronts enclose nothing. Remove such pairs.
        var byOutline = new Dictionary<string, int>();
        foreach (var face in builder.Faces.Values.ToArray())
        {
            if (byOutline.Remove(Key(face.Vertices.Reverse()), out var partner))
            {
                builder.RemoveFace(face.Id);
                builder.RemoveFace(partner);
            }
            else
            {
                byOutline[Key(face.Vertices)] = face.Id;
            }
        }

        return builder.Build();
    }

    private static string Key(IEnumerable<int> outline)
    {
        // The same outline can start at any corner, so start at the smallest id.
        var ids = outline.ToArray();
        var start = Array.IndexOf(ids, ids.Min());
        return string.Join(",", ids.Skip(start).Concat(ids.Take(start)));
    }

    private static List<Double3[]>? ShrinkAll(List<Double3[]> outlines, Double3 normal, double distance)
    {
        var inner = new List<Double3[]>();
        foreach (var outline in outlines)
        {
            if (Shrink(outline, normal, distance, inner.Count > 0) is not { } points)
            {
                return null;
            }

            inner.Add(points);
        }

        // The rims of the outline and of the holes grow towards each other and may not meet.
        var flat = inner.ConvertAll(points => Array.ConvertAll(points, Flat));
        for (var i = 0; i < flat.Count; i++)
        {
            for (var j = 0; j < i; j++)
            {
                if (Array.Exists(flat[i], point => PolygonMath.Contains(flat[j], point) != (j == 0))
                    || Array.Exists(flat[j], point => PolygonMath.Contains(flat[i], point)) || Cross(flat[i], flat[j]))
                {
                    return null;
                }
            }
        }

        return inner;

        Double2 Flat(Double3 point)
        {
            var (u, v) = PolygonMath.PlaneAxes(normal);
            return new Double2(Double3.Dot(point - outlines[0][0], u), Double3.Dot(point - outlines[0][0], v));
        }

        static bool Cross(Double2[] first, Double2[] second)
        {
            for (var i = 0; i < first.Length; i++)
            {
                var (a, b) = (first[i], first[(i + 1) % first.Length]);
                for (var j = 0; j < second.Length; j++)
                {
                    var (c, d) = (second[j], second[(j + 1) % second.Length]);
                    if (Double2.Turn(a, b, c) > 0 != Double2.Turn(a, b, d) > 0 && Double2.Turn(c, d, a) > 0 != Double2.Turn(c, d, b) > 0)
                    {
                        return true;
                    }
                }
            }

            return false;
        }
    }

    // A hole's outline runs the other way around, so its rim grows outwards.
    private static Double3[]? Shrink(Double3[] corners, Double3 normal, double distance, bool isHole)
    {
        var inner = new Double3[corners.Length];
        for (var i = 0; i < corners.Length; i++)
        {
            var before = Double3.Cross(normal, corners[i] - corners[(i + corners.Length - 1) % corners.Length]).Normalized();
            var after = Double3.Cross(normal, corners[(i + 1) % corners.Length] - corners[i]).Normalized();
            var alignment = 1 + Double3.Dot(before, after);
            if (alignment < 1e-6)
            {
                return null; // The outline turns straight back here.
            }

            // The point that has moved by "distance" away from both edges (a mitre).
            inner[i] = corners[i] + (before + after) * (distance / alignment);
        }

        for (var i = 0; i < corners.Length; i++)
        {
            var next = (i + 1) % corners.Length;
            var direction = (corners[next] - corners[i]).Normalized();
            if (Double3.Dot(inner[next] - inner[i], direction) <= Solid.Tolerance)
            {
                return null; // This edge has shrunk to nothing or turned around.
            }
        }

        if (isHole)
        {
            return inner;
        }

        var axes = PolygonMath.PlaneAxes(normal);
        var outline = PolygonMath.Flatten(corners, normal);
        return inner.All(point => PolygonMath.Contains(outline, new Double2(
            Double3.Dot(point - corners[0], axes.U), Double3.Dot(point - corners[0], axes.V))))
            ? inner
            : null;
    }

    // The new side starts at an edge and has to go through the material when pushing in, and through empty space when
    // pulling out. Whether it does depends on how the face behind the edge leans.
    private static void CheckFold(Solid solid, SolidHalfEdge half, Double3 offset)
    {
        if (solid.Topology.FaceAcross(half) is not { } neighbour)
        {
            return;
        }

        var normal = solid.Normal(solid.Face(half.FaceId));
        var beside = solid.Normal(solid.Face(neighbour));
        Double3 along = solid.Position(half.To) - solid.Position(half.From);
        var bend = Double3.Dot(beside, Double3.Cross(normal, along.Normalized())); // Below 0 the edge sticks out.
        var lean = Double3.Dot(offset.Normalized(), beside); // Above 0 the way leads to the neighbour's outside.
        var pushesIn = Double3.Dot(offset, normal) < 0;
        if (pushesIn ? bend < -1e-4 && lean > -1e-4 : bend > 1e-4 && lean < 1e-4)
        {
            throw new LevelEditException("folds_over",
                $"The new side at edge {new SolidEdge(half.From, half.To)} would cut into face {neighbour} or lie flat against it.",
                "To make the block shorter or longer, use move_elements on the face. To make a pit, inset the face first and extrude the inner part.");
        }
    }

    private static List<ImmutableHashSet<int>> Regions(Solid solid, IReadOnlyList<int> faces)
    {
        var waiting = new SortedSet<int>(faces);
        var regions = new List<ImmutableHashSet<int>>();
        while (waiting.Count > 0)
        {
            var region = ImmutableHashSet.CreateBuilder<int>();
            var queue = new Queue<int>([waiting.Min]);
            waiting.Remove(waiting.Min);
            while (queue.TryDequeue(out var id))
            {
                region.Add(id);
                foreach (var half in solid.Topology.Around(id))
                {
                    if (solid.Topology.FaceAcross(half) is { } other && waiting.Remove(other))
                    {
                        queue.Enqueue(other);
                    }
                }
            }

            regions.Add(region.ToImmutable());
        }

        return regions;
    }
}
