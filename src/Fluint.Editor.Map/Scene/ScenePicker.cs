//
// ScenePicker.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Scene;

/// <summary>Finds out what is under the mouse or in a rectangle.</summary>
/// <remarks>
///     Everything is measured on the screen, in points: "close enough to a line" is a matter of the hand, so it must not
///     depend on the zoom.
/// </remarks>
public static class ScenePicker
{
    /// <summary>How far from a line a click may be, in points.</summary>
    public const float Reach = 5;

    // Far away the ground is only a line, and one point of the mouse would be a kilometre.
    private const float Farthest = 1000;

    public static List<MapHit> At(MapScene scene, MapView view, Vector2 point)
    {
        return view.IsFlat ? AtFlat(scene, view, point) : AtSpatial(Visible(scene), view.RayAt(point));
    }

    /// <summary>What is seen under a point and has a surface. See <see cref="IMapContext.PickSurface" />.</summary>
    public static MapHit Surface(MapScene scene, MapView view, Vector2 point, Func<StableId, bool>? counts)
    {
        var objects = Visible(scene).ToList();
        var ray = view.RayAt(point);
        if (view.IsFlat)
        {
            // From just in front of everything. From as far away as a flat view really looks, a float would be out by centimetres.
            var depth = (int)view.Depth;
            var nearest = objects.Count == 0 ? 0 : view.Forward[depth] < 0 ? objects.Max(item => item.DrawnBounds.Max[depth]) : objects.Min(item => item.DrawnBounds.Min[depth]);
            var from = ray.Origin;
            from[depth] = nearest - view.Forward[depth];
            ray = new MapRay(from, view.Forward);
        }

        return AtSpatial(objects, ray, counts) is [var first, ..] ? first : new MapHit(StableId.None, Ground(view, point), false) { Direction = view.IsFlat ? -view.Forward : Vector3.UnitY };
    }

    /// <summary>Where something goes that is put on nothing: on the ground, or in the front and side view as deep as the middle of what is looked at.</summary>
    public static Vector3 Ground(MapView view, Vector2 point)
    {
        var world = view.ToWorld(point);
        if (view.IsFlat)
        {
            return view.Kind == LevelView.Top ? new Vector3(world.X, 0, world.Z) : world;
        }

        var ray = view.RayAt(point);
        var distance = ray.Direction.Y == 0 ? float.NaN : -ray.Origin.Y / ray.Direction.Y;
        var ground = distance is > 0 and < Farthest ? ray.At(distance) : world;
        return new Vector3(ground.X, 0, ground.Z);
    }

    /// <summary>The objects in a rectangle. See <see cref="IMapContext.PickInside" />.</summary>
    public static List<StableId> Inside(MapScene scene, MapView view, Vector2 from, Vector2 to, bool whole)
    {
        var (min, max) = (Vector2.Min(from, to), Vector2.Max(from, to));
        var found = new List<StableId>();
        var points = new Vector2[8];
        foreach (var item in Visible(scene))
        {
            if (points.Length < item.Points.Length)
            {
                points = new Vector2[item.Points.Length];
            }

            var inFront = true;
            for (var i = 0; i < item.Points.Length; i++)
            {
                inFront &= view.TryToScreen(item.Points[i], out points[i]);
            }

            // Only lines count as touched. In a flat view the floor of a room reaches everywhere; a small rectangle in
            // the middle of it is not meant for the floor.
            var all = points.AsSpan(0, item.Points.Length);
            if (inFront && (whole ? AllInside(all, min, max) : AnyLineInside(item, points, min, max)))
            {
                found.Add(item.Id);
            }
        }

        return found;
    }

    private static List<MapHit> AtFlat(MapScene scene, MapView view, Vector2 point)
    {
        var world = view.ToWorld(point);
        var reach = Reach * view.Camera.Zoom;
        var (across, along, depth) = ((int)view.Across, (int)view.Along, (int)view.Depth);
        var towardsViewer = -view.Forward[depth];
        var at = new Vector2(world[across], world[along]);
        var hits = new List<(MapHit Hit, float Order)>();
        foreach (var item in Visible(scene))
        {
            var box = item.DrawnBounds;
            if (at.X < box.Min[across] - reach || at.X > box.Max[across] + reach
                                               || at.Y < box.Min[along] - reach || at.Y > box.Max[along] + reach)
            {
                continue;
            }

            Vector2 Flat(int index)
            {
                var corner = item.Points[index];
                return new Vector2(corner[across], corner[along]);
            }

            var line = Array.FindIndex(item.Edges, edge => Distance(at, Flat(edge.From), Flat(edge.To)) <= reach);
            if (line >= 0)
            {
                // Lines first; of several, the one the viewer is nearest to.
                var height = Math.Max(box.Max[depth] * towardsViewer, box.Min[depth] * towardsViewer);
                hits.Add((new MapHit(item.Id, world, true) { Piece = item.PieceAt(item.Edges[line].From) }, -height));
                continue;
            }

            var inside = Array.FindIndex(item.Faces, face =>
            {
                for (var i = 0; i < face.Triangles.Length; i += 3)
                {
                    if (Contains(Flat(face.Corners[face.Triangles[i]]), Flat(face.Corners[face.Triangles[i + 1]]),
                            Flat(face.Corners[face.Triangles[i + 2]]), at))
                    {
                        return true;
                    }
                }

                return false;
            });
            if (inside >= 0)
            {
                // Then areas, smallest first: a crate stands on a floor that reaches everywhere.
                hits.Add((new MapHit(item.Id, world, false) { Piece = item.PieceAt(item.Faces[inside].Corners[0]) }, box.Size[across] * box.Size[along]));
            }
        }

        return hits.OrderBy(hit => hit.Hit.OnLine ? 0 : 1).ThenBy(hit => hit.Order).Select(hit => hit.Hit).ToList();
    }

    private static List<MapHit> AtSpatial(IEnumerable<SceneObject> objects, MapRay ray, Func<StableId, bool>? counts = null)
    {
        var hits = new List<(MapHit Hit, float Distance)>();
        foreach (var item in objects)
        {
            if (!MeetsBox(ray, item) || counts?.Invoke(item.Id) == false)
            {
                continue;
            }

            var nearest = float.PositiveInfinity;
            var (corner, direction, skin) = (0, Vector3.Zero, default(SceneSkin));
            foreach (var face in item.Faces)
            {
                // The back of a face is not drawn, so it cannot be clicked: one looks through it.
                if (Vector3.Dot(face.Normal, ray.Direction) >= 0)
                {
                    continue;
                }

                for (var i = 0; i < face.Triangles.Length; i += 3)
                {
                    var distance = Distance(ray, item.Points[face.Corners[face.Triangles[i]]],
                        item.Points[face.Corners[face.Triangles[i + 1]]], item.Points[face.Corners[face.Triangles[i + 2]]]);
                    if (distance < nearest)
                    {
                        (nearest, corner, direction, skin) = (distance, face.Corners[0], face.Normal, face.Skin);
                    }
                }
            }

            if (float.IsFinite(nearest))
            {
                hits.Add((new MapHit(item.Id, ray.At(nearest), false) { Piece = item.PieceAt(corner), Direction = direction, Face = item.Solid == null ? null : skin.Solid?.Faces[skin.Face].Id }, nearest));
            }
        }

        return hits.OrderBy(hit => hit.Distance).Select(hit => hit.Hit).ToList();
    }

    private static IEnumerable<SceneObject> Visible(MapScene scene)
    {
        return scene.Objects.Where(item => item is { HasGeometry: true, IsHidden: false });
    }

    private static bool AllInside(ReadOnlySpan<Vector2> points, Vector2 min, Vector2 max)
    {
        foreach (var point in points)
        {
            if (point.X < min.X || point.X > max.X || point.Y < min.Y || point.Y > max.Y)
            {
                return false;
            }
        }

        return true;
    }

    private static bool AnyLineInside(SceneObject item, Vector2[] points, Vector2 min, Vector2 max)
    {
        return item.Edges.Any(edge => Crosses(points[edge.From], points[edge.To], min, max));
    }

    // Cuts the line at each side of the rectangle in turn; it crosses when something is left (Liang-Barsky).
    internal static bool Crosses(Vector2 from, Vector2 to, Vector2 min, Vector2 max)
    {
        float start = 0, end = 1;
        var by = to - from;
        return Cut(-by.X, from.X - min.X) && Cut(by.X, max.X - from.X)
                                          && Cut(-by.Y, from.Y - min.Y) && Cut(by.Y, max.Y - from.Y);

        bool Cut(float direction, float room)
        {
            if (direction == 0)
            {
                return room >= 0;
            }

            var at = room / direction;
            if (direction < 0)
            {
                start = Math.Max(start, at);
            }
            else
            {
                end = Math.Min(end, at);
            }

            return start <= end;
        }
    }

    /// <summary>The distance from a point to a line between two others.</summary>
    public static float Distance(Vector2 point, Vector2 from, Vector2 to)
    {
        var line = to - from;
        var length = line.LengthSquared();
        var along = length > 0 ? Math.Clamp(Vector2.Dot(point - from, line) / length, 0, 1) : 0;
        return Vector2.Distance(point, from + line * along);
    }

    internal static bool Contains(Vector2 a, Vector2 b, Vector2 c, Vector2 point)
    {
        var (ab, bc, ca) = (Turn(a, b, point), Turn(b, c, point), Turn(c, a, point));
        // A face seen exactly from the side is a line, and has no inside.
        return Math.Abs(Turn(a, b, c)) > 1e-9f && ((ab >= 0 && bc >= 0 && ca >= 0) || (ab <= 0 && bc <= 0 && ca <= 0));

        static float Turn(Vector2 a, Vector2 b, Vector2 c)
        {
            return (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        }
    }

    private static bool MeetsBox(MapRay ray, SceneObject item)
    {
        float start = 0, end = float.PositiveInfinity;
        for (var axis = 0; axis < 3; axis++)
        {
            var direction = ray.Direction[axis];
            var (low, high) = (item.DrawnBounds.Min[axis] - ray.Origin[axis], item.DrawnBounds.Max[axis] - ray.Origin[axis]);
            if (Math.Abs(direction) < 1e-9f)
            {
                if (low > 0 || high < 0)
                {
                    return false;
                }

                continue;
            }

            var (a, b) = (low / direction, high / direction);
            start = Math.Max(start, Math.Min(a, b));
            end = Math.Min(end, Math.Max(a, b));
        }

        return start <= end + 1e-4f;
    }

    // Möller-Trumbore: where the ray meets the triangle, written in the triangle's own two sides.
    internal static float Distance(MapRay ray, Vector3 a, Vector3 b, Vector3 c)
    {
        var (side1, side2) = (b - a, c - a);
        var cross = Vector3.Cross(ray.Direction, side2);
        var determinant = Vector3.Dot(side1, cross);
        if (Math.Abs(determinant) < 1e-12f)
        {
            return float.PositiveInfinity;
        }

        var offset = ray.Origin - a;
        var u = Vector3.Dot(offset, cross) / determinant;
        var other = Vector3.Cross(offset, side1);
        var v = Vector3.Dot(ray.Direction, other) / determinant;
        var distance = Vector3.Dot(side2, other) / determinant;
        const float edge = -1e-5f;
        return u >= edge && v >= edge && u + v <= 1 - edge && distance >= 0 ? distance : float.PositiveInfinity;
    }
}
