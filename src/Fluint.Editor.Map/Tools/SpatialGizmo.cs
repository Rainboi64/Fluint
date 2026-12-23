//
// SpatialGizmo.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Editor.Map.Scene;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;

namespace Fluint.Editor.Map.Tools;

/// <summary>A part of the gizmo that can be grabbed.</summary>
/// <param name="Axis">0, 1 or 2 for x, y and z.</param>
/// <param name="Sign">For <see cref="MapGizmo.Resize" />: which of the two sides on that axis.</param>
internal readonly record struct GizmoPart(MapGizmo Mode, int Axis, int Sign);

/// <summary>
///     The arrows, rings or side handles around the selection in the 3D view. This class only does the geometry: where
///     the parts are, which one is under the mouse, and what a mouse position means for it.
/// </summary>
internal static class SpatialGizmo
{
    private const float Length = 84, Reach = 8;
    private const int RingSteps = 64;

    public static ThemeColor ColorOf(int axis)
    {
        return ThemeColor.AxisX + axis;
    }

    public static GizmoPart? At(MapView view, LevelBounds box, MapGizmo mode, Vector2 point)
    {
        GizmoPart? found = null;
        var nearest = Reach;
        for (var axis = 0; axis < 3; axis++)
        {
            switch (mode)
            {
                case MapGizmo.Move:
                    var (from, to) = Arrow(view, box, axis);
                    Try(new GizmoPart(mode, axis, 1), Distance(view, point, from, to));
                    break;
                case MapGizmo.Rotate:
                    for (var i = 0; i < RingSteps; i++)
                    {
                        if (RingPart(view, box, axis, i) is var (a, b))
                        {
                            Try(new GizmoPart(mode, axis, 1), Distance(view, point, a, b));
                        }
                    }

                    break;
                default:
                    foreach (var sign in (ReadOnlySpan<int>)[-1, 1])
                    {
                        if (view.TryToScreen(SideHandle(view, box, axis, sign), out var screen))
                        {
                            Try(new GizmoPart(mode, axis, sign), Vector2.Distance(screen, point) - 3);
                        }
                    }

                    break;
            }
        }

        return found;

        void Try(GizmoPart part, float distance)
        {
            if (distance < nearest)
            {
                (nearest, found) = (distance, part);
            }
        }
    }

    public static void Draw(IMapPainter painter, LevelBounds box, MapGizmo mode, GizmoPart? hot)
    {
        var view = painter.View;
        for (var axis = 0; axis < 3; axis++)
        {
            var isHot = hot is { } part && part.Axis == axis;
            var color = isHot && mode != MapGizmo.Resize ? ThemeColor.Accent : ColorOf(axis);
            switch (mode)
            {
                case MapGizmo.Move:
                    var (from, to) = Arrow(view, box, axis);
                    painter.Line(from, to, color, isHot ? 4 : 3);
                    if (view.TryToScreen(from, out var start) && view.TryToScreen(to, out var tip) && Vector2.Distance(start, tip) > 6)
                    {
                        var direction = Vector2.Normalize(tip - start);
                        var side = new Vector2(-direction.Y, direction.X);
                        painter.Triangle(tip + direction * 13, tip + side * 6, tip - side * 6, color);
                    }

                    break;
                case MapGizmo.Rotate:
                    for (var i = 0; i < RingSteps; i++)
                    {
                        if (RingPart(view, box, axis, i) is var (a, b))
                        {
                            painter.Line(a, b, color, isHot ? 4 : 2.5f);
                        }
                    }

                    break;
                default:
                    foreach (var sign in (ReadOnlySpan<int>)[-1, 1])
                    {
                        if (view.TryToScreen(SideHandle(view, box, axis, sign), out var screen))
                        {
                            painter.Handle(screen, color, isHot && hot!.Value.Sign == sign, true);
                        }
                    }

                    break;
            }
        }
    }

    /// <summary>The place on an axis that is closest to what the mouse points at, as a distance from the box's middle.</summary>
    public static float? AlongAxis(MapRay ray, Vector3 origin, int axis)
    {
        // The two lines' closest points: the usual formula for skew lines, with both directions of length 1.
        var direction = ((LevelAxis)axis).ToVector();
        var between = origin - ray.Origin;
        var cos = Vector3.Dot(direction, ray.Direction);
        var denominator = 1 - cos * cos;
        if (denominator < 1e-3f)
        {
            return null; // Looking straight along the axis, the mouse says nothing about it.
        }

        return (cos * Vector3.Dot(between, ray.Direction) - Vector3.Dot(between, direction)) / denominator;
    }

    /// <summary>Where the mouse points in the plane through a point, or null when the plane is seen from its edge.</summary>
    public static Vector3? InPlane(MapRay ray, Vector3 point, Vector3 normal)
    {
        var slope = Vector3.Dot(ray.Direction, normal);
        if (Math.Abs(slope) < 0.02f)
        {
            return null;
        }

        var distance = Vector3.Dot(point - ray.Origin, normal) / slope;
        return distance > 0 && distance < 1e6f ? ray.At(distance) : null;
    }

    /// <summary>The angle from one direction to another in degrees, counter-clockwise when the axis points at you.</summary>
    public static float Angle(Vector3 from, Vector3 to, Vector3 axis)
    {
        return MathF.Atan2(Vector3.Dot(Vector3.Cross(from, to), axis), Vector3.Dot(from, to)) * 180 / MathF.PI;
    }

    private static (Vector3 From, Vector3 To) Arrow(MapView view, LevelBounds box, int axis)
    {
        var length = view.MetresPerPoint(box.Center) * Length;
        var direction = ((LevelAxis)axis).ToVector();
        return (box.Center + direction * (length * 0.12f), box.Center + direction * length);
    }

    private static Vector3 SideHandle(MapView view, LevelBounds box, int axis, int sign)
    {
        var position = box.Center;
        // A little outside, so that the handles of a small or flat object do not lie on top of each other.
        position[axis] += sign * (box.Size[axis] * 0.5f + view.MetresPerPoint(box.Center) * 14);
        return position;
    }

    private static (Vector3, Vector3)? RingPart(MapView view, LevelBounds box, int axis, int index)
    {
        var radius = view.MetresPerPoint(box.Center) * Length;
        var (a, b) = (Point(index), Point(index + 1));
        // The half behind the object is left out; it would only be in the way.
        return Vector3.Dot(a + b - box.Center * 2, view.Forward) <= radius * 0.06f ? (a, b) : null;

        Vector3 Point(int i)
        {
            var (sin, cos) = MathF.SinCos(i * MathF.Tau / RingSteps);
            var offset = Vector3.Zero;
            offset[(axis + 1) % 3] = cos * radius;
            offset[(axis + 2) % 3] = sin * radius;
            return box.Center + offset;
        }
    }

    private static float Distance(MapView view, Vector2 point, Vector3 from, Vector3 to)
    {
        return view.TryToScreen(from, out var a) & view.TryToScreen(to, out var b)
            ? ScenePicker.Distance(point, a, b)
            : float.PositiveInfinity;
    }
}
