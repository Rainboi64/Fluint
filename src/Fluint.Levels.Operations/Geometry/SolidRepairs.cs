//
// SolidRepairs.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Levels.Operations.Geometry;

/// <summary>Makes a broken surface whole again.</summary>
internal static class SolidRepairs
{
    // In cubic metres.
    private const double Flat = 1e-9;

    // As in the check of solids: a sound face can be off by twice the tolerance.
    private const double Unevenness = 2 * Solid.Tolerance;

    // A face with more corners that is not flat could be drawn in too many ways.
    private const int MostBentCorners = 4;

    /// <summary>All faces look where <see cref="Solid.Orientation" /> says. The same solid when they do already.</summary>
    /// <exception cref="LevelEditException">Nobody can say what is outside.</exception>
    public static Solid TurnOut(Solid solid, string name)
    {
        var turned = new HashSet<int>();
        if (!solid.Topology.InconsistentEdges.IsEmpty)
        {
            if (solid.Topology.Shells.Length > 1)
            {
                throw new LevelEditException("not_plain", $"{name} has several pieces, and faces in it look to both sides.", "Turn the faces of each piece by hand, or build it again.");
            }

            turned = WrongFaces(solid) ?? throw new LevelEditException("not_plain", $"{name} has no inside: its surface is one single side, as a twisted ring has.");
            solid = Turned(solid, turned);
        }

        var volume = solid.Topology.IsClosed ? solid.SignedVolume() : 0;
        return Math.Abs(volume) > Flat && volume > 0 != (solid.Orientation == SolidOrientation.Outward) ? solid.Reversed(solid.Orientation) : solid;
    }

    /// <summary>The faces to turn so that all neighbours agree, as few as possible. Null when that is not possible.</summary>
    private static HashSet<int>? WrongFaces(Solid solid)
    {
        // Of each edge: who walks along it, and whether from the smaller id to the larger.
        var beside = solid.Topology.HalfEdges.GroupBy(half => new SolidEdge(half.From, half.To))
            .ToDictionary(group => group.Key, group => group.Select(half => (half.FaceId, IsForward: half.From < half.To)).ToArray());
        var isTurned = new Dictionary<int, bool> { [solid.Faces[0].Id] = false };
        var waiting = new Queue<int>(isTurned.Keys);
        while (waiting.TryDequeue(out var face))
        {
            foreach (var half in solid.Topology.Around(face))
            {
                // Where three meet, or a face meets itself, nothing follows for the other one.
                if (beside[new SolidEdge(half.From, half.To)] is not [var a, var b] || a.FaceId == b.FaceId)
                {
                    continue;
                }

                var other = a.FaceId == face ? b.FaceId : a.FaceId;
                var wanted = isTurned[face] ^ (a.IsForward == b.IsForward);
                if (isTurned.TryAdd(other, wanted))
                {
                    waiting.Enqueue(other);
                }
                else if (isTurned[other] != wanted)
                {
                    return null;
                }
            }
        }

        var turned = isTurned.Where(pair => pair.Value).Select(pair => pair.Key).ToHashSet();
        return turned.Count * 2 <= isTurned.Count ? turned : [.. isTurned.Keys.Where(id => !turned.Contains(id))];
    }

    private static Solid Turned(Solid solid, HashSet<int> faces)
    {
        // The first corner stays first, as when all are reversed.
        return solid.WithFaces(face => faces.Contains(face.Id) ? face with { Vertices = [face.Vertices[0], .. face.Vertices.Skip(1).Reverse()] } : face);
    }

    /// <summary>One face for each opening.</summary>
    /// <param name="solid">With open edges.</param>
    /// <param name="material">Of the new faces, or null for the most common one beside the opening.</param>
    /// <param name="name">For what is refused.</param>
    /// <exception cref="LevelEditException">An opening is not plain enough, or the solid would have no inside.</exception>
    public static Solid Close(Solid solid, string? material, string name)
    {
        var positions = solid.Vertices.ToDictionary(vertex => vertex.Id, vertex => (Double3)vertex.Position);
        var open = solid.Topology.OpenEdges.ToHashSet();
        var rim = solid.Topology.HalfEdges.Where(half => open.Contains(new SolidEdge(half.From, half.To))).ToList();

        // A new face walks along the rim the other way than the faces that end there.
        var next = new Dictionary<int, int>();
        foreach (var half in rim)
        {
            if (!next.TryAdd(half.To, half.From))
            {
                throw NotPlain("two openings meet in a corner");
            }
        }

        var builder = new SolidBuilder(solid);
        var loops = Loops(next) ?? throw NotPlain("the edge of an opening does not lead back to where it begins");
        while (loops.Count > 0)
        {
            // The largest first: another one in the same plane may be a hole in it, as at the end of a pipe.
            var outer = loops.MaxBy(loop => AreaOf(loop).Length)!;
            var area = AreaOf(outer);
            if (area.Length < Solid.Tolerance * Solid.Tolerance)
            {
                throw NotPlain("an opening is only a slit");
            }

            loops.Remove(outer);
            if (PolygonMath.Unevenness(PointsOf(outer)) > Unevenness)
            {
                if (outer.Count > MostBentCorners)
                {
                    throw NotPlain("an opening is not flat");
                }

                AddFace(outer, outer);
                continue;
            }

            var normal = area.Normalized();
            var plane = SolidPlane.FromPointNormal(positions[outer[0]], normal);
            var inPlane = loops.Where(loop => loop.TrueForAll(vertex => Math.Abs(plane.DistanceTo(positions[vertex])) <= Unevenness)).ToList();
            loops.RemoveAll(inPlane.Contains);
            foreach (var (outline, holes) in FaceRegions.ToAreas(inPlane.Prepend(outer).SelectMany(FaceRegions.EdgesOf), positions, normal))
            {
                AddFace(FaceRegions.Join(outline, holes, positions, normal), [.. outline, .. holes.SelectMany(hole => hole)]);
            }
        }

        var closed = builder.Build();
        return !closed.Topology.OpenEdges.IsEmpty ? throw NotPlain("its openings lie in each other")
            : closed.Topology.IsClosed && Math.Abs(closed.SignedVolume()) < Flat ? throw new LevelEditException("no_inside", $"{name} is flat, so there is nothing to close.")
            : closed;

        void AddFace(IReadOnlyList<int> outline, IReadOnlyCollection<int> corners)
        {
            var around = corners.ToHashSet();
            var usual = rim.Where(half => around.Contains(half.From) && around.Contains(half.To)).Select(half => solid.Face(half.FaceId).Material)
                .CountBy(own => own).OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key, StringComparer.Ordinal).First().Key;
            builder.AddFace([.. outline], material ?? usual, TextureMapping.Default);
        }

        Double3[] PointsOf(IReadOnlyList<int> loop)
        {
            return [.. loop.Select(vertex => positions[vertex])];
        }

        Double3 AreaOf(IReadOnlyList<int> loop)
        {
            return PolygonMath.AreaVector(PointsOf(loop));
        }

        LevelEditException NotPlain(string why)
        {
            return new LevelEditException("not_plain", $"{name} cannot be closed by itself: {why}.", "Close it in Edit mode, or build it again.");
        }
    }

    private static List<List<int>>? Loops(Dictionary<int, int> next)
    {
        var loops = new List<List<int>>();
        while (next.Count > 0)
        {
            var first = next.Keys.Min();
            var loop = new List<int>();
            for (var at = first; ;)
            {
                loop.Add(at);
                if (!next.Remove(at, out at))
                {
                    return null;
                }

                if (at == first)
                {
                    break;
                }
            }

            loops.Add(loop);
        }

        return loops;
    }
}
