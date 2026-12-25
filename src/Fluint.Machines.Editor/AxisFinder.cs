//
// AxisFinder.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;

namespace Fluint.Machines.Editor;

/// <summary>An axis under the mouse.</summary>
/// <param name="Object">What it is on.</param>
/// <param name="Point">On the axis: the middle of a circle, the middle of an edge, or where the mouse is on a face.</param>
/// <param name="Axis">With length 1.</param>
/// <param name="Radius">Of the round edge, or 0.</param>
/// <param name="From">The straight edge, or twice the same point.</param>
/// <param name="To">Its other end.</param>
internal sealed record FoundAxis(StableId Object, Double3 Point, Double3 Axis, double Radius, Double3 From, Double3 To)
{
    /// <summary>Where on the round edge the mouse is.</summary>
    public Double3 Touch
    {
        get;
        init;
    }

    public bool IsRound => Radius > 0;

    public bool IsEdge => From != To;
}

/// <summary>Finds what a person means when they point at an object to join it: a round edge or a hole, else a straight edge, else the face.</summary>
internal sealed class AxisFinder(IRoundEdges? edges)
{
    // In points on the screen: how near the mouse has to be to an edge, and by how much one loses that is behind something.
    private const float RoundReach = 12, StraightReach = 7, Behind = 5;

    private const int Sides = 24, MostObjects = 12;

    private readonly ConditionalWeakTable<Solid, IReadOnlyList<RoundEdge>> _round = [];

    /// <summary>What is under the mouse, first what one sees there. In a flat view a click for selecting means the smallest thing, also behind others; here it does not.</summary>
    public static IReadOnlyList<MapHit> Under(IMapContext context, Vector2 point)
    {
        var hits = context.Pick(point);
        return context.View.IsFlat && hits.Count > 1 && context.PickSurface(point) is { Id.IsNone: false } seen ? [seen, .. hits.Where(hit => hit.Id != seen.Id)] : hits;
    }

    /// <param name="context">The editor.</param>
    /// <param name="point">In the view of the mouse.</param>
    /// <param name="straight">Whether a straight edge or a face can be an axis too.</param>
    public FoundAxis? Find(IMapContext context, Vector2 point, bool straight)
    {
        var view = context.View;
        var hits = Under(context, point);
        var near = context.PickInside(point - new Vector2(RoundReach, RoundReach), point + new Vector2(RoundReach, RoundReach), false);
        FoundAxis? best = null, inside = null;
        var (least, smallest) = ((double)RoundReach, double.PositiveInfinity);
        // What the mouse is on counts from the front. What is behind it can only be meant when nothing else is near.
        var depth = hits.Count > 0 && !view.IsFlat ? Vector3.Dot(hits[0].Point - view.Camera.Position, view.Forward) : float.PositiveInfinity;
        foreach (var id in hits.Select(hit => hit.Id).Concat(near).Distinct().Take(MostObjects))
        {
            foreach (var (piece, round) in RoundOf(context.Document, id))
            {
                var center = piece.Pose.ToWorld(round.Center);
                var axis = piece.Pose.DirectionToWorld(round.Axis);
                var (distance, isIn, away, touch) = Look(view, point, center, axis, round.Radius);
                var found = new FoundAxis(id, center, axis, round.Radius, center, center) { Touch = touch };
                var score = distance + (away > depth + round.Radius * 0.1 + 0.01 ? Behind : 0);
                if (score < least)
                {
                    (best, least) = (found, score);
                }

                // A click in the middle of a hole or of the end of a shaft means its edge.
                if (isIn && hits.Count > 0 && hits[0].Id == id && round.Radius < smallest && away <= depth + round.Radius * 0.1 + 0.01)
                {
                    (inside, smallest) = (found, round.Radius);
                }
            }
        }

        if ((best ?? inside) is { } axisFound)
        {
            return axisFound;
        }

        return straight && hits.Count > 0 ? Straight(context, hits[0], point) : null;
    }

    /// <summary>The largest round edge of an object, or null when it has none.</summary>
    public FoundAxis? Largest(LevelDocument document, StableId id)
    {
        return RoundOf(document, id).OrderByDescending(one => one.Edge.Radius).Select(one =>
        {
            var center = one.Piece.Pose.ToWorld(one.Edge.Center);
            return new FoundAxis(id, center, one.Piece.Pose.DirectionToWorld(one.Edge.Axis).Normalized(), one.Edge.Radius, center, center) { Touch = center };
        }).FirstOrDefault();
    }

    private IEnumerable<(LevelPiece Piece, RoundEdge Edge)> RoundOf(LevelDocument document, StableId id)
    {
        if (edges == null || !document.Registry.TryGetEntity(id, out var entity))
        {
            yield break;
        }

        foreach (var piece in document.PiecesOf(entity).Where(piece => !piece.IsPoint && piece.Box == null))
        {
            foreach (var edge in _round.GetValue(piece.Solid!, solid => edges.Of(solid, Pose.Identity)))
            {
                yield return (piece, edge);
            }
        }
    }

    private static FoundAxis? Straight(IMapContext context, MapHit hit, Vector2 point)
    {
        if (!context.Document.Registry.TryGetEntity(hit.Id, out var entity))
        {
            return null;
        }

        var least = (double)StraightReach;
        FoundAxis? best = null;
        foreach (var piece in context.Document.PiecesOf(entity).Where(piece => !piece.IsPoint))
        {
            var solid = piece.Solid!;
            foreach (var edge in solid.Topology.Edges)
            {
                var (from, to) = (piece.Pose.ToWorld(solid.Position(edge.A)), piece.Pose.ToWorld(solid.Position(edge.B)));
                var (a, b) = (from.ToVector3(), to.ToVector3());
                if (!context.View.ClipToFront(ref a, ref b))
                {
                    continue;
                }

                var distance = DistanceTo(point, context.View.ToScreen(a), context.View.ToScreen(b));
                if (distance < least)
                {
                    (best, least) = (new FoundAxis(hit.Id, (from + to) / 2, (to - from).Normalized(), 0, from, to), distance);
                }
            }
        }

        if (best != null)
        {
            return best;
        }

        var surface = context.PickSurface(point, id => id == hit.Id);
        var normal = surface.Direction.Length() > 0.5f ? surface.Direction : -context.View.Forward;
        Double3 at = surface.Id == hit.Id ? surface.Point : hit.Point;
        return new FoundAxis(hit.Id, at, ((Double3)normal).Normalized(), 0, at, at);
    }

    // How near a point of the screen is to a circle, whether it is inside of it, and how far away from the viewer the circle is there.
    private static (double Distance, bool IsInside, double Away, Double3 Touch) Look(MapView view, Vector2 point, Double3 center, Double3 axis, double radius)
    {
        var (u, v) = PolygonMath.PlaneAxes(axis);
        var (distance, isInside, away, touch) = (double.PositiveInfinity, false, double.PositiveInfinity, center);
        Vector2? before = null;
        for (var i = 0; i <= Sides; i++)
        {
            var (sin, cos) = Math.SinCos(i * Math.Tau / Sides);
            var place = (center + (u * cos + v * sin) * radius).ToVector3();
            if (!view.TryToScreen(place, out var now))
            {
                return (double.PositiveInfinity, false, double.PositiveInfinity, center);
            }

            if (before is { } last)
            {
                var gap = DistanceTo(point, last, now);
                if (gap < distance)
                {
                    (distance, touch, away) = (gap, place, view.IsFlat ? 0 : Vector3.Dot(place - view.Camera.Position, view.Forward));
                }

                if (last.Y > point.Y != now.Y > point.Y && point.X < (now.X - last.X) * (point.Y - last.Y) / (now.Y - last.Y) + last.X)
                {
                    isInside = !isInside;
                }
            }

            before = now;
        }

        return (distance, isInside, away, touch);
    }

    private static double DistanceTo(Vector2 point, Vector2 from, Vector2 to)
    {
        var along = to - from;
        var length = along.LengthSquared();
        var part = length > 0 ? Math.Clamp(Vector2.Dot(point - from, along) / length, 0, 1) : 0;
        return Vector2.Distance(point, from + along * part);
    }
}
