//
// Shapes.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Growing;

/// <summary>The best answer so far. Two that are equally far away are told apart by where they come from, never by who came first.</summary>
internal struct Best
{
    public double Distance = double.PositiveInfinity;
    public Double3 Position;
    public Double3 Direction;
    public (int Part, int Piece, int Triangle) From;

    public Best()
    {
    }
}

/// <summary>The triangles of one solid. Made when somebody asks for the first time, on whatever thread that is.</summary>
internal sealed class SolidShapeMesh(Solid solid, ISolidTriangulator triangulator)
{
    private readonly Lazy<(Double3[] Corners, Double3[] Normals, BoxTree Tree)> _mesh = new(() =>
    {
        var corners = new List<Double3>();
        var normals = new List<Double3>();
        foreach (var face in solid.Faces)
        {
            var all = solid.Corners(face);
            var indices = triangulator.Triangulate(solid, face);
            for (var i = 0; i + 2 < indices.Length; i += 3)
            {
                var (a, b, c) = (all[indices[i]], all[indices[i + 1]], all[indices[i + 2]]);
                var normal = Double3.Cross(b - a, c - a);
                if (normal.LengthSquared > 1e-20) // One without an area has no direction either.
                {
                    corners.AddRange([a, b, c]);
                    normals.Add(normal.Normalized());
                }
            }
        }

        var boxes = new Box[normals.Count];
        for (var i = 0; i < boxes.Length; i++)
        {
            boxes[i] = Box.Around([corners[i * 3], corners[i * 3 + 1], corners[i * 3 + 2]]);
        }

        return ([.. corners], [.. normals], new BoxTree(boxes));
    }, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>Around its corners, which is known without the triangles.</summary>
    public Box Bounds
    {
        get;
    } = Box.Around(solid.Vertices.Select(vertex => (Double3)vertex.Position));

    /// <param name="point">In the space of the solid.</param>
    /// <param name="along">The same, or zero.</param>
    /// <param name="part">Which part of the surface this is.</param>
    /// <param name="piece">Which piece in it.</param>
    /// <param name="best">Replaced when something nearer is found.</param>
    /// <returns>Whether it was replaced.</returns>
    public bool Find(Double3 point, Double3 along, int part, int piece, ref Best best)
    {
        var (corners, normals, tree) = _mesh.Value;
        var found = best;
        var isNew = false;
        tree.Search(point, along, () => found.Distance, triangle =>
        {
            var (a, b, c, normal) = (corners[triangle * 3], corners[triangle * 3 + 1], corners[triangle * 3 + 2], normals[triangle]);
            Double3 at;
            double distance;
            if (along == Double3.Zero)
            {
                at = Nearest(point, a, b, c);
                distance = (at - point).Length;
            }
            else if (Double3.Dot(normal, along) is var facing && facing > 1e-6)
            {
                var way = Double3.Dot(a - point, normal) / facing;
                at = point + along * way;
                distance = Math.Abs(way);
                if (!Contains(at, a, b, c, normal))
                {
                    return;
                }
            }
            else
            {
                return;
            }

            if (distance < found.Distance || (distance == found.Distance && (part, piece, triangle).CompareTo(found.From) < 0))
            {
                found = new Best { Distance = distance, Position = at, Direction = normal, From = (part, piece, triangle) };
                isNew = true;
            }
        });
        best = found;
        return isNew;
    }

    // A little larger than it is, so that a line exactly along the edge between two triangles meets one of them.
    private static bool Contains(Double3 p, Double3 a, Double3 b, Double3 c, Double3 normal)
    {
        return Side(a, b) && Side(b, c) && Side(c, a);

        bool Side(Double3 from, Double3 to)
        {
            var edge = to - from;
            return Double3.Dot(Double3.Cross(edge, p - from), normal) >= -1e-6 * edge.Length;
        }
    }

    // From "Real-Time Collision Detection" by Christer Ericson, 5.1.5.
    private static Double3 Nearest(Double3 p, Double3 a, Double3 b, Double3 c)
    {
        var (ab, ac, ap) = (b - a, c - a, p - a);
        var (d1, d2) = (Double3.Dot(ab, ap), Double3.Dot(ac, ap));
        if (d1 <= 0 && d2 <= 0)
        {
            return a;
        }

        var bp = p - b;
        var (d3, d4) = (Double3.Dot(ab, bp), Double3.Dot(ac, bp));
        if (d3 >= 0 && d4 <= d3)
        {
            return b;
        }

        var vc = d1 * d4 - d3 * d2;
        if (vc <= 0 && d1 >= 0 && d3 <= 0)
        {
            return a + ab * (d1 / (d1 - d3));
        }

        var cp = p - c;
        var (d5, d6) = (Double3.Dot(ab, cp), Double3.Dot(ac, cp));
        if (d6 >= 0 && d5 <= d6)
        {
            return c;
        }

        var vb = d5 * d2 - d1 * d6;
        if (vb <= 0 && d2 >= 0 && d6 <= 0)
        {
            return a + ac * (d2 / (d2 - d6));
        }

        var va = d3 * d6 - d5 * d4;
        if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0)
        {
            return b + (c - b) * ((d4 - d3) / (d4 - d3 + (d5 - d6)));
        }

        var sum = 1 / (va + vb + vc);
        return a + ab * (vb * sum) + ac * (vc * sum);
    }
}

/// <summary>Solids with their places, for example all pieces of a living object. Everything that stands on it shares it.</summary>
internal sealed class Shape(ImmutableArray<(SolidShapeMesh Mesh, Pose Pose)> pieces, string fingerprint)
{
    private readonly Lazy<BoxTree> _tree = new(() => new BoxTree([.. pieces.Select(piece =>
        Box.Around(piece.Mesh.Bounds.Corners().Select(corner => piece.Pose.ToWorld(corner))))]), LazyThreadSafetyMode.ExecutionAndPublication);

    public string Fingerprint => fingerprint;

    public Box? Bounds => _tree.Value.Bounds;

    public bool Find(Double3 point, Double3 along, int part, ref Best best)
    {
        var found = best;
        var isNew = false;
        _tree.Value.Search(point, along, () => found.Distance, index =>
        {
            var (mesh, pose) = pieces[index];
            if (mesh.Find(pose.ToLocal(point), along == Double3.Zero ? along : pose.DirectionToLocal(along), part, index, ref found))
            {
                (found.Position, found.Direction) = (pose.ToWorld(found.Position), pose.DirectionToWorld(found.Direction));
                isNew = true;
            }
        });
        best = found;
        return isNew;
    }
}

/// <summary>Remembers the triangles of solids and of contents as long as those exist.</summary>
internal sealed class ShapeCache(ISolidTriangulator triangulator)
{
    private readonly ConditionalWeakTable<PrefabContent, Shape> _contents = [];
    private readonly ConditionalWeakTable<Solid, Shape> _single = [];
    private readonly ConditionalWeakTable<Solid, Known> _solids = [];

    public Shape Of(PrefabContent content)
    {
        return _contents.GetValue(content, _ =>
        {
            var pieces = ImmutableArray.CreateBuilder<(SolidShapeMesh, Pose)>();
            var hash = new Fingerprint();
            foreach (var piece in content.Pieces)
            {
                if (piece.Solid is { } solid && !piece.IsPlaceholder)
                {
                    var known = Of(solid);
                    pieces.Add((known.Mesh, piece.Pose));
                    hash.Add(known.Fingerprint);
                    hash.Add(piece.Pose);
                }
            }

            return new Shape(pieces.ToImmutable(), hash.ToString());
        });
    }

    public Shape OfSingle(Solid solid)
    {
        return _single.GetValue(solid, _ => new Shape([(Of(solid).Mesh, Pose.Identity)], Of(solid).Fingerprint.ToString("x16")));
    }

    private Known Of(Solid solid)
    {
        return _solids.GetValue(solid, _ =>
        {
            // Its materials do not count: another colour is no other form.
            var hash = new Fingerprint();
            var index = new Dictionary<int, int>();
            foreach (var vertex in solid.Vertices)
            {
                index[vertex.Id] = index.Count;
                hash.Add(vertex.Position);
            }

            foreach (var face in solid.Faces)
            {
                hash.Add((ulong)face.Vertices.Length);
                foreach (var corner in face.Vertices)
                {
                    hash.Add((ulong)index[corner]);
                }
            }

            return new Known(new SolidShapeMesh(solid, triangulator), hash.Value);
        });
    }

    private sealed record Known(SolidShapeMesh Mesh, ulong Fingerprint);
}

/// <summary>A number for a lot of numbers. Quick, because it is worked out for 20 000 pieces on the main thread.</summary>
internal sealed class Fingerprint
{
    private ulong _first = 0x9E3779B97F4A7C15;
    private ulong _second = 0xC2B2AE3D27D4EB4F;

    public ulong Value => _first ^ (_second * 0xFF51AFD7ED558CCD);

    public void Add(ulong number)
    {
        _first = Mix(_first ^ number);
        _second = Mix(_second + number * 0x9FB21C651E98DF25 + 1);
    }

    public void Add(Layer.Mathematics.Vector3 v)
    {
        Add(((ulong)BitConverter.SingleToUInt32Bits(v.X) << 32) | BitConverter.SingleToUInt32Bits(v.Y));
        Add(BitConverter.SingleToUInt32Bits(v.Z));
    }

    public void Add(in Pose pose)
    {
        Add(pose.Position);
        Add(((ulong)BitConverter.SingleToUInt32Bits(pose.Rotation.X) << 32) | BitConverter.SingleToUInt32Bits(pose.Rotation.Y));
        Add(((ulong)BitConverter.SingleToUInt32Bits(pose.Rotation.Z) << 32) | BitConverter.SingleToUInt32Bits(pose.Rotation.W));
    }

    public override string ToString()
    {
        return $"{_first:x16}{_second:x16}";
    }

    private static ulong Mix(ulong x)
    {
        x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9;
        x = (x ^ (x >> 27)) * 0x94D049BB133111EB;
        return x ^ (x >> 31);
    }
}
