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
///     <para>
///         Of a copy and of something living, first the box around the whole is looked at, then those around its blocks, and only then
///         the parts, see <see cref="SceneShape" />. The answer is the same as when every corner is looked at.
///     </para>
/// </remarks>
public static class ScenePicker
{
    /// <summary>How far from a line a click may be, in points.</summary>
    public const float Reach = 5;

    // Far away the ground is only a line, and one point of the mouse would be a kilometre.
    private const float Farthest = 1000;

    public static List<MapHit> At(MapScene scene, MapView view, Vector2 point)
    {
        return view switch
        {
            { IsFlat: true, Section: { } section } => AtFlat(scene, view, point, section),
            { IsFlat: true } => AtFlat(scene, view, point),
            _ => AtSpatial(Selectable(scene), view.RayAt(point), view.Section)
        };
    }

    /// <summary>What is seen under a point and has a surface. See <see cref="IMapContext.PickSurface" />.</summary>
    public static MapHit Surface(MapScene scene, MapView view, Vector2 point, Func<StableId, bool>? counts)
    {
        return Seen(scene, view, point, counts) ?? new MapHit(StableId.None, Ground(view, point), false) { Direction = view.IsFlat ? -view.Forward : Vector3.UnitY };
    }

    /// <summary>The first surface under a point, also one that only a script shows, or null where there is nothing.</summary>
    public static MapHit? Seen(MapScene scene, MapView view, Vector2 point, Func<StableId, bool>? counts = null)
    {
        var objects = Visible(scene).ToList();
        var ray = view.IsFlat ? FlatRay(objects, view, point) : view.RayAt(point);
        return AtSpatial(objects, ray, view.Section, counts) is [var first, ..] ? first : null;
    }

    /// <summary>The first surface that a ray meets, however one looks at it.</summary>
    public static MapHit? First(MapScene scene, MapRay ray)
    {
        return AtSpatial(Visible(scene).Where(item => !item.IsMark), ray, null) is [var first, ..] ? first : null;
    }

    /// <summary>How far one sees from a point in some directions before something is in the way that stands still, at most a length.</summary>
    public static float Clear(MapScene scene, ReadOnlySpan<MapRay> rays, float most, Func<SceneObject, bool> isStill)
    {
        var clear = most;
        foreach (var item in Visible(scene))
        {
            if (item.IsMark)
            {
                continue;
            }

            foreach (var ray in rays)
            {
                if (MeetsBox(ray, item.DrawnBounds.Min, item.DrawnBounds.Max) && isStill(item) && HitOn(item, ray, false) is var (_, distance) && distance < clear)
                {
                    clear = distance;
                }
            }
        }

        return clear;
    }

    /// <summary>What a hand can take under a point. See <see cref="IMapContext.PickMover" />.</summary>
    public static MapHit? Mover(MapScene scene, MapView view, Vector2 point)
    {
        // Marks for whoever works on the level are in nobody's way.
        var objects = Visible(scene).Where(item => item.Mover != null || (!view.IsFlat && !item.IsMark)).ToList();
        var ray = view.IsFlat ? FlatRay(objects, view, point) : view.RayAt(point);
        (MapHit Hit, float Distance)? nearest = null;
        if (view.Section is { } section)
        {
            if (!section.Clip(ref ray, out var end, out var isThrough))
            {
                return null;
            }

            Look(end, isThrough);
        }
        else
        {
            Look(float.PositiveInfinity, false);
        }

        return nearest?.Hit is { Mover: not null } hit ? hit : null;

        void Look(float end, bool isThrough)
        {
            foreach (var item in objects)
            {
                if (MeetsBox(ray, item.DrawnBounds.Min, item.DrawnBounds.Max) && HitOn(item, ray, isThrough) is var (hit, distance) && distance <= end && !(distance >= nearest?.Distance))
                {
                    // A flat view does not show how deep one takes it. On its front side the thing would tumble about an axis that nobody sees.
                    var at = hit.Point;
                    at = view.IsFlat ? at + view.Forward * Vector3.Dot(item.DrawnBounds.Center - at, view.Forward) : at;
                    nearest = (hit with { Mover = item.Mover, Point = at }, distance);
                }
            }
        }
    }

    // From just in front of everything. From as far away as a flat view really looks, a float would be out by centimetres.
    private static MapRay FlatRay(List<SceneObject> objects, MapView view, Vector2 point)
    {
        var depth = (int)view.Depth;
        var nearest = objects.Count == 0 ? 0 : view.Forward[depth] < 0 ? objects.Max(item => item.DrawnBounds.Max[depth]) : objects.Min(item => item.DrawnBounds.Min[depth]);
        var from = view.RayAt(point).Origin;
        from[depth] = nearest - view.Forward[depth];
        return new MapRay(from, view.Forward);
    }

    /// <summary>Where something goes that is put on nothing: on the ground, or in a view from the side as deep as the middle of what is looked at.</summary>
    public static Vector3 Ground(MapView view, Vector2 point)
    {
        var world = view.ToWorld(point);
        if (view.IsFlat)
        {
            return view.Depth == LevelAxis.Y ? new Vector3(world.X, 0, world.Z) : world;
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
        foreach (var item in Selectable(scene))
        {
            if (view.Section is { } section && section.Cuts(item.DrawnBounds))
            {
                if (IsLeftInside(item, view, section, min, max, whole))
                {
                    found.Add(item.Id);
                }

                continue;
            }

            if (view.Section?.CutsAway(item.DrawnBounds) == true)
            {
                continue;
            }

            if (item.Shape is { } shape)
            {
                if (IsInside(shape, item.Pose, view, min, max, whole))
                {
                    found.Add(item.Id);
                }

                continue;
            }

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

    // Only what the section has left of it counts, with the lines around its cut faces.
    private static bool IsLeftInside(SceneObject item, MapView view, ViewSection section, Vector2 min, Vector2 max, bool whole)
    {
        var isAny = false;
        foreach (var (_, from, to) in SectionCutter.LinesLeft(item, section))
        {
            if (!view.TryToScreen(from, out var a) || !view.TryToScreen(to, out var b))
            {
                return false;
            }

            if (whole && !AllInside([a, b], min, max))
            {
                return false;
            }

            isAny |= whole || Crosses(a, b, min, max);
        }

        return isAny;
    }

    // As without a section: lines first, and then areas, the smallest one first. But only those that are left, and a cut face is an area like all others.
    private static List<MapHit> AtFlat(MapScene scene, MapView view, Vector2 point, ViewSection section)
    {
        var world = view.ToWorld(point);
        var reach = Reach * view.Camera.Zoom;
        var (across, along) = ((int)view.Across, (int)view.Along);
        var at = new Vector2(world[across], world[along]);
        var objects = Selectable(scene).Where(item => !section.CutsAway(item.DrawnBounds)).ToList();
        var ray = FlatRay(objects, view, point);
        var isLeft = section.Clip(ref ray, out var end, out var isThrough);
        var hits = new List<(MapHit Hit, float Order)>();
        foreach (var item in objects)
        {
            var box = item.DrawnBounds;
            if (at.X < box.Min[across] - reach || at.X > box.Max[across] + reach || at.Y < box.Min[along] - reach || at.Y > box.Max[along] + reach)
            {
                continue;
            }

            var (part, nearest) = (-1, float.PositiveInfinity);
            foreach (var (of, from, to) in SectionCutter.LinesLeft(item, section))
            {
                if (Distance(at, new Vector2(from[across], from[along]), new Vector2(to[across], to[along])) <= reach
                    && Math.Min(Vector3.Dot(from, view.Forward), Vector3.Dot(to, view.Forward)) is var depth && depth < nearest)
                {
                    (part, nearest) = (of, depth);
                }
            }

            if (part >= 0)
            {
                hits.Add((new MapHit(item.Id, world, true) { Piece = item.PieceAt(part) }, nearest));
            }
            else if (isLeft && HitOn(item, ray, isThrough) is var (hit, distance) && distance <= end)
            {
                hits.Add((new MapHit(item.Id, world, false) { Piece = hit.Piece }, box.Size[across] * box.Size[along]));
            }
        }

        return hits.OrderBy(hit => hit.Hit.OnLine ? 0 : 1).ThenBy(hit => hit.Order).Select(hit => hit.Hit).ToList();
    }

    private static List<MapHit> AtFlat(MapScene scene, MapView view, Vector2 point)
    {
        var world = view.ToWorld(point);
        var reach = Reach * view.Camera.Zoom;
        var (across, along, depth) = ((int)view.Across, (int)view.Along, (int)view.Depth);
        var towardsViewer = -view.Forward[depth];
        var at = new Vector2(world[across], world[along]);
        var hits = new List<(MapHit Hit, float Order)>();
        foreach (var item in Selectable(scene))
        {
            var box = item.DrawnBounds;
            if (at.X < box.Min[across] - reach || at.X > box.Max[across] + reach
                                               || at.Y < box.Min[along] - reach || at.Y > box.Max[along] + reach)
            {
                continue;
            }

            var height = Math.Max(box.Max[depth] * towardsViewer, box.Min[depth] * towardsViewer);
            var area = box.Size[across] * box.Size[along];
            if (item.Shape is { } shape)
            {
                if (FindFlat(shape, item.Pose, across, along, at, reach) is var (part, onLine))
                {
                    hits.Add((new MapHit(item.Id, world, onLine) { Piece = item.PieceAt(part) }, onLine ? -height : area));
                }

                continue;
            }

            Vector2 Flat(int index)
            {
                var corner = item.Points[index];
                return new Vector2(corner[across], corner[along]);
            }

            if (item.Surface is { } ground)
            {
                // The border is a line. What is inside of it counts in the view from above, and from the side what is not over the ground.
                var isLine = Array.Exists(item.Edges, edge => Distance(at, Flat(edge.From), Flat(edge.To)) <= reach);
                if (isLine || depth == (int)LevelAxis.Y || ground.Raycast(Before(world, box, depth, view.Forward), view.Forward, out _, out _))
                {
                    hits.Add((new MapHit(item.Id, world, isLine), isLine ? -height : area));
                }

                continue;
            }

            var line = Array.FindIndex(item.Edges, edge => Distance(at, Flat(edge.From), Flat(edge.To)) <= reach);
            if (line >= 0)
            {
                // Lines first; of several, the one the viewer is nearest to.
                hits.Add((new MapHit(item.Id, world, true), -height));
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
                hits.Add((new MapHit(item.Id, world, false), area));
            }
        }

        return hits.OrderBy(hit => hit.Hit.OnLine ? 0 : 1).ThenBy(hit => hit.Order).Select(hit => hit.Hit).ToList();
    }

    // The same place in a flat view, but in front of a box.
    private static Vector3 Before(Vector3 place, LevelBounds box, int depth, Vector3 forward)
    {
        place[depth] = forward[depth] < 0 ? box.Max[depth] + 1 : box.Min[depth] - 1;
        return place;
    }

    private static List<MapHit> AtSpatial(IEnumerable<SceneObject> objects, MapRay ray, ViewSection? section, Func<StableId, bool>? counts = null)
    {
        var hits = new List<(MapHit Hit, float Distance)>();
        var (end, isThrough) = (float.PositiveInfinity, false);
        if (section?.Clip(ref ray, out end, out isThrough) == false)
        {
            return [];
        }

        foreach (var item in objects)
        {
            if (!MeetsBox(ray, item.DrawnBounds.Min, item.DrawnBounds.Max) || counts?.Invoke(item.Id) == false)
            {
                continue;
            }

            if (HitOn(item, ray, isThrough) is var (hit, distance) && distance <= end)
            {
                hits.Add((hit.Direction == Vector3.Zero ? hit with { Direction = section!.Value.Normal } : hit, distance));
            }
        }

        return hits.OrderBy(hit => hit.Distance).Select(hit => hit.Hit).ToList();
    }

    // Where a ray meets an object first. When it comes through a section it can begin inside of something solid. Then it has met the cut face, which looks
    // to no side that the object itself knows.
    internal static (MapHit Hit, float Distance)? HitOn(SceneObject item, MapRay ray, bool isThrough)
    {
        isThrough &= !item.IsMark;
        if (item.Shape is { } shape)
        {
            return FindSpatial(shape, item.Pose, ray, isThrough) is var (part, distance, normal)
                ? (new MapHit(item.Id, ray.At(distance), false) { Piece = item.PieceAt(part), Direction = normal }, distance) : null;
        }

        if (item.Surface is { } ground)
        {
            return ground.Raycast(ray.Origin, ray.Direction, out var away, out var up) ? (new MapHit(item.Id, ray.At(away), false) { Direction = up }, away) : null;
        }

        if (isThrough && IsInside(item.Points, item.Faces, ray))
        {
            return (new MapHit(item.Id, ray.Origin, false), 0);
        }

        var nearest = float.PositiveInfinity;
        var (direction, skin) = (Vector3.Zero, default(SceneSkin));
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
                    (nearest, direction, skin) = (distance, face.Normal, face.Skin);
                }
            }
        }

        return float.IsFinite(nearest)
            ? (new MapHit(item.Id, ray.At(nearest), false) { Direction = direction, Face = item.Solid == null ? null : skin.Solid?.Faces[skin.Face].Id }, nearest) : null;
    }

    /// <summary>Whether a ray begins inside of a closed shape: then the first face on its way is one that it leaves through.</summary>
    internal static bool IsInside(Vector3[] points, SceneFace[] faces, MapRay ray)
    {
        var (nearest, leaves) = (float.PositiveInfinity, false);
        foreach (var face in faces)
        {
            for (var i = 0; i < face.Triangles.Length; i += 3)
            {
                var distance = Distance(ray, points[face.Corners[face.Triangles[i]]], points[face.Corners[face.Triangles[i + 1]]], points[face.Corners[face.Triangles[i + 2]]]);
                if (distance < nearest)
                {
                    (nearest, leaves) = (distance, Vector3.Dot(face.Normal, ray.Direction) > 0);
                }
            }
        }

        return leaves;
    }

    // The first part with a line close by, or else the first one with a face there.
    private static (int Part, bool OnLine)? FindFlat(SceneShape shape, Pose pose, int across, int along, Vector2 at, float reach)
    {
        var (line, inside) = (int.MaxValue, int.MaxValue);
        Span<Vector2> corners = stackalloc Vector2[8];
        for (var i = 0; i < shape.BoxBlocks.Length; i++)
        {
            if (!IsNear(shape.BoxBlocks[i]))
            {
                continue;
            }

            foreach (ref readonly var box in BlockOf(shape.Boxes, i, SceneShape.BoxesInBlock))
            {
                box.At(pose, out var center, out var x, out var y, out var z);
                var middle = Flat(center);
                var (a, b, c) = (Flat(x), Flat(y), Flat(z));
                var size = new Vector2(Math.Abs(a.X) + Math.Abs(b.X) + Math.Abs(c.X), Math.Abs(a.Y) + Math.Abs(b.Y) + Math.Abs(c.Y));
                if (Math.Abs(at.X - middle.X) > size.X + reach || Math.Abs(at.Y - middle.Y) > size.Y + reach)
                {
                    continue;
                }

                for (var corner = 0; corner < 8; corner++)
                {
                    corners[corner] = middle + a * Sign(corner, 1) + b * Sign(corner, 2) + c * Sign(corner, 4);
                }

                if (box.Part < line && TouchesBox(corners, at, reach))
                {
                    line = (int)box.Part;
                }

                if (box.Part < inside && IsInBox(corners, at))
                {
                    inside = (int)box.Part;
                }
            }
        }

        foreach (var mesh in shape.Meshes)
        {
            if (mesh.Part < line && Array.Exists(mesh.Edges, edge => Distance(at, World(mesh.Points[edge.From]), World(mesh.Points[edge.To])) <= reach))
            {
                line = mesh.Part;
            }

            if (mesh.Part < inside && Array.Exists(mesh.Faces, face => IsInFace(mesh, face)))
            {
                inside = mesh.Part;
            }
        }

        return line < int.MaxValue ? (line, true) : inside < int.MaxValue ? (inside, false) : null;

        Vector2 Flat(Vector3 point)
        {
            return new Vector2(point[across], point[along]);
        }

        Vector2 World(Vector3 point)
        {
            return Flat(pose.ToWorld(point).ToVector3());
        }

        bool IsNear(in SceneBlock block)
        {
            var half = (block.Max - block.Min) * 0.5f;
            var middle = Flat(pose.Position + Turned.By(pose.Rotation, block.Min + half));
            var (a, b, c) = (Flat(Turned.By(pose.Rotation, new Vector3(half.X, 0, 0))), Flat(Turned.By(pose.Rotation, new Vector3(0, half.Y, 0))), Flat(Turned.By(pose.Rotation, new Vector3(0, 0, half.Z))));
            return Math.Abs(at.X - middle.X) <= Math.Abs(a.X) + Math.Abs(b.X) + Math.Abs(c.X) + reach + 1e-3f
                   && Math.Abs(at.Y - middle.Y) <= Math.Abs(a.Y) + Math.Abs(b.Y) + Math.Abs(c.Y) + reach + 1e-3f;
        }

        bool IsInFace(SceneMesh mesh, SceneFace face)
        {
            for (var i = 0; i < face.Triangles.Length; i += 3)
            {
                if (Contains(World(mesh.Points[face.Corners[face.Triangles[i]]]), World(mesh.Points[face.Corners[face.Triangles[i + 1]]]),
                        World(mesh.Points[face.Corners[face.Triangles[i + 2]]]), at))
                {
                    return true;
                }
            }

            return false;
        }
    }

    // Everything relative to the shape, so that only the ray has to be turned.
    private static (int Part, float Distance, Vector3 Normal)? FindSpatial(SceneShape shape, Pose pose, MapRay ray, bool isThrough)
    {
        ray = new MapRay(Turned.Back(pose.Rotation, ray.Origin - pose.Position), Turned.Back(pose.Rotation, ray.Direction));
        var (nearest, part, normal) = (float.PositiveInfinity, -1, Vector3.Zero);
        for (var i = 0; i < shape.BoxBlocks.Length; i++)
        {
            if (!MeetsBox(ray, shape.BoxBlocks[i].Min, shape.BoxBlocks[i].Max))
            {
                continue;
            }

            foreach (ref readonly var box in BlockOf(shape.Boxes, i, SceneShape.BoxesInBlock))
            {
                Take(DistanceToBox(ray, box, isThrough, out var side), (int)box.Part, side);
            }
        }

        foreach (var mesh in shape.Meshes)
        {
            if (isThrough && mesh.Middle == null && IsInside(mesh.Points, mesh.Faces, ray))
            {
                Take(0, mesh.Part, Vector3.Zero);
                continue;
            }

            foreach (var face in mesh.Faces)
            {
                // The back of a face is not drawn, so it cannot be clicked: one looks through it.
                if (Vector3.Dot(face.Normal, ray.Direction) >= 0)
                {
                    continue;
                }

                for (var i = 0; i < face.Triangles.Length; i += 3)
                {
                    Take(Distance(ray, mesh.Points[face.Corners[face.Triangles[i]]], mesh.Points[face.Corners[face.Triangles[i + 1]]],
                        mesh.Points[face.Corners[face.Triangles[i + 2]]]), mesh.Part, face.Normal);
                }
            }
        }

        return part < 0 ? null : (part, nearest, Turned.By(pose.Rotation, normal));

        void Take(float distance, int of, Vector3 side)
        {
            if (distance < nearest || (distance == nearest && of < part))
            {
                (nearest, part, normal) = (distance, of, side);
            }
        }
    }

    // Where a ray enters a box. From inside one looks through its sides, except when the inside is a cut face.
    private static float DistanceToBox(MapRay ray, in SceneBox box, bool isThrough, out Vector3 side)
    {
        side = default;
        var origin = Turned.Back(box.Rotation, ray.Origin - box.Center);
        var direction = Turned.Back(box.Rotation, ray.Direction);
        var (enter, leave) = (float.NegativeInfinity, float.PositiveInfinity);
        for (var axis = 0; axis < 3; axis++)
        {
            var half = box.Size[axis] * 0.5f;
            if (Math.Abs(direction[axis]) < 1e-12f)
            {
                if (Math.Abs(origin[axis]) > half)
                {
                    return float.PositiveInfinity;
                }

                continue;
            }

            var (a, b) = ((-half - origin[axis]) / direction[axis], (half - origin[axis]) / direction[axis]);
            leave = Math.Min(leave, Math.Max(a, b));
            if (Math.Min(a, b) > enter)
            {
                enter = Math.Min(a, b);
                side = default;
                side[axis] = direction[axis] > 0 ? -1 : 1;
            }
        }

        if (isThrough && enter < 0 && leave > 0)
        {
            side = default;
            return 0;
        }

        side = Turned.By(box.Rotation, side);
        return enter <= leave && enter >= 0 ? enter : float.PositiveInfinity;
    }

    private static bool IsInside(SceneShape shape, Pose pose, MapView view, Vector2 min, Vector2 max, bool whole)
    {
        Span<Vector2> corners = stackalloc Vector2[8];
        switch (Look(shape.Bounds.Min, shape.Bounds.Max, corners))
        {
            case Place.Outside: return false;
            case Place.Inside: return true;
        }

        var touches = false;
        for (var i = 0; i < shape.BoxBlocks.Length; i++)
        {
            var block = Look(shape.BoxBlocks[i].Min, shape.BoxBlocks[i].Max, corners);
            if (block == Place.Inside)
            {
                touches = true;
                continue;
            }

            if (block == Place.Outside)
            {
                if (whole)
                {
                    return false;
                }

                continue;
            }

            foreach (ref readonly var box in BlockOf(shape.Boxes, i, SceneShape.BoxesInBlock))
            {
                box.At(pose, out var center, out var x, out var y, out var z);
                for (var corner = 0; corner < 8; corner++)
                {
                    if (!view.TryToScreen(center + x * Sign(corner, 1) + y * Sign(corner, 2) + z * Sign(corner, 4), out corners[corner]))
                    {
                        return false;
                    }
                }

                if (whole && !AllInside(corners, min, max))
                {
                    return false;
                }

                touches = touches || (!whole && CrossesBox(corners, min, max));
            }
        }

        foreach (var mesh in shape.Meshes)
        {
            var points = new Vector2[mesh.Points.Length];
            for (var i = 0; i < points.Length; i++)
            {
                if (!view.TryToScreen(pose.ToWorld(mesh.Points[i]).ToVector3(), out points[i]))
                {
                    return false;
                }
            }

            if (whole && !AllInside(points, min, max))
            {
                return false;
            }

            touches = touches || (!whole && Array.Exists(mesh.Edges, edge => Crosses(points[edge.From], points[edge.To], min, max)));
        }

        return whole || touches;

        // What is in a box is on the screen between its corners. That says nothing when a part of the box is behind the viewer.
        Place Look(Vector3 low, Vector3 high, Span<Vector2> at)
        {
            var (left, right) = (new Vector2(float.PositiveInfinity), new Vector2(float.NegativeInfinity));
            for (var corner = 0; corner < 8; corner++)
            {
                var point = new Vector3((corner & 1) == 0 ? low.X : high.X, (corner & 2) == 0 ? low.Y : high.Y, (corner & 4) == 0 ? low.Z : high.Z);
                if (!view.TryToScreen(pose.Position + Turned.By(pose.Rotation, point), out at[corner]))
                {
                    return Place.Unknown;
                }

                (left, right) = (Vector2.Min(left, at[corner]), Vector2.Max(right, at[corner]));
            }

            return left.X >= min.X && left.Y >= min.Y && right.X <= max.X && right.Y <= max.Y ? Place.Inside
                : left.X > max.X || left.Y > max.Y || right.X < min.X || right.Y < min.Y ? Place.Outside
                : Place.Unknown;
        }
    }

    private enum Place
    {
        Unknown,
        Inside,
        Outside
    }

    private static ReadOnlySpan<T> BlockOf<T>(T[] items, int block, int length)
    {
        return items.AsSpan(block * length, Math.Min(length, items.Length - block * length));
    }

    private static float Sign(int corner, int axis)
    {
        return (corner & axis) == 0 ? -1 : 1;
    }

    // Corners are numbered by their sides, so a line leads from each to those that differ in one bit.
    private static bool TouchesBox(ReadOnlySpan<Vector2> corners, Vector2 at, float reach)
    {
        for (var axis = 1; axis < 8; axis <<= 1)
        {
            for (var corner = 0; corner < 8; corner++)
            {
                if ((corner & axis) == 0 && Distance(at, corners[corner], corners[corner | axis]) <= reach)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool CrossesBox(ReadOnlySpan<Vector2> corners, Vector2 min, Vector2 max)
    {
        for (var axis = 1; axis < 8; axis <<= 1)
        {
            for (var corner = 0; corner < 8; corner++)
            {
                if ((corner & axis) == 0 && Crosses(corners[corner], corners[corner | axis], min, max))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsInBox(ReadOnlySpan<Vector2> corners, Vector2 at)
    {
        for (var axis = 1; axis < 8; axis <<= 1)
        {
            var (across, along) = (axis == 1 ? 2 : 1, axis == 4 ? 2 : 4);
            foreach (var side in (ReadOnlySpan<int>)[0, axis])
            {
                if (Contains(corners[side], corners[side | across], corners[side | across | along], at)
                    || Contains(corners[side], corners[side | across | along], corners[side | along], at))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static IEnumerable<SceneObject> Visible(MapScene scene)
    {
        return scene.Shown.Where(item => item is { HasGeometry: true, IsHidden: false });
    }

    // What a script has just made is not in the level, so there is nothing to select.
    private static IEnumerable<SceneObject> Selectable(MapScene scene)
    {
        return Visible(scene).Where(item => !item.Id.IsNone);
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

    /// <summary>Whether nothing is between the viewer and a point. In a flat view everything counts as seen.</summary>
    /// <param name="counts">Which objects can hide it.</param>
    internal static bool IsSeen(MapScene scene, MapView view, Vector3 point, Func<SceneObject, bool> counts)
    {
        if (view.IsFlat)
        {
            return true;
        }

        var away = Vector3.Distance(point, view.Camera.Position);
        var ray = new MapRay(view.Camera.Position, (point - view.Camera.Position) / Math.Max(away, 1e-6f));
        var isThrough = false;
        if (view.Section?.Clip(ref ray, out _, out isThrough) == false)
        {
            return false;
        }

        away = Vector3.Distance(point, ray.Origin);
        var enough = away * (1 - 1e-3f) - 1e-3f; // The faces that the point itself is on do not hide it.
        foreach (var item in Visible(scene))
        {
            if (!item.IsMark && counts(item) && MeetsBox(ray, item.DrawnBounds.Min, item.DrawnBounds.Max) && HitOn(item, ray, isThrough) is var (_, distance) && distance < enough)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Whether any part of a box is in the picture of a 3D view that is outside of the box, also when something is in front of it.</summary>
    internal static bool IsPartlyIn(MapView view, LevelBounds box)
    {
        var corners = box.Corners();
        for (var axis = 1; axis < 8; axis <<= 1)
        {
            for (var corner = 0; corner < 8; corner++)
            {
                var (from, to) = (corners[corner], corners[corner | axis]);
                if ((corner & axis) == 0 && view.ClipToFront(ref from, ref to) && Crosses(view.ToScreen(from), view.ToScreen(to), Vector2.Zero, view.Size))
                {
                    return true;
                }
            }
        }

        // No line of it is in the picture, but one of its sides can fill all of it.
        return MeetsBox(view.RayAt(view.Size / 2), box.Min, box.Max);
    }

    private static bool MeetsBox(MapRay ray, Vector3 min, Vector3 max)
    {
        float start = 0, end = float.PositiveInfinity;
        for (var axis = 0; axis < 3; axis++)
        {
            var direction = ray.Direction[axis];
            var (low, high) = (min[axis] - ray.Origin[axis], max[axis] - ray.Origin[axis]);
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
