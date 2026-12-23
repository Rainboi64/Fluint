//
// Navigation.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Editor.Map.Tools;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map;

/// <summary>Moves the cameras with the mouse and keyboard.</summary>
/// <remarks>
///     Flat views: the wheel zooms towards the mouse, the right or middle button drags the picture. 3D view: hold the right
///     button to look around and fly with the keyboard; the middle button, or Alt with the right one, circles around the
///     selection; with Shift the middle button drags the picture.
/// </remarks>
public sealed class Navigation
{
    private const float DegreesPerPoint = 0.25f;

    private Vector3 _pivot;

    private enum Mode
    {
        None,
        Pan,
        Fly,
        Orbit
    }

    private Mode _mode;

    /// <summary>While flying, the keys steer and choose nothing.</summary>
    public bool IsBusy => _mode != Mode.None;

    public void Update(MapState state, LevelSession session, MapView view, bool isInView, Vector3 pivot, InputFrame input, MapKeys keys)
    {
        var raw = input.Raw;
        if (_mode == Mode.None && isInView)
        {
            var right = input.IsMouseButtonJustPressed(MouseButton.Right);
            var middle = input.IsMouseButtonJustPressed(MouseButton.Middle);
            _mode = !right && !middle ? Mode.None
                : view.IsFlat || (middle && raw.IsShiftHeld()) ? Mode.Pan
                : middle || raw.IsAltHeld() ? Mode.Orbit
                : Mode.Fly;
            _pivot = pivot;
        }
        else if (!raw.IsMouseButtonHeld(MouseButton.Right) && !raw.IsMouseButtonHeld(MouseButton.Middle))
        {
            _mode = Mode.None;
        }

        var camera = view.Camera;
        var moved = raw.MouseMovementDelta;
        var turned = new Vector2(moved.X, -moved.Y) * DegreesPerPoint;
        switch (_mode)
        {
            case Mode.Pan:
                camera = view.Panned(moved);
                break;
            case Mode.Orbit:
                camera = view.Orbited(_pivot, turned);
                break;
            case Mode.Fly:
                camera = view.Looked(turned);
                camera = Fly(new MapView(view.Kind, camera, view.Size), state.FlySpeed * (raw.IsShiftHeld() ? 4 : 1), input, keys);
                break;
        }

        var wheel = isInView || IsBusy ? input.ScrollDelta.Y : 0;
        if (wheel != 0 && _mode == Mode.Fly)
        {
            state.FlySpeed = Math.Clamp(state.FlySpeed * MathF.Pow(1.2f, wheel), 0.5f, 200);
        }
        else if (wheel != 0)
        {
            // A trackpad sends many small steps and a wheel few large ones; the power makes both feel the same.
            camera = new MapView(view.Kind, camera, view.Size).ZoomedAt(input.Pointer, MathF.Pow(0.88f, Math.Clamp(wheel, -5, 5)));
        }

        if (camera != view.Camera)
        {
            session.Cameras[MapView.NameOf(view.Kind)] = camera;
        }

        if (IsBusy)
        {
            input.ConsumeAll();
        }
    }

    private static LevelCamera Fly(MapView view, float speed, InputFrame input, MapKeys keys)
    {
        var direction = view.Forward * (Held(MapKeys.FlyForward) - Held(MapKeys.FlyBack))
                        + view.Right * (Held(MapKeys.FlyRight) - Held(MapKeys.FlyLeft))
                        + new Vector3(0, Held(MapKeys.FlyUp) - Held(MapKeys.FlyDown), 0);

        // After a hiccup of the program the camera must not jump through three walls.
        var time = Math.Min((float)input.Time, 0.1f);
        return direction == Vector3.Zero ? view.Camera : view.Moved(Vector3.Normalize(direction) * (speed * time));

        float Held(string action)
        {
            return keys.IsHeld(input.Raw, action) ? 1 : 0;
        }
    }
}
