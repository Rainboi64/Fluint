//
// CatchWalk.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Editor.Map.Scene;

namespace Fluint.Editor.Map.Catching;

/// <summary>Takes the places of objects, see <see cref="CatchWalk" />.</summary>
internal interface ICatchSink
{
    /// <summary>Whether anything in a ball can matter. What is in others is left out.</summary>
    bool Meets(Vector3 center, float radius);

    /// <summary>One place. For a centre with how large its circle is and where it looks.</summary>
    void Point(CatchKind kind, Vector3 at, StableId id, SolidElement? element, float radius, Vector3 direction);

    void Edge(Vector3 from, Vector3 to, StableId id, SolidElement? element, bool hasMiddle);
}

/// <summary>Names the corners, edges and centres of an object, whatever it is made of. What is out of reach is left out early, so that a forest costs little.</summary>
internal static class CatchWalk
{
    /// <param name="item">What has geometry.</param>
    /// <param name="counts">Which corners of a block count, by id, or null for all.</param>
    /// <param name="rounds">Finds the circles, or null when no module does.</param>
    /// <param name="sink">Takes them.</param>
    public static void Visit<T>(SceneObject item, Func<int, bool>? counts, IRoundEdges? rounds, ref T sink) where T : struct, ICatchSink
    {
        var bounds = item.DrawnBounds;
        if (!sink.Meets(bounds.Center, bounds.Size.Length() * 0.5f))
        {
            return;
        }

        if (item.Kind == LevelObjectKind.Entity && item.Solid == null)
        {
            sink.Point(CatchKind.Center, item.Pose.Position, item.Id, null, 0, Vector3.Zero);
        }
        else if (item.Shape is { } shape && item.Solid == null)
        {
            VisitShape(item, shape, rounds, ref sink);
        }
        else if (item.Solid is { } solid)
        {
            VisitBlock(item, solid, counts, rounds, ref sink);
        }
        else if (item.Surface != null)
        {
            // The border of a piece of ground is cut into its squares, and none of their corners is one.
            foreach (var (from, to) in item.Edges)
            {
                sink.Edge(item.Points[from], item.Points[to], item.Id, null, false);
            }
        }
    }

    private static void VisitBlock<T>(SceneObject item, Solid solid, Func<int, bool>? counts, IRoundEdges? rounds, ref T sink) where T : struct, ICatchSink
    {
        var (form, points, pose) = (CatchShape.Of(solid, rounds), item.Points, item.Pose);
        for (var i = 0; i < form.IsCorner.Length; i++)
        {
            var id = solid.Vertices[i].Id;
            if (form.IsCorner[i] && counts?.Invoke(id) != false)
            {
                sink.Point(CatchKind.Corner, points[i], item.Id, SolidElement.Corner(id), 0, Vector3.Zero);
            }
        }

        for (var i = 0; i < form.IsEdge.Length; i++)
        {
            var edge = solid.Topology.Edges[i];
            if (form.IsEdge[i] && (counts == null || (counts(edge.A) && counts(edge.B))))
            {
                var (from, to) = item.Edges[i];
                sink.Edge(points[from], points[to], item.Id, SolidElement.Of(edge), form.HasMiddle[i]);
            }
        }

        foreach (var center in form.Centers)
        {
            // A circle has no corners of its own to ask for. While some of a block move, its circles are not known to stay.
            if (counts == null || (center.Face is { } face && Array.TrueForAll([.. solid.Face(face).Vertices], id => counts(id))))
            {
                sink.Point(CatchKind.Center, pose.ToWorld(center.Point).ToVector3(), item.Id, center.Face is { } of ? SolidElement.Face(of) : null, (float)center.Radius,
                    pose.DirectionToWorld(center.Direction).ToVector3());
            }
        }
    }

    private static void VisitShape<T>(SceneObject item, SceneShape shape, IRoundEdges? rounds, ref T sink) where T : struct, ICatchSink
    {
        var pose = item.Pose;
        Span<Vector3> corners = stackalloc Vector3[8];
        Span<Vector3> sides = stackalloc Vector3[3];
        for (var i = 0; i < shape.BoxBlocks.Length; i++)
        {
            ref readonly var block = ref shape.BoxBlocks[i];
            if (!sink.Meets(At((block.Min + block.Max) * 0.5f), Vector3.Distance(block.Min, block.Max) * 0.5f))
            {
                continue;
            }

            foreach (ref readonly var box in shape.Boxes.AsSpan(i * SceneShape.BoxesInBlock, Math.Min(SceneShape.BoxesInBlock, shape.Boxes.Length - i * SceneShape.BoxesInBlock)))
            {
                box.At(pose, out var center, out sides[0], out sides[1], out sides[2]);
                if (!sink.Meets(center, box.Size.Length() * 0.5f))
                {
                    continue;
                }

                for (var corner = 0; corner < 8; corner++)
                {
                    corners[corner] = center + sides[0] * Sign(corner, 1) + sides[1] * Sign(corner, 2) + sides[2] * Sign(corner, 4);
                    sink.Point(CatchKind.Corner, corners[corner], item.Id, null, 0, Vector3.Zero);
                }

                for (var axis = 0; axis < 3; axis++)
                {
                    for (var corner = 0; corner < 8; corner++)
                    {
                        if ((corner & (1 << axis)) == 0)
                        {
                            sink.Edge(corners[corner], corners[corner | (1 << axis)], item.Id, null, true);
                        }
                    }

                    var away = Vector3.Normalize(sides[axis]);
                    sink.Point(CatchKind.Center, center + sides[axis], item.Id, null, 0, away);
                    sink.Point(CatchKind.Center, center - sides[axis], item.Id, null, 0, -away);
                }
            }
        }

        foreach (var mesh in shape.Meshes)
        {
            if (mesh.Middle is { } middle)
            {
                sink.Point(CatchKind.Center, At(middle), item.Id, null, 0, Vector3.Zero);
                continue;
            }

            var (min, max) = (new Vector3(float.PositiveInfinity), new Vector3(float.NegativeInfinity));
            foreach (var point in mesh.Points)
            {
                (min, max) = (Vector3.Min(min, point), Vector3.Max(max, point));
            }

            if (mesh.Solid is not { } solid || !sink.Meets(At((min + max) * 0.5f), Vector3.Distance(min, max) * 0.5f))
            {
                continue;
            }

            var form = CatchShape.Of(solid, rounds);
            for (var i = 0; i < form.IsCorner.Length; i++)
            {
                if (form.IsCorner[i])
                {
                    sink.Point(CatchKind.Corner, At(mesh.Points[i]), item.Id, null, 0, Vector3.Zero);
                }
            }

            for (var i = 0; i < form.IsEdge.Length; i++)
            {
                if (form.IsEdge[i])
                {
                    sink.Edge(At(mesh.Points[mesh.Edges[i].From]), At(mesh.Points[mesh.Edges[i].To]), item.Id, null, form.HasMiddle[i]);
                }
            }

            foreach (var center in form.Centers)
            {
                sink.Point(CatchKind.Center, At(mesh.Place.ToWorld(center.Point).ToVector3()), item.Id, null, (float)center.Radius,
                    pose.DirectionToWorld(mesh.Place.DirectionToWorld(center.Direction)).ToVector3());
            }
        }

        Vector3 At(Vector3 point)
        {
            return pose.Position + Turned.By(pose.Rotation, point);
        }

        static float Sign(int corner, int axis)
        {
            return (corner & axis) == 0 ? -1 : 1;
        }
    }
}
