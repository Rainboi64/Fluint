//
// Camera.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Levels.Rendering;

/// <summary>A point in the picture. Of two things at the same place the one with the larger nearness is in front.</summary>
internal readonly record struct ScreenPoint(double X, double Y, double Nearness);

/// <summary>
///     Turns world coordinates into pixels. "View" coordinates are in between: x to the right, y up and z the
///     distance in front of the camera, still in metres.
/// </summary>
internal sealed class Camera
{
    private readonly Double3 _right;
    private readonly Double3 _up;
    private readonly Double3 _forward;
    private readonly Double3 _origin;
    private readonly double _centerX;
    private readonly double _centerY;

    private Camera(Double3 origin, Double3 right, Double3 up, Double3 forward, double scale, double centerX,
        double centerY, bool perspective)
    {
        (_origin, _right, _up, _forward) = (origin, right, up, forward);
        (Scale, _centerX, _centerY, IsPerspective) = (scale, centerX, centerY, perspective);
    }

    /// <summary>Things closer than this are cut off in a perspective view.</summary>
    public const double Near = 0.05;

    public bool IsPerspective { get; }

    /// <summary>Pixels per metre; in a perspective view, at a distance of 1 m.</summary>
    public double Scale { get; }

    public Double3 Position => _origin;

    /// <summary>Without perspective: things far away are as large as near ones, so coordinates can be read off.</summary>
    public static Camera Orthographic(LevelView view, Double3 center, double scale, double centerX, double centerY)
    {
        var (right, up, forward) = Axes(view);
        return new Camera(center, right, up, forward, scale, centerX, centerY, false);
    }

    public static Camera Perspective(Double3 position, Double3 target, double fieldOfView, int width, int height)
    {
        var forward = (target - position).Normalized();
        var right = Double3.Cross(forward, new Double3(0, 1, 0));

        // Looking straight up or down there is no "up" in the picture; use north.
        right = (right.Length < 1e-6 ? new Double3(1, 0, 0) : right).Normalized();
        var scale = height / 2.0 / Math.Tan(fieldOfView * Math.PI / 360);
        return new Camera(position, right, Double3.Cross(right, forward), forward, scale, width / 2.0, height / 2.0, true);
    }

    /// <summary>The directions of an orthographic view: right, up and away from the viewer.</summary>
    public static (Double3 Right, Double3 Up, Double3 Forward) Axes(LevelView view)
    {
        return view switch
        {
            LevelView.Top => (new Double3(1, 0, 0), new Double3(0, 0, -1), new Double3(0, -1, 0)),
            LevelView.Front => (new Double3(1, 0, 0), new Double3(0, 1, 0), new Double3(0, 0, -1)),
            _ => (new Double3(0, 0, 1), new Double3(0, 1, 0), new Double3(1, 0, 0))
        };
    }

    public Double3 ToView(Double3 world)
    {
        var offset = world - _origin;
        return new Double3(Double3.Dot(offset, _right), Double3.Dot(offset, _up), Double3.Dot(offset, _forward));
    }

    /// <summary>A step to the right and up in the picture as a step in the world.</summary>
    public Double3 ToWorldDirection(double right, double up)
    {
        return _right * right + _up * up;
    }

    public ScreenPoint ToScreen(Double3 view)
    {
        // 1/z and not z, because it changes evenly from pixel to pixel along a flat surface.
        var scale = IsPerspective ? Scale / view.Z : Scale;
        return new ScreenPoint(_centerX + view.X * scale, _centerY - view.Y * scale, IsPerspective ? 1 / view.Z : -view.Z);
    }

    public bool Faces(Double3 point, Double3 normal)
    {
        return Double3.Dot(normal, IsPerspective ? point - _origin : _forward) < -1e-9;
    }
}
