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

/// <summary>Moves the cameras with the mouse, the touchpad and the keyboard.</summary>
/// <remarks>
///     Flat views: the wheel zooms towards the mouse, the right or middle button drags the picture. 3D view: hold the right
///     button to look around and fly with the keyboard; the middle button, or Alt with the right one, circles around the
///     selection; with Shift the middle button drags the picture.
///     Touchpad: two fingers drag the picture of a flat view and circle around the selection in 3D, there with Shift they
///     drag it too; pinching, or Command with two fingers, zooms towards the pointer; turning two fingers turns the 3D view.
/// </remarks>
public sealed class Navigation
{
    private const float DegreesPerPoint = 0.25f;
    private const float ZoomPerPoint = 0.01f;

    // Less movement than this between press and release, in points, is a click with a shaky hand and not a drag.
    private const float ClickReach = 4;

    private LevelCamera _before;
    private bool _isClick;
    private Vector3 _pivot;
    private Vector2 _way;

    private enum Mode
    {
        None,
        Pan,
        Fly,
        Orbit
    }

    private Mode _mode;

    /// <summary>Follows the fingers on a touchpad.</summary>
    /// <param name="pointer">Where the mouse is in this view.</param>
    public static void Follow(LevelSession session, MapView view, Vector2 pointer, Vector3 pivot, GestureSnapshot fingers, IInputManager keys)
    {
        var camera = view.Camera;
        var slid = fingers.PanDelta;
        var zoom = fingers.MagnificationDelta;
        if (keys.IsCommandHeld())
        {
            zoom += slid.Y * ZoomPerPoint;
        }
        else if (slid != Vector2.Zero)
        {
            camera = view.IsFlat || keys.IsShiftHeld() ? view.Panned(slid) : view.Orbited(pivot, new Vector2(slid.X, -slid.Y) * DegreesPerPoint);
        }

        if (fingers.RotationDelta != 0 && !view.IsFlat)
        {
            camera = At(camera).Orbited(pivot, new Vector2(fingers.RotationDelta * 180 / MathF.PI, 0));
        }

        if (zoom != 0)
        {
            // Opening the fingers and closing them again ends where it began.
            camera = At(camera).ZoomedAt(pointer, MathF.Exp(-Math.Clamp(zoom, -1, 1)));
        }

        if (camera != view.Camera)
        {
            session.Cameras[MapView.NameOf(view.Kind)] = camera;
        }

        MapView At(LevelCamera moved)
        {
            return new MapView(view.Kind, moved, view.Size);
        }
    }

    /// <summary>While flying, the keys steer and choose nothing.</summary>
    public bool IsBusy => _mode != Mode.None;

    /// <summary>Whether the right button was let go in this frame without having moved the camera: a click, which is not for the camera.</summary>
    public bool WasClicked
    {
        get;
        private set;
    }

    public void Update(MapState state, LevelSession session, MapView view, bool isInView, Vector3 pivot, InputFrame input, MapKeys keys,
        bool isTouchpad)
    {
        var raw = input.Raw;
        var camera = view.Camera;
        WasClicked = false;
        if (_mode == Mode.None && isInView)
        {
            var right = input.IsMouseButtonJustPressed(MouseButton.Right);
            var middle = input.IsMouseButtonJustPressed(MouseButton.Middle);
            _mode = !right && !middle ? Mode.None
                : view.IsFlat || (middle && raw.IsShiftHeld()) ? Mode.Pan
                : middle || raw.IsAltHeld() ? Mode.Orbit
                : Mode.Fly;
            _pivot = pivot;
            (_before, _way, _isClick) = (camera, Vector2.Zero, right && !raw.IsMouseButtonHeld(MouseButton.Left));
        }
        else if (!raw.IsMouseButtonHeld(MouseButton.Right) && !raw.IsMouseButtonHeld(MouseButton.Middle))
        {
            WasClicked = _mode != Mode.None && _isClick && (_way + raw.MouseMovementDelta).Length() < ClickReach;
            camera = WasClicked ? _before : camera; // Without what the shaky hand did.
            _mode = Mode.None;
        }

        var moved = raw.MouseMovementDelta;
        _way += moved;
        _isClick &= _way.Length() < ClickReach;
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
                var looked = camera;
                camera = Fly(new MapView(view.Kind, camera, view.Size), state.FlySpeed * (raw.IsShiftHeld() ? 4 : 1), input, keys);
                _isClick &= camera == looked;
                break;
        }

        var wheel = isInView || IsBusy ? input.ScrollDelta.Y : 0;
        _isClick &= wheel == 0 && !raw.IsMouseButtonHeld(MouseButton.Middle);
        if (wheel != 0 && _mode == Mode.Fly)
        {
            state.FlySpeed = Math.Clamp(state.FlySpeed * MathF.Pow(1.2f, wheel), 0.5f, 200);
        }
        else if (wheel != 0 && !isTouchpad)
        {
            // Some mice send many small steps and others few large ones; the power makes both feel the same.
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
