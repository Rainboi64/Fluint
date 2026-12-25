//
// ConvexParts.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Machines.Bodies;

/// <summary>What a block is for collisions: some convex parts, or only its surface.</summary>
/// <param name="Parts">The corners of each part, relative to the block's origin. Empty when it has no inside.</param>
/// <param name="Volume">In cubic metres.</param>
/// <param name="Box">When it is nothing but a box along its own axes.</param>
/// <param name="IsRough">It is too jagged to be taken apart, so a loose one collides as if a cloth were pulled tight around it.</param>
internal sealed record Form(IReadOnlyList<Vector3[]> Parts, double Volume, LevelBounds? Box = null, bool IsRough = false)
{
    public bool HasInside => Volume > 0;
}

/// <summary>Takes blocks apart into convex parts, because only those can collide quickly and exactly. A wall with a window becomes the four or more pieces around it.</summary>
internal sealed class ConvexParts(ISolidSplitter? splitter)
{
    // A cube of a millimetre. What is smaller has no weight worth mentioning.
    private const double LeastVolume = 1e-9;

    private const double Flat = 2 * Solid.Tolerance;

    // With more, each contact costs too much, and what has so many is nearly round anyway.
    private const int MostParts = 64;

    // A solid never changes. So it is calculated once, whatever happens to the level.
    private readonly ConditionalWeakTable<Solid, Form> _known = [];

    public Form Of(LevelPiece piece)
    {
        if (piece.Box is { } box)
        {
            var size = box.Size;
            return new Form([], Math.Abs((double)size.X * size.Y * size.Z), box.Bounds);
        }

        return _known.GetValue(piece.Solid!, Make);
    }

    private Form Make(Solid solid)
    {
        var volume = solid.Topology.IsClosed && solid.Orientation == SolidOrientation.Outward ? solid.SignedVolume() : 0;
        if (!(volume > LeastVolume))
        {
            return new Form([], 0);
        }

        if (solid.AsBox() is { } box)
        {
            return new Form([], volume, box);
        }

        if (Cut(solid) is { } parts)
        {
            return new Form(parts, volume);
        }

        return new Form([Corners(solid)], volume, IsRough: true);
    }

    private static Vector3[] Corners(Solid solid)
    {
        return [.. solid.Vertices.Select(vertex => vertex.Position)];
    }

    private List<Vector3[]>? Cut(Solid solid)
    {
        var parts = new List<Vector3[]>();
        var waiting = new Stack<Solid>([solid]);
        while (waiting.TryPop(out var next))
        {
            if (PlaneThrough(next) is not { } plane)
            {
                if (Math.Abs(next.SignedVolume()) > LeastVolume && (next == solid || !IsThin(next)))
                {
                    parts.Add(Corners(next));
                }

                continue;
            }

            if (splitter == null || parts.Count + waiting.Count >= MostParts)
            {
                return null;
            }

            try
            {
                var (front, back, _, _) = splitter.Split(next, plane);
                if (front == null || back == null)
                {
                    return null;
                }

                waiting.Push(front);
                waiting.Push(back);
            }
            catch (Exception exception) when (exception is LevelEditException or InvalidOperationException or ArgumentException or KeyNotFoundException)
            {
                return null; // A block that goes through itself, for example.
            }
        }

        return parts.Count > 0 ? parts : null;
    }

    // What a cut leaves of a block that bends only a little can be thinner than the cut is exact. Nothing can collide with that, and the library does not take it.
    private static bool IsThin(Solid solid)
    {
        return solid.Faces.Any(face =>
        {
            var plane = SolidPlane.FromPointNormal(solid.Position(face.Vertices[0]), solid.Normal(face));
            return solid.Vertices.All(vertex => Math.Abs(plane.DistanceTo(vertex.Position)) <= Flat);
        });
    }

    // The plane of a side that has some of the block in front of it, so the block is bent inwards there. Null when it is convex. Of all those the
    // one that cuts it best in half.
    private static SolidPlane? PlaneThrough(Solid solid)
    {
        SolidPlane? best = null;
        var most = 0;
        foreach (var face in solid.Faces)
        {
            var plane = SolidPlane.FromPointNormal(solid.Position(face.Vertices[0]), solid.Normal(face));
            var (front, back) = (0, 0);
            foreach (var vertex in solid.Vertices)
            {
                var distance = plane.DistanceTo(vertex.Position);
                (front, back) = (front + (distance > Flat ? 1 : 0), back + (distance < -Flat ? 1 : 0));
            }

            if (Math.Min(front, back) > most)
            {
                (best, most) = (plane, Math.Min(front, back));
            }
        }

        return best;
    }
}
