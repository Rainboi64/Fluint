//
// ViewCut.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Editor.Map.Scene;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Rendering;

/// <summary>What of the level a view can see. Everything else need not be sent to the graphics card.</summary>
/// <remarks>It is careful: what it leaves out cannot be seen, but not everything that it keeps can.</remarks>
internal readonly struct ViewCut
{
    // Lines have a width on the screen, so they reach into the picture from outside of it. In points.
    private const float Border = 10;

    private readonly Vector3 _eye, _forward;
    private readonly float _pointsPerMetre;
    private readonly Plane _a, _b, _c, _d, _front;

    /// <param name="view">What is seen.</param>
    /// <param name="shortLines">See <c>MapRenderer.ShortLines</c>, with the third number in points.</param>
    public ViewCut(MapView view, Vector4 shortLines)
    {
        var projection = view.ProjectionMatrix();
        var (width, height) = (1 + Border * 2 / view.Size.X, 1 + Border * 2 / view.Size.Y);
        var (right, up) = (view.Right * projection.M11, view.Up * projection.M22);
        _forward = view.Forward;
        IsFlat = view.IsFlat;
        _eye = view.IsFlat ? view.Camera.Target : view.Camera.Position;
        (_pointsPerMetre, FadedFrom, ShortAs) = (0, 0, 0);
        if (view.IsFlat)
        {
            (_a, _b, _c, _d) = (PlaneAt(right, width), PlaneAt(-right, width), PlaneAt(up, height), PlaneAt(-up, height));
            _front = new Plane(default, 1);
            // Everything is equally far away here.
            (_pointsPerMetre, ShortAs) = (1 / view.Camera.Zoom, shortLines.Z);
            return;
        }

        (_a, _b, _c, _d) = (PlaneAt(_forward * width + right, 0), PlaneAt(_forward * width - right, 0), PlaneAt(_forward * height + up, 0), PlaneAt(_forward * height - up, 0));
        _front = PlaneAt(_forward, 0);

        // A line that leads away from the middle of the picture looks longer towards its corners.
        var slant = MathF.Sqrt(1 + 1 / (projection.M11 * projection.M11) + 1 / (projection.M22 * projection.M22));
        _pointsPerMetre = projection.M22 * view.Size.Y * 0.5f * slant * 1.1f;
        (FadedFrom, ShortAs) = (shortLines.Y * 1.01f, shortLines.Z);
    }

    /// <summary>What light from far away passes on its way to a square. Everything towards the light belongs to it, however far.</summary>
    /// <param name="right">One axis of the square.</param>
    /// <param name="up">The other one.</param>
    /// <param name="forward">Where the light goes to.</param>
    /// <param name="middle">Its middle on those axes, counted from the point 0.</param>
    /// <param name="half">Half its width, in metres.</param>
    public ViewCut(Vector3 right, Vector3 up, Vector3 forward, Vector2 middle, float half)
    {
        (_forward, IsFlat, _eye) = (forward, true, right * middle.X + up * middle.Y);
        (_pointsPerMetre, FadedFrom, ShortAs) = (0, 0, 0);
        (_a, _b, _c, _d) = (new Plane(right, half - middle.X), new Plane(-right, half + middle.X), new Plane(up, half - middle.Y), new Plane(-up, half + middle.Y));
        _front = new Plane(default, 1);
    }

    /// <summary>What a lamp shines on through a square in front of it.</summary>
    /// <param name="eye">Where the lamp is.</param>
    /// <param name="right">One axis of the square.</param>
    /// <param name="up">The other one.</param>
    /// <param name="forward">Where the square is.</param>
    /// <param name="half">Half its width when it is one metre away.</param>
    public ViewCut(Vector3 eye, Vector3 right, Vector3 up, Vector3 forward, float half)
    {
        (_forward, IsFlat, _eye) = (forward, false, eye);
        (_pointsPerMetre, FadedFrom, ShortAs) = (0, 0, 0);
        (_a, _b, _c, _d) = (PlaneAt(forward * half + right, 0), PlaneAt(forward * half - right, 0), PlaneAt(forward * half + up, 0), PlaneAt(forward * half - up, 0));
        _front = PlaneAt(forward, 0);
    }

    private ViewCut(in ViewCut other, Pose pose)
    {
        this = other;
        _eye = Turned.Back(pose.Rotation, other._eye - pose.Position);
        _forward = Turned.Back(pose.Rotation, other._forward);
        (_a, _b, _c, _d, _front) = (Turn(other._a), Turn(other._b), Turn(other._c), Turn(other._d), Turn(other._front));

        Plane Turn(Plane plane)
        {
            return new Plane(Turned.Back(pose.Rotation, plane.Normal), plane.Distance + Vector3.Dot(plane.Normal, pose.Position));
        }
    }

    public bool IsFlat { get; }

    private float FadedFrom { get; }

    private float ShortAs { get; }

    /// <summary>The same view as seen by something at a place, whose own points can then be asked for.</summary>
    public ViewCut From(Pose pose)
    {
        return new ViewCut(this, pose);
    }

    /// <summary>1 when a ball is seen as a whole, 0 when a part of it may be, -1 when nothing is.</summary>
    public int Sees(Vector3 center, float radius)
    {
        var nearest = Math.Min(Math.Min(Math.Min(_a.To(center), _b.To(center)), Math.Min(_c.To(center), _d.To(center))), _front.To(center));
        return nearest >= radius ? 1 : nearest >= -radius ? 0 : -1;
    }

    /// <summary>Whether a ball is so far away that short lines in it have faded.</summary>
    public bool IsFadedAt(Vector3 center, float radius)
    {
        return IsFlat ? ShortAs > 0 : Vector3.Distance(_eye, center) + radius >= FadedFrom;
    }

    /// <summary>Whether any of a box may be seen.</summary>
    public bool Sees(Vector3 min, Vector3 max)
    {
        var half = (max - min) * 0.5f;
        var center = min + half;
        return _a.Reaches(center, half) && _b.Reaches(center, half) && _c.Reaches(center, half) && _d.Reaches(center, half) && _front.Reaches(center, half);
    }

    /// <summary>Whether lines in a box are so far away and so short that they have faded completely.</summary>
    /// <param name="min">One corner.</param>
    /// <param name="max">The other corner.</param>
    /// <param name="longest">The length of the longest line in it.</param>
    public bool HasFaded(Vector3 min, Vector3 max, float longest)
    {
        if (IsFlat)
        {
            return longest * _pointsPerMetre <= ShortAs;
        }

        var half = (max - min) * 0.5f;
        var center = min + half;
        var away = Vector3.Distance(_eye, center) - half.Length();
        var depth = Vector3.Dot(center - _eye, _forward) - Reach(_forward, half);
        return away >= FadedFrom && depth > 0 && longest * _pointsPerMetre / depth <= ShortAs;
    }

    private static Plane PlaneAt(Vector3 normal, float distance, Vector3 at)
    {
        var length = normal.Length();
        return new Plane(normal / length, distance / length - Vector3.Dot(normal, at) / length);
    }

    private Plane PlaneAt(Vector3 normal, float distance)
    {
        return PlaneAt(normal, distance, _eye);
    }

    private static float Reach(Vector3 normal, Vector3 half)
    {
        return Math.Abs(normal.X) * half.X + Math.Abs(normal.Y) * half.Y + Math.Abs(normal.Z) * half.Z;
    }

    private readonly record struct Plane(Vector3 Normal, float Distance)
    {
        public float To(Vector3 point)
        {
            return Vector3.Dot(Normal, point) + Distance;
        }

        public bool Reaches(Vector3 center, Vector3 half)
        {
            return To(center) >= -Reach(Normal, half);
        }
    }
}
