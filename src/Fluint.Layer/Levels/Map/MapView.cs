//
// MapView.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Levels.Map;

/// <summary>A half-line. <paramref name="Direction" /> has length 1.</summary>
public readonly record struct MapRay(Vector3 Origin, Vector3 Direction)
{
    public Vector3 At(float distance)
    {
        return Origin + Direction * distance;
    }
}

/// <summary>
///     The connection between points on the screen and points in the level, for one view with one camera.
/// </summary>
/// <remarks>
///     <para>
///         Screen positions are in points (a Retina display has two pixels per point), from the view's top-left corner,
///         with y growing downwards. The flat views are described at <see cref="LevelView" />.
///     </para>
///     <para>
///         It never changes: moving the camera means calculating a new <see cref="LevelCamera" /> with one of the methods
///         here and storing it in <see cref="LevelSession.Cameras" />. That keeps it free of side effects, so tools,
///         commands and tests all calculate the same way.
///     </para>
/// </remarks>
public sealed class MapView
{
    /// <summary>The most and fewest metres per point that the flat views can be zoomed to.</summary>
    public const float MinimumZoom = 0.0002f, MaximumZoom = 5;

    // In the 3D view nothing closer than this can be seen.
    private const float Near = 0.05f;

    // The target of the 3D view is never closer than this, or its direction would be lost in the rounding.
    private const float LeastAhead = 0.5f;

    // The camera's own axes in the world. Forward points into the picture.
    private readonly Vector3 _right, _up, _forward;

    // In the 3D view: half the height of the picture one metre in front of the camera.
    private readonly float _slope;

    /// <param name="direction">Where the viewer looks from.</param>
    /// <param name="camera">What is in the middle, and how large. Numbers that the view cannot show are brought into its range.</param>
    /// <param name="size">In points.</param>
    /// <param name="id">See <see cref="Id" />.</param>
    /// <param name="section">See <see cref="Section" />.</param>
    public MapView(LevelView direction, LevelCamera camera, Vector2 size, string id = "", ViewSection? section = null)
    {
        (Direction, Id, Section) = (direction, id, section);
        Size = new Vector2(Math.Max(size.X, 1), Math.Max(size.Y, 1));
        (_right, _up, _forward) = IsFlat ? LevelViews.Axes(direction) : Basis(camera);
        camera = camera with { View = direction };
        Camera = IsFlat
            ? camera with { Zoom = Math.Clamp(camera.Zoom, MinimumZoom, MaximumZoom) }
            : camera with { Zoom = Math.Clamp(camera.Zoom, 10, 120) };
        _slope = MathF.Tan(Camera.Zoom * MathF.PI / 360);
    }

    /// <summary>Which of the views on the screen it is, or empty for one that is only calculated with. Two views can look in the same direction, so nothing else tells them apart.</summary>
    public string Id
    {
        get;
    }

    public LevelView Direction
    {
        get;
    }

    public LevelCamera Camera
    {
        get;
    }

    /// <summary>Where the view cuts the level open, or null when it shows all of it. What is cut away cannot be seen or clicked.</summary>
    public ViewSection? Section
    {
        get;
    }

    /// <summary>In points.</summary>
    public Vector2 Size
    {
        get;
    }

    /// <summary>True for the drawings, false for the 3D view.</summary>
    public bool IsFlat => Direction != LevelView.Perspective;

    /// <summary>The world axis that runs across a flat view. In some it grows to the left, see <see cref="Right" />.</summary>
    public LevelAxis Across => Direction is LevelView.Left or LevelView.Right ? LevelAxis.Z : LevelAxis.X;

    /// <summary>The world axis that runs along the height of a flat view. In some it grows downwards, see <see cref="Up" />.</summary>
    public LevelAxis Along => IsUpright ? LevelAxis.Y : LevelAxis.Z;

    /// <summary>The world axis a flat view looks along, which cannot be seen or changed in it.</summary>
    public LevelAxis Depth => !IsUpright ? LevelAxis.Y : Direction is LevelView.Front or LevelView.Back ? LevelAxis.Z : LevelAxis.X;

    // Whether up in the picture is up in the world.
    private bool IsUpright => Direction is not (LevelView.Top or LevelView.Bottom);

    /// <summary>The direction that is right on the screen, in the world.</summary>
    public Vector3 Right => _right;

    /// <summary>The direction that is up on the screen, in the world.</summary>
    public Vector3 Up => _up;

    /// <summary>The direction the viewer looks in.</summary>
    public Vector3 Forward => _forward;

    /// <summary>A view as the user left it, or a sensible first one that shows the level.</summary>
    /// <param name="session">Whose.</param>
    /// <param name="id">Which, for <see cref="LevelSession.Cameras" />.</param>
    /// <param name="direction">Where it looks from now. When the camera is from another direction, it goes on showing the same place equally large.</param>
    /// <param name="size">In points.</param>
    /// <param name="section">See <see cref="Section" />.</param>
    public static MapView Of(LevelSession session, string id, LevelView direction, Vector2 size, ViewSection? section = null)
    {
        if (session.Cameras.TryGetValue(id, out var camera))
        {
            return camera.View is { } before && before != direction ? new MapView(before, camera, size, id, section).From(direction) : new MapView(direction, camera, size, id, section);
        }

        // Nothing built yet: about 16 metres, a comfortable room and its surroundings.
        var first = new MapView(direction, FirstCamera(direction), size, id, section);
        var bounds = session.Document.Bounds() ?? new LevelBounds(new Vector3(-6, 0, -6), new Vector3(6, 4, 6));
        return first.With(first.Framing(bounds));
    }

    /// <summary>The same view with another camera.</summary>
    public MapView With(LevelCamera camera)
    {
        return new MapView(Direction, camera, Size, Id, Section);
    }

    /// <summary>The same place from another direction, and as large as it is now.</summary>
    public MapView From(LevelView direction)
    {
        if (direction == Direction)
        {
            return this;
        }

        var (target, scale) = (Camera.Target, MetresPerPoint(Camera.Target));
        if (direction != LevelView.Perspective)
        {
            return new MapView(direction, new LevelCamera(target, target, scale), Size, Id, Section);
        }

        var first = new MapView(direction, FirstCamera(direction), Size, Id, Section);
        var distance = scale * Size.Y * 0.5f / first._slope;
        return first.With(first.Camera with { Position = target - first._forward * distance, Target = target });
    }

    /// <summary>Where a point in the world is on the screen. For the 3D view see <see cref="TryToScreen" />.</summary>
    public Vector2 ToScreen(Vector3 world)
    {
        TryToScreen(world, out var screen);
        return screen;
    }

    /// <summary>Where a point in the world is on the screen. False when it is behind the 3D camera.</summary>
    public bool TryToScreen(Vector3 world, out Vector2 screen)
    {
        if (IsFlat)
        {
            var offset = world - Camera.Target;
            screen = Size * 0.5f + new Vector2(Vector3.Dot(offset, _right), -Vector3.Dot(offset, _up)) / Camera.Zoom;
            return true;
        }

        var away = world - Camera.Position;
        var depth = Vector3.Dot(away, _forward);
        var scale = Size.Y * 0.5f / (Math.Max(depth, Near) * _slope);
        screen = Size * 0.5f + new Vector2(Vector3.Dot(away, _right), -Vector3.Dot(away, _up)) * scale;
        return depth >= Near;
    }

    /// <summary>
    ///     Cuts off the part of a line that is behind the 3D camera, because a point behind it has no place on the screen.
    ///     False when nothing is left.
    /// </summary>
    public bool ClipToFront(ref Vector3 from, ref Vector3 to)
    {
        if (IsFlat)
        {
            return true;
        }

        var a = Vector3.Dot(from - Camera.Position, _forward) - Near;
        var b = Vector3.Dot(to - Camera.Position, _forward) - Near;
        if (a < 0 && b < 0)
        {
            return false;
        }

        if (a < 0)
        {
            from += (to - from) * (a / (a - b));
        }
        else if (b < 0)
        {
            to += (from - to) * (b / (b - a));
        }

        return true;
    }

    /// <summary>
    ///     The point in the world under a point on the screen. Flat views: at the depth of the camera's target. The 3D
    ///     view: at the distance of the target.
    /// </summary>
    public Vector3 ToWorld(Vector2 screen)
    {
        if (IsFlat)
        {
            var offset = (screen - Size * 0.5f) * Camera.Zoom;
            return Camera.Target + _right * offset.X - _up * offset.Y;
        }

        var ray = RayAt(screen);
        var distance = Vector3.Dot(Camera.Target - Camera.Position, _forward);
        return ray.At(distance / Vector3.Dot(ray.Direction, _forward));
    }

    /// <summary>Everything in the world that is under a point on the screen, starting at the viewer.</summary>
    public MapRay RayAt(Vector2 screen)
    {
        if (IsFlat)
        {
            return new MapRay(ToWorld(screen) - _forward * 1e5f, _forward);
        }

        var offset = (screen - Size * 0.5f) * (_slope / (Size.Y * 0.5f));
        return new MapRay(Camera.Position, Vector3.Normalize(_forward + _right * offset.X - _up * offset.Y));
    }

    /// <summary>How many metres one point on the screen is, at a place in the world.</summary>
    public float MetresPerPoint(Vector3 at)
    {
        return IsFlat
            ? Camera.Zoom
            : Math.Max(Vector3.Dot(at - Camera.Position, _forward), Near) * _slope / (Size.Y * 0.5f);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Moving the camera
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>The camera after dragging the picture by some points.</summary>
    public LevelCamera Panned(Vector2 points)
    {
        var scale = MetresPerPoint(Camera.Target);
        return Moved((_up * points.Y - _right * points.X) * scale);
    }

    /// <summary>The camera after moving it, and what it looks at, through the world.</summary>
    public LevelCamera Moved(Vector3 by)
    {
        return Camera with { Position = Camera.Position + by, Target = Camera.Target + by };
    }

    /// <summary>
    ///     The camera after zooming so that what is under <paramref name="screen" /> stays there. A factor below 1 shows
    ///     less, larger. The 3D camera moves instead of changing its angle.
    /// </summary>
    public LevelCamera ZoomedAt(Vector2 screen, float factor)
    {
        if (!IsFlat)
        {
            return Approached(ToWorld(screen), Vector3.Distance(Camera.Position, ToWorld(screen)) * (1 - factor));
        }

        var before = ToWorld(screen);
        var zoomed = With(Camera with { Zoom = Camera.Zoom * factor });
        return zoomed.Moved(before - zoomed.ToWorld(screen));
    }

    /// <summary>
    ///     The 3D camera after moving straight towards a point, or away from it with a negative number. The point stays where it is on the
    ///     screen, and <see cref="LevelCamera.Target" /> is then as deep in the picture as the point.
    /// </summary>
    /// <param name="point">In the world.</param>
    /// <param name="metres">How far. It may be further than the point is away.</param>
    public LevelCamera Approached(Vector3 point, float metres)
    {
        var way = point - Camera.Position;
        return With(way.Length() > 1e-6f ? Moved(Vector3.Normalize(way) * metres) : Camera).AimedAt(point);
    }

    /// <summary>The same picture of the 3D view, with <see cref="LevelCamera.Target" /> as far away as a point. Dragging the picture and turning the view to another direction go by that.</summary>
    public LevelCamera AimedAt(Vector3 point)
    {
        // A little ahead at least, also when the point is behind the camera by now.
        return Camera with { Target = Camera.Position + _forward * Math.Max(Vector3.Dot(point - Camera.Position, _forward), LeastAhead) };
    }

    /// <summary>The 3D camera after turning around a point: <paramref name="degrees" />.X sideways, .Y up and down.</summary>
    public LevelCamera Orbited(Vector3 pivot, Vector2 degrees)
    {
        return Turned(degrees, pivot);
    }

    /// <summary>The 3D camera after turning on the spot, like a head.</summary>
    public LevelCamera Looked(Vector2 degrees)
    {
        return Turned(degrees, Camera.Position);
    }

    /// <summary>The camera moved so that a box fills most of the view. The 3D camera keeps its direction.</summary>
    public LevelCamera Framing(LevelBounds bounds)
    {
        var center = bounds.Center;
        if (IsFlat)
        {
            var width = Math.Abs(Vector3.Dot(bounds.Size, _right));
            var height = Math.Abs(Vector3.Dot(bounds.Size, _up));
            // At least a metre, so that a single point does not fill the screen; a sixth of the view stays free.
            var zoom = Math.Max(Math.Max(width, 1) / Size.X, Math.Max(height, 1) / Size.Y) * 1.35f;
            return Camera with { Position = center, Target = center, Zoom = Math.Clamp(zoom, MinimumZoom, MaximumZoom) };
        }

        var radius = Math.Max(bounds.Size.Length() * 0.5f, 0.75f);
        var slope = _slope * Math.Min(1, Size.X / Size.Y);
        var distance = radius / MathF.Sin(MathF.Atan(slope)) * 1.05f;
        return Camera with { Position = center - _forward * distance, Target = center };
    }

    // ---------------------------------------------------------------------------------------------------------
    // For drawing
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>The matrix that puts the world in front of the camera.</summary>
    public Matrix ViewMatrix()
    {
        var eye = IsFlat ? Camera.Target : Camera.Position;
        return Matrix.LookAtRH(eye, eye + _forward, _up);
    }

    public Matrix ProjectionMatrix()
    {
        if (IsFlat)
        {
            var half = Size * (Camera.Zoom * 0.5f);
            return Matrix.OrthoOffCenterRH(-half.X, half.X, -half.Y, half.Y, -1e5f, 1e5f);
        }

        return Matrix.PerspectiveFovRH(Camera.Zoom * MathF.PI / 180, Size.X / Size.Y, Near, Reach(Camera));
    }

    /// <summary>How far the 3D view shows anything, in metres: enough for a large level seen from outside.</summary>
    public static float Reach(LevelCamera camera)
    {
        return Math.Max(1000, Vector3.Distance(camera.Position, camera.Target) * 10);
    }

    private static LevelCamera FirstCamera(LevelView direction)
    {
        // From above the south-east corner, like the pictures that commands draw.
        return new LevelCamera(new Vector3(1, 0.9f, 1.25f), Vector3.Zero, direction == LevelView.Perspective ? 60 : 0.02f);
    }

    private LevelCamera Turned(Vector2 degrees, Vector3 pivot)
    {
        // Straight up and down is left out: there "north is up on the screen" stops meaning anything.
        const float steepest = 89 * MathF.PI / 180;
        var pitch = MathF.Asin(Math.Clamp(_forward.Y, -1, 1));
        var yaw = MathF.Atan2(_forward.X, -_forward.Z);
        var newPitch = Math.Clamp(pitch + degrees.Y * MathF.PI / 180, -steepest, steepest);
        var newYaw = yaw + degrees.X * MathF.PI / 180;

        var forward = Towards(newYaw, newPitch);
        var turned = With(Camera with { Target = Camera.Position + forward });

        // Where the pivot is, measured along the camera's own axes, stays the same.
        var offset = pivot - Camera.Position;
        var position = pivot - turned._right * Vector3.Dot(offset, _right) - turned._up * Vector3.Dot(offset, _up)
                       - turned._forward * Vector3.Dot(offset, _forward);
        var distance = Vector3.Distance(Camera.Position, Camera.Target);
        return Camera with { Position = position, Target = position + forward * distance };
    }

    private static Vector3 Towards(float yaw, float pitch)
    {
        return new Vector3(MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Sin(pitch), -MathF.Cos(yaw) * MathF.Cos(pitch));
    }

    private static (Vector3 Right, Vector3 Up, Vector3 Forward) Basis(LevelCamera camera)
    {
        var forward = camera.Target - camera.Position;
        forward = forward.Length() > 1e-6f ? Vector3.Normalize(forward) : -Axis(2);
        var right = Vector3.Cross(forward, Axis(1));
        right = right.Length() > 1e-4f ? Vector3.Normalize(right) : Axis(0);
        return (right, Vector3.Cross(right, forward), forward);
    }

    private static Vector3 Axis(int index)
    {
        return ((LevelAxis)index).ToVector();
    }
}
