//
// Camera.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System;
using Fluint.Layer.Graphics;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Mathematics;

namespace Fluint.Graphics.Base;

public class Camera : ICamera
{
    private const float PiOver2 = MathF.PI / 2.0f;
    private float _fov = PiOver2;

    private float _pitch;
    private float _yaw = -PiOver2;

    public float Zoom
    {
        get;
        set;
    }

    public Vector3 Position
    {
        get;
        set;
    } = new Vector3(0f, 3f, 5f);

    public Viewport Viewport
    {
        get;
        set;
    }

    public Vector3 Front
    {
        get;
        private set;
    } = -Vector3.UnitZ;

    public Vector3 Up
    {
        get;
        private set;
    } = Vector3.UnitY;

    public Vector3 Right
    {
        get;
        private set;
    } = Vector3.UnitX;

    public float Pitch
    {
        get => MathUtil.RadiansToDegrees(_pitch);
        set
        {
            _pitch = MathUtil.DegreesToRadians(value);
            UpdateVectors();
        }
    }

    public float Yaw
    {
        get => MathUtil.RadiansToDegrees(_yaw);
        set
        {
            _yaw = MathUtil.DegreesToRadians(value);
            UpdateVectors();
        }
    }

    public float Fov
    {
        get => MathUtil.RadiansToDegrees(_fov);
        set
        {
            var angle = MathUtil.Clamp(value, 1f, 120f);
            _fov = MathUtil.DegreesToRadians(angle);
        }
    }

    public ProjectionMode ProjectionMode
    {
        get;
        set;
    }

    public Matrix GetViewMatrix()
    {
        return Matrix.LookAtRH(Position, Position + Front, Up);
    }

    public Matrix GetProjectionMatrix()
    {
        Zoom = Math.Max(Zoom, 0.001f);
        if (ProjectionMode != ProjectionMode.Orthogonal)
        {
            var mat = Matrix.PerspectiveFovRH(_fov, Viewport.AspectRatio, Viewport.MinDepth, Viewport.MaxDepth);
            return mat;
        }

        var x = Viewport.Width / 2.0f * Zoom;
        var y = Viewport.Height / 2.0f * Zoom;

        return Matrix.OrthoOffCenterRH(-x, x, -y, y, Viewport.MinDepth, Viewport.MaxDepth);
    }

    public void UpdateVectors()
    {
        var x = (float)Math.Cos(_pitch) * (float)Math.Cos(_yaw);
        var y = (float)Math.Sin(_pitch);
        var z = (float)Math.Cos(_pitch) * (float)Math.Sin(_yaw);

        Front = new Vector3(x, y, z);

        // flip world-up past the poles so Right stays consistent during full orbits
        var worldUp = (float)Math.Cos(_pitch) >= 0f ? Vector3.UnitY : -Vector3.UnitY;
        Right = Vector3.Normalize(Vector3.Cross(Front, worldUp));
        Up = Vector3.Normalize(Vector3.Cross(Right, Front));
    }

    public override string ToString()
    {
        return $"Projection: ${ProjectionMode} Position: {Position} Front: {Front} Up: {Up} Right: {Right} Zoom: {Zoom} Fov: {Fov} Yaw: {Yaw} Pitch: {Pitch} Viewport: {Viewport}";
    }
}