//
// SketchPlane.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Tools;

/// <summary>The flat surface that something is drawn on. What is drawn stays in it, whatever the mouse is over later.</summary>
/// <param name="Origin">
///     Where its own coordinates begin. On a plane that is straight in the world they are the coordinates of the world, so the grid is
///     the same; on a slope they begin at the lowest corner of the face.
/// </param>
/// <param name="Right">The first of its two directions, always level.</param>
/// <param name="Up">The second one.</param>
/// <param name="Normal">Away from what it is on.</param>
/// <param name="Block">The block it is a face of, or <see cref="StableId.None" />.</param>
/// <param name="Face">Which face of it.</param>
/// <param name="Corners">Corners of that face in its own coordinates. Something can be drawn exactly to them.</param>
internal sealed record SketchPlane(Vector3 Origin, Vector3 Right, Vector3 Up, Vector3 Normal, StableId Block, int? Face, IReadOnlyList<Vector2> Corners)
{
    // Near the horizon one point of the mouse would be a kilometre.
    private const float Farthest = 1000;

    // This far inside of an outline, in points of the screen, it is certain on which side of an edge of a block one is.
    private const float Inside = 3;

    /// <summary>What it is on: <see cref="Block" />, or something that cannot be cut, such as a copy of a prefab or a tree.</summary>
    public StableId Thing
    {
        get;
        init;
    }

    /// <summary>In a flat view the face can be a slope. This is how far it rises above the plane, towards the viewer.</summary>
    public float Above
    {
        get;
        init;
    }

    /// <summary>The axis of the world it looks along, or null for a slope.</summary>
    public int? Axis => AxisOf(Normal);

    /// <summary>
    ///     What is under the mouse: a face of a block, the ground, or in a flat view, where there is nothing, the plane where the last
    ///     block began. In a flat view it always faces the viewer.
    /// </summary>
    public static SketchPlane Under(IMapContext context, Vector2 pointer)
    {
        var view = context.View;
        var hit = context.PickSurface(pointer);
        if (view.IsFlat && hit.Id == StableId.None)
        {
            return Through(view.Depth.ToVector() * context.State.LastBlock.Min[(int)view.Depth], -view.Forward);
        }

        // The mouse is out by a little.
        var there = new Vector3(MathF.Round(hit.Point.X, 3), MathF.Round(hit.Point.Y, 3), MathF.Round(hit.Point.Z, 3));
        if (hit.Face is not { } face || !context.Document.Registry.TryGetEntity(hit.Id, out var entity) || !context.Document.TryGetSolid(entity, out var solid)
            || !solid.TryGetFace(face, out var side))
        {
            // On something that is no block, such as a tree, one can draw but not cut.
            var normal = hit.Id == StableId.None ? Vector3.UnitY : view.IsFlat ? -view.Forward : Vector3.Normalize(hit.Direction);
            return Through(there, normal) with { Thing = hit.Id };
        }

        var pose = context.Document.PoseOf(entity);
        var corners = solid.Corners(side).Select(corner => pose.ToWorld(corner).ToVector3()).ToList();
        var away = pose.DirectionToWorld(solid.Normal(side)).ToVector3();
        if (view.IsFlat && Vector3.Dot(away, -view.Forward) < 1 - 1e-6f)
        {
            var level = Through(there, -view.Forward);
            return level with
            {
                Block = hit.Id, Thing = hit.Id, Face = face, Corners = [.. corners.Select(level.ToPlane).Distinct()],
                Above = Math.Max(corners.Max(corner => Vector3.Dot(corner - level.Origin, level.Normal)), 0)
            };
        }

        var lowest = corners.OrderBy(corner => MathF.Round(corner.Y, 3)).ThenBy(corner => corner.X).ThenBy(corner => corner.Z).First();
        // A face can be bent, and then only the place under the mouse is right.
        var isFlat = corners.All(corner => Math.Abs(Vector3.Dot(corner - lowest, away)) < 2e-3f);
        var plane = Through(isFlat ? lowest : hit.Point, away) with { Block = hit.Id, Thing = hit.Id, Face = face };
        return plane with { Corners = [.. corners.Select(plane.ToPlane).Distinct()] };
    }

    /// <summary>
    ///     What a shape in a flat view lies on: what is seen just inside of its first corner. The corner itself is often exactly on the
    ///     edge of a block, where it would be a matter of luck.
    /// </summary>
    /// <param name="outline">In the coordinates of this plane, which are also those of the result.</param>
    public SketchPlane Below(IMapContext context, IReadOnlyList<Vector2> outline)
    {
        var (corner, before, after) = (outline[0], outline[^1] - outline[0], outline[1] - outline[0]);
        var way = Vector2.Normalize(before) + Vector2.Normalize(after);
        way = way.Length() < 1e-2f ? Vector2.Normalize(new Vector2(-after.Y, after.X)) : Vector2.Normalize(way);
        way *= Math.Min(context.View.MetresPerPoint(ToWorld(corner)) * Inside, Math.Min(before.Length(), after.Length()) / 4);
        Double2[] corners = [.. outline.Select(point => new Double2(point.X, point.Y))];
        var inside = ((Vector2[])[corner + way, corner - way]).Where(point => PolygonMath.Contains(corners, new Double2(point.X, point.Y))).Append(corner).First();
        return Under(context, context.View.ToScreen(ToWorld(inside)));
    }

    public static SketchPlane Through(Vector3 point, Vector3 normal)
    {
        if (AxisOf(normal) is { } axis)
        {
            var straight = Vector3.Zero;
            straight[axis] = MathF.Sign(normal[axis]);
            normal = straight;
            point *= ((LevelAxis)axis).ToVector();
        }

        var right = Math.Abs(normal.Y) > 0.99999f ? Vector3.UnitX : Vector3.Normalize(Vector3.Cross(Vector3.UnitY, normal));
        return new SketchPlane(point, right, Vector3.Cross(normal, right), normal, StableId.None, null, []);
    }

    public Vector2 ToPlane(Vector3 world)
    {
        return new Vector2(Vector3.Dot(world - Origin, Right), Vector3.Dot(world - Origin, Up));
    }

    public Vector3 ToWorld(Vector2 point)
    {
        return Origin + Right * point.X + Up * point.Y;
    }

    /// <summary>Where the mouse points in it, or null when it points past it.</summary>
    public Vector2? At(MapView view, Vector2 pointer)
    {
        if (view.IsFlat)
        {
            return ToPlane(view.ToWorld(pointer));
        }

        return SpatialGizmo.InPlane(view.RayAt(pointer), Origin, Normal) is { } point && Vector3.Distance(point, view.Camera.Position) < Farthest ? ToPlane(point) : null;
    }

    /// <summary>What the mouse catches in it, or null.</summary>
    /// <param name="context">The editor.</param>
    /// <param name="pointer">In the view.</param>
    /// <param name="from">Where the line begins that is being drawn.</param>
    public MapCatch? Catch(IMapContext context, Vector2 pointer, Vector2? from = null)
    {
        return context.Catch(pointer, new CatchOptions { Plane = (Origin, Normal), From = from is { } start ? ToWorld(start) : null });
    }

    /// <summary>The point to begin at: what the mouse catches, a corner of what it is drawn on when one is near, or a place on the grid. Null above the horizon.</summary>
    /// <param name="context">The editor.</param>
    /// <param name="pointer">In the view.</param>
    /// <param name="marks">Whether to mark what the point has caught. Not when it is the place where the button went down.</param>
    public Vector2? FirstPoint(IMapContext context, Vector2 pointer, bool marks = false)
    {
        if (Catch(context, pointer) is { } caught)
        {
            context.Caught = marks ? caught : context.Caught;
            return ToPlane(caught.Point);
        }

        if (At(context.View, pointer) is not { } at)
        {
            return null;
        }

        // On a face that is not on the grid, its corners are what one wants to begin at.
        var corner = Corners.Where(_ => context.GridStep > 0).Select(point => (Vector2?)point)
            .MinBy(point => Vector2.Distance(context.View.ToScreen(ToWorld(point!.Value)), pointer));
        return corner is { } near && Vector2.Distance(context.View.ToScreen(ToWorld(near)), pointer) <= LineDrawing.DoubleClickReach ? near : Snap(at, context.GridStep);
    }

    public static Vector2 Snap(Vector2 point, float step)
    {
        return new Vector2(Snapping.Snap(point.X, step), Snapping.Snap(point.Y, step));
    }

    private static int? AxisOf(Vector3 normal)
    {
        for (var axis = 0; axis < 3; axis++)
        {
            if (Math.Abs(normal[axis]) > 1 - 1e-6f)
            {
                return axis;
            }
        }

        return null;
    }
}
