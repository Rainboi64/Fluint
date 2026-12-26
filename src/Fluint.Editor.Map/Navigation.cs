//
// Navigation.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using Fluint.Editor.Map.Scene;
using Fluint.Editor.Map.Tools;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;

namespace Fluint.Editor.Map;

/// <summary>Moves the cameras with the mouse, the touchpad and the keyboard.</summary>
/// <remarks>
///     Flat views: the wheel zooms towards the mouse, the right or middle button drags the picture. 3D view: hold the right
///     button to look around and fly with the keyboard; the middle button, or Alt with the right one, turns the view; with Shift the
///     middle button drags the picture.
///     Touchpad: two fingers drag the picture of a flat view and turn the 3D view, there with Shift they drag it too; pinching, or
///     Command with two fingers, zooms towards the pointer; turning two fingers turns the 3D view.
///     A 3D view turns around the selection, or else around the middle of the view; where the mouse is does not matter. How deep the
///     middle is, is <see cref="LevelCamera.Target" />, which every view remembers.
/// </remarks>
public sealed class Navigation(MapController map)
{
    internal const float DegreesPerPoint = 0.25f;
    private const float ZoomPerPoint = 0.01f;

    // Less movement than this between press and release, in points, is a click with a shaky hand and not a drag.
    private const float ClickReach = 4;

    // How long the mark for the middle of a turn stays after the last movement, in seconds.
    private const double MarkTime = 0.3;

    // A point this near to the middle of the view, in points, is in the middle.
    private const float MiddleReach = 2;

    private readonly ZoomWay _zoom = new(map);
    private (LevelCamera Camera, bool IsUnsure) _before;
    private bool _isClick;
    private Vector2 _way;

    // What the movement that is under way turns around. Looked for once, when it begins.
    private Vector3? _pivot;

    // What was turned around last, for the mark.
    private (string View, Vector3 Point)? _last;
    private double _sinceTurn = double.MaxValue;

    // The camera of a view that has come to somewhere else, by zooming or flying for example. How deep the middle is has to be looked up
    // before it turns around that. Whoever sets another camera, such as a command, says with it how deep the middle is.
    private readonly Dictionary<string, LevelCamera> _unsure = [];

    private enum Mode
    {
        None,
        Pan,
        Fly,
        Orbit
    }

    private Mode _mode;

    /// <summary>Follows the fingers on a touchpad.</summary>
    /// <param name="view">The view that they move.</param>
    /// <param name="pointer">Where the mouse is in this view.</param>
    /// <param name="fingers">What they did.</param>
    /// <param name="keys">For Shift and Command.</param>
    /// <param name="begins">Whether this is something new, and not more of the last movement.</param>
    public void Follow(MapView view, Vector2 pointer, GestureSnapshot fingers, IInputManager keys, bool begins)
    {
        if (begins)
        {
            _pivot = null;
        }

        var camera = view.Camera;
        var slid = fingers.PanDelta;
        var zoom = fingers.MagnificationDelta;
        var turned = new Vector2(fingers.RotationDelta * 180 / MathF.PI, 0);
        var glides = false;
        var isUnsure = IsUnsure(view);
        var isWalking = map.Walk.IsOn(view.Id);
        zoom = map.Walk.IsOnFoot(view.Id) ? 0 : zoom; // The eyes are where the feet are.
        if (isWalking && !keys.IsCommandHeld())
        {
            turned += new Vector2(slid.X, -slid.Y) * DegreesPerPoint;
        }
        else if (keys.IsCommandHeld())
        {
            zoom += map.Walk.IsOnFoot(view.Id) ? 0 : slid.Y * ZoomPerPoint;
            glides = fingers.GlideDelta != Vector2.Zero;
        }
        else if (view.IsFlat || (keys.IsShiftHeld() && map.Followed.PointIn(view.Id) == null))
        {
            camera = slid == Vector2.Zero ? camera : view.Panned(slid);
        }
        else
        {
            turned += new Vector2(slid.X, -slid.Y) * DegreesPerPoint;
        }

        if (turned != Vector2.Zero && !view.IsFlat)
        {
            (camera, isUnsure) = isWalking ? (view.With(camera).Looked(turned), true) : Turn(view.With(camera), turned, isUnsure);
        }

        if (zoom != 0)
        {
            // Opening the fingers and closing them again ends where it began.
            camera = _zoom.Move(view.With(camera), pointer, Math.Clamp(zoom, -1, 1), !glides);
            isUnsure = true;
        }

        Set(view, camera, isUnsure);
    }

    /// <summary>A small mark on what the view turns around, as long as it does.</summary>
    public void Draw(IMapPainter painter)
    {
        if (_sinceTurn > MarkTime || _last is not { } last || last.View != painter.View.Id || !painter.View.TryToScreen(last.Point, out var at))
        {
            return;
        }

        const float outer = 4.5f, inner = 2.5f;
        painter.Fill(at - new Vector2(outer), at + new Vector2(outer), ThemeColor.Backdrop, 0.6f, outer);
        painter.Fill(at - new Vector2(inner), at + new Vector2(inner), ThemeColor.Text, 0.9f, inner);
    }

    // The point stays where it is on the screen, whatever it is, so nothing jumps when the turn begins.
    private (LevelCamera Camera, bool IsUnsure) Turn(MapView view, Vector2 degrees, bool isUnsure)
    {
        var pivot = _pivot ??= PivotIn(view, isUnsure);
        _last = (view.Id, pivot);
        _sinceTurn = 0;

        // After a turn around something beside the middle, something else is in the middle.
        var isMiddle = view.TryToScreen(pivot, out var at) && Vector2.Distance(at, view.Size / 2) < MiddleReach;
        return (view.With(view.Orbited(pivot, degrees)).AimedAt(pivot), !isMiddle);
    }

    private Vector3 PivotIn(MapView view, bool isUnsure)
    {
        if (map.Edit.IsOn && (map.SelectionBounds ?? map.Edit.Block?.Bounds) is { } edited)
        {
            return edited.Center;
        }

        if (map.Followed.PointIn(view.Id) is { } followed)
        {
            return followed;
        }

        // From inside of something, or with its middle behind the camera, one does not look at it as a whole.
        if (map.SelectionBounds is { } selected && !selected.Contains(view.Camera.Position) && view.TryToScreen(selected.Center, out _)
            && ScenePicker.IsPartlyIn(view, selected))
        {
            return selected.Center;
        }

        return isUnsure && ZoomWay.Find(map, view, view.Size / 2) is { } middle ? view.AimedAt(middle).Target : view.Camera.Target;
    }

    private bool IsUnsure(MapView view)
    {
        return _unsure.TryGetValue(view.Id, out var camera) && camera == view.Camera;
    }

    private void Set(MapView view, LevelCamera camera, bool isUnsure)
    {
        if (camera != view.Camera)
        {
            map.Session.Cameras[view.Id] = camera;
        }

        if (isUnsure)
        {
            _unsure[view.Id] = camera;
        }
        else
        {
            _unsure.Remove(view.Id);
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

    public void Update(MapView view, bool isInView, InputFrame input, bool isTouchpad)
    {
        var (state, raw) = (map.State, input.Raw);
        _sinceTurn += input.Time;
        _zoom.Pass(input.Time);
        var camera = view.Camera;
        var isUnsure = IsUnsure(view) || map.Walk.IsOn(view.Id);
        WasClicked = false;
        if (_mode == Mode.None && isInView)
        {
            var right = input.IsMouseButtonJustPressed(MouseButton.Right);
            var middle = input.IsMouseButtonJustPressed(MouseButton.Middle) && !map.Walk.IsOnFoot(view.Id);
            _mode = !right && !middle ? Mode.None
                : view.IsFlat ? Mode.Pan
                : map.Followed.PointIn(view.Id) != null ? Mode.Orbit
                : middle && raw.IsShiftHeld() ? Mode.Pan
                : middle || raw.IsAltHeld() ? Mode.Orbit
                : Mode.Fly;
            _pivot = _mode == Mode.None ? _pivot : null;
            (_before, _way, _isClick) = ((camera, isUnsure), Vector2.Zero, right && !raw.IsMouseButtonHeld(MouseButton.Left));
        }
        else if (!raw.IsMouseButtonHeld(MouseButton.Right) && !raw.IsMouseButtonHeld(MouseButton.Middle))
        {
            WasClicked = _mode != Mode.None && _isClick && (_way + raw.MouseMovementDelta).Length() < ClickReach;
            (camera, isUnsure) = WasClicked ? _before : (camera, isUnsure); // Without what the shaky hand did.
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
                (camera, isUnsure) = turned == Vector2.Zero ? (camera, isUnsure) : Turn(view, turned, isUnsure);
                _sinceTurn = _pivot == null ? _sinceTurn : 0;
                break;
            case Mode.Fly when map.Walk.IsOn(view.Id):
                camera = raw.HeldAt == null ? view.Looked(turned) : camera; // Held, the pointer looks around by itself.
                break;
            case Mode.Fly:
                camera = view.Looked(turned);
                var looked = camera;
                camera = Fly(view.With(camera), state.FlySpeed * (raw.IsShiftHeld() ? 4 : 1), input, map.Keys);
                _isClick &= camera == looked;
                isUnsure |= camera != view.Camera;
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
            camera = _zoom.Move(view.With(camera), input.Pointer, Math.Clamp(wheel, -5, 5) * ZoomWay.Notch);
            isUnsure = true;
        }

        Set(view, camera, isUnsure);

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
