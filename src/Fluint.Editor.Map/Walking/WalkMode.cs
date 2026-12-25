//
// WalkMode.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using Fluint.Editor.Map.Tools;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Walking;

/// <summary>Going through a 3D view without holding a button: first in the air, where nothing stops one, and on foot after pressing Space twice.</summary>
/// <remarks>
///     <para>
///         With a mouse the pointer is held in the middle of the view, and moving it looks around; what a tool does then happens in the middle.
///         While a button is down or something follows the mouse, it is the pointer that moves. With a touchpad two fingers look around and the pointer is free.
///     </para>
///     <para>
///         Which views are walked through is in <see cref="MapState.Walks" />, so it is still so when this module is replaced. The feet are found again
///         from where the camera is. It changes nothing in the level.
///     </para>
/// </remarks>
public sealed class WalkMode(MapController map, ILocalizationManager? texts)
{
    /// <summary>Two presses of a key within this many seconds mean something else than one.</summary>
    public const double Twice = 0.35;

    // Pressing forward twice makes one this much faster.
    private const float Running = 2;

    // How long it takes to stop in the air, in seconds: the way that is left is short and does not look like a jerk.
    private const float Glide = 0.05f;

    // After a hiccup of the program nobody must be somewhere else.
    private const float LongestFrame = 0.1f;

    private readonly WalkBody _body = new(map.Scene);
    private IInputManager? _holds;
    private bool _isAiming, _isRunning, _isNew;
    private Tap _up, _forward;
    private Vector3 _speed;

    // Whose feet the body has. Somebody else may have moved the camera, or another level is shown.
    private (LevelSession Session, string View, Vector3 Eyes)? _stands;

    // The last press of a key, to tell whether the next one is the second.
    private struct Tap
    {
        private double _since;
        private bool _wasHeld, _isFirst;

        // Whether it was pressed now, and whether that is the second time.
        public (bool IsPressed, bool IsTwice) Follow(bool isHeld, double time)
        {
            _since += time;
            var isPressed = isHeld && !_wasHeld;
            var isTwice = isPressed && _isFirst && _since <= Twice;
            _wasHeld = isHeld;
            if (isPressed)
            {
                (_since, _isFirst) = (0, !isTwice);
            }

            return (isPressed, isTwice);
        }
    }

    /// <summary>Whether somebody walks through a view.</summary>
    public bool IsOn(string view)
    {
        return map.State.Walks.ContainsKey(view) && map.State.DirectionOf(view) == LevelView.Perspective;
    }

    /// <summary>Whether they do and are on foot.</summary>
    public bool IsOnFoot(string view)
    {
        return IsOn(view) && map.State.Walks[view] == MapWalk.OnFoot;
    }

    // The view that is meant from a menu or with a key: where the mouse was last, or else the last 3D view.
    private string? Wanted => map.State.DirectionOf(map.State.ActiveView) == LevelView.Perspective ? map.State.ActiveView : map.State.FindView(LevelViews.NameOf(LevelView.Perspective));

    /// <summary>Whether the view that <see cref="Toggle" /> is about is walked through.</summary>
    public bool IsOnNow => Wanted is { } view && IsOn(view);

    /// <summary>The same, on foot.</summary>
    public bool IsOnFootNow => Wanted is { } view && IsOnFoot(view);

    /// <summary>In or out. Whoever comes in flies.</summary>
    public void Toggle()
    {
        if (Wanted is not { } view)
        {
            map.Say(Text("no_view", "Only a 3D view can be walked through, and none is open."));
        }
        else if (!map.State.Walks.Remove(view))
        {
            map.State.Walks[view] = MapWalk.Flying;
        }
    }

    /// <summary>Lands, or takes off again.</summary>
    public void ToggleFeet()
    {
        if (Wanted is { } view)
        {
            map.State.Walks[view] = IsOnFoot(view) ? MapWalk.Flying : MapWalk.OnFoot;
        }
    }

    /// <summary>Out of the view that was used last. The camera stays where it is.</summary>
    public void Leave()
    {
        map.State.Walks.Remove(map.State.ActiveView);
    }

    /// <summary>What can be done, for the line at the bottom. Null when nobody walks in the view that was used last.</summary>
    public string? Hint
    {
        get
        {
            var (view, keys) = (map.State.ActiveView, map.Keys);
            if (!IsOn(view))
            {
                return null;
            }

            var moves = string.Join(" ", keys.NameOf(MapKeys.FlyForward), keys.NameOf(MapKeys.FlyLeft), keys.NameOf(MapKeys.FlyBack), keys.NameOf(MapKeys.FlyRight));
            return IsOnFoot(view)
                ? Text("hint.foot", "{0}: walk   {1}: jump, twice: fly   {2} twice: run   Scroll: speed   {3} or {4}: leave",
                    moves, keys.NameOf(MapKeys.WalkUp), keys.NameOf(MapKeys.FlyForward), keys.NameOf(MapKeys.Cancel), keys.NameOf(MapKeys.Walk))
                : Text("hint.air", "{0}: fly   {1}: up   {2}: down   {1} twice: on foot   {3} twice: faster   Scroll: speed   {4} or {5}: leave",
                    moves, keys.NameOf(MapKeys.WalkUp), keys.NameOf(MapKeys.WalkDown), keys.NameOf(MapKeys.FlyForward), keys.NameOf(MapKeys.Cancel), keys.NameOf(MapKeys.Walk));
        }
    }

    /// <summary>First in every frame: takes the pointer, moves it, or lets it go.</summary>
    /// <param name="input">Mouse and keyboard.</param>
    /// <param name="over">The view under the pointer, or null when something else has the mouse or the keyboard.</param>
    /// <param name="time">Seconds since the last frame.</param>
    internal void Hold(IInputManager input, string? over, double time)
    {
        map.Keys.IsWalking = IsOn(map.State.ActiveView);
        // What began with the pointer in a view also ends there.
        var isWanted = over != null && IsOn(over) && !map.State.IsOnTouchpad && map.State.Panes.TryGetValue(over, out var pane) && pane.Contains(input.MouseLocation);
        if (!isWanted)
        {
            LetGo();
            return;
        }

        var place = map.State.Panes[over!];
        var middle = place.Position + place.Size / 2;
        _isNew = input.HeldAt == null;
        _holds = input;
        _isAiming = map.Transform.IsRunning || input.IsMouseButtonHeld(MouseButton.Left) || input.IsMouseButtonJustReleased(MouseButton.Left);
        input.HeldAt = !_isAiming || input.HeldAt is not { } at ? middle
            : Vector2.Max(place.Position, Vector2.Min(at + input.MouseMovementDelta, place.Position + place.Size - Vector2.One));
    }

    /// <summary>Whether a mouse or a touchpad is used. Whatever moved a view last is what the person has under their hand.</summary>
    internal void Notice(IInputManager input, GestureSnapshot fingers)
    {
        if (fingers.IsTouchpadScroll || fingers.MagnificationDelta != 0 || fingers.RotationDelta != 0)
        {
            map.State.IsOnTouchpad = true;
        }
        else if (fingers.WheelNotches != 0 || input.MouseScrollDelta != Vector2.Zero || input.IsMouseButtonHeld(MouseButton.Middle))
        {
            map.State.IsOnTouchpad = false;
        }
    }

    /// <summary>Moves and turns the camera of the view that was used last. Not called while a tool drags something.</summary>
    internal void Update(MapView view, InputFrame input)
    {
        if (!IsOn(view.Id))
        {
            (_stands, _speed, _isRunning) = (null, Vector3.Zero, false);
            return;
        }

        var (state, raw) = (map.State, input.Raw);
        var time = Math.Min((float)input.Time, LongestFrame);
        var camera = view.Camera;
        if (raw.HeldAt != null && !_isNew && !_isAiming && !raw.IsMouseButtonHeld(MouseButton.Middle) && raw.MouseMovementDelta is var moved && moved != Vector2.Zero)
        {
            camera = view.Looked(new Vector2(moved.X, -moved.Y) * Navigation.DegreesPerPoint);
            view = view.With(camera);
        }

        // Whatever has a number typed or follows the mouse keeps Shift for itself.
        var (hasKeys, isWorking) = (input.KeyboardAvailable && !raw.IsCommandHeld() && !raw.IsAltHeld(), map.Transform.IsRunning || raw.IsMouseButtonHeld(MouseButton.Left));
        var (jumps, isTwice) = _up.Follow(hasKeys && map.Keys.IsHeld(raw, MapKeys.WalkUp), input.Time);
        if (isTwice)
        {
            state.Walks[view.Id] = IsOnFoot(view.Id) ? MapWalk.Flying : MapWalk.OnFoot;
            jumps = false;
        }

        var isForward = Held(MapKeys.FlyForward) > 0;
        _isRunning = isForward && (_isRunning || _forward.Follow(true, input.Time).IsTwice);
        if (!isForward)
        {
            _forward.Follow(false, input.Time);
        }

        ChangeSpeed(input);
        var ahead = Vector3.Normalize(new Vector3(view.Forward.X, 0, view.Forward.Z));
        var way = ahead * (Held(MapKeys.FlyForward) - Held(MapKeys.FlyBack)) + view.Right * (Held(MapKeys.FlyRight) - Held(MapKeys.FlyLeft));
        way = way == Vector3.Zero ? way : Vector3.Normalize(way);
        var factor = _isRunning ? Running : 1;
        camera = IsOnFoot(view.Id) ? Walk(view, way * (state.WalkSpeed * factor), jumps, time)
            : Fly(view, (way + new Vector3(0, Held(MapKeys.WalkUp) - (isWorking ? 0 : Held(MapKeys.WalkDown)), 0)) * (state.FlySpeed * factor), time);
        if (camera != map.Session.Cameras.GetValueOrDefault(view.Id))
        {
            map.Session.Cameras[view.Id] = camera;
        }

        return;

        float Held(string action)
        {
            return hasKeys && map.Keys.IsHeld(raw, action) ? 1 : 0;
        }
    }

    // Exactly the way that this speed gives, however long the frame is.
    private LevelCamera Fly(MapView view, Vector3 wish, float time)
    {
        _stands = null;
        var fades = MathF.Exp(-time / Glide);
        var way = wish * time + (_speed - wish) * (Glide * (1 - fades));
        _speed = wish + (_speed - wish) * fades;
        if (wish == Vector3.Zero && _speed.Length() < 0.01f)
        {
            _speed = Vector3.Zero;
        }

        return way == Vector3.Zero ? view.Camera : view.Moved(way);
    }

    private LevelCamera Walk(MapView view, Vector3 wish, bool jumps, float time)
    {
        var eyes = view.Camera.Position;
        _speed = Vector3.Zero;
        if (_stands is not { } stands || stands.Session != map.Session || stands.View != view.Id || stands.Eyes != eyes)
        {
            if (!_body.TryStand(eyes, map.State.Walker))
            {
                return Stay(Text("no_floor", "There is no free floor near here, so you are still flying."));
            }
        }
        else if (!_body.Update(time, wish, jumps, map.State.Walker))
        {
            return Stay(Text("no_ground", "There is nothing to fall on here, so you are flying."));
        }

        var now = _body.Eyes;
        _stands = (map.Session, view.Id, now);
        return now == eyes ? view.Camera : view.Camera with { Position = now, Target = view.Camera.Target + (now - eyes) };

        LevelCamera Stay(string why)
        {
            map.State.Walks[view.Id] = MapWalk.Flying;
            _stands = null;
            map.Say(why);
            return view.Camera;
        }
    }

    // When a tool wants to scroll, there is nothing left of it here. With Command it zooms as always.
    private void ChangeSpeed(InputFrame input)
    {
        var (state, wheel) = (map.State, input.ScrollDelta.Y);
        if (wheel == 0 || state.IsOnTouchpad || input.Raw.IsCommandHeld())
        {
            return;
        }

        var factor = MathF.Pow(1.2f, Math.Clamp(wheel, -5, 5));
        if (IsOnFoot(state.ActiveView))
        {
            state.WalkSpeed = Math.Clamp(state.WalkSpeed * factor, 0.5f, 20);
        }
        else
        {
            state.FlySpeed = Math.Clamp(state.FlySpeed * factor, 0.5f, 200);
        }

        map.Say(Text("speed", "{0} m/s", MathF.Round(IsOnFoot(state.ActiveView) ? state.WalkSpeed : state.FlySpeed, 1)));
        input.ConsumeScroll();
    }

    /// <summary>The cross in the middle, and that one walks here.</summary>
    internal void Draw(IMapPainter painter)
    {
        if (map.State.Walks.Count == 0)
        {
            return;
        }

        var id = painter.View.Id;
        if (!IsOn(id))
        {
            return;
        }

        var (name, leaves) = (IsOnFoot(id) ? Text("sign.foot", "On foot") : Text("sign.air", "Flying"), Text("sign.leave", "{0} leaves", map.Keys.NameOf(MapKeys.Cancel)));
        painter.Label(new Vector2(painter.View.Size.X / 2, map.Edit.IsOn || map.Inside.Current != null ? 46 : 20), $"{name}   {leaves}", ThemeColor.Accent);
        if (_holds?.HeldAt is not { } held || map.State.ActiveView != id || !map.State.Panes.TryGetValue(id, out var pane))
        {
            return;
        }

        var at = held - pane.Position;
        const float arm = 7;
        foreach (var (color, width) in ((ThemeColor, float)[])[(ThemeColor.Backdrop, 3.5f), (ThemeColor.Text, 1.5f)])
        {
            painter.Line(at - new Vector2(arm, 0), at + new Vector2(arm, 0), color, width);
            painter.Line(at - new Vector2(0, arm), at + new Vector2(0, arm), color, width);
        }
    }

    /// <summary>The editor goes away, or something else needs the pointer.</summary>
    internal void Close()
    {
        LetGo();
        map.Keys.IsWalking = false;
    }

    private void LetGo()
    {
        if (_holds != null)
        {
            (_holds.HeldAt, _holds) = (null, null);
        }
    }

    private string Text(string name, string english, params ReadOnlySpan<object> values)
    {
        return texts.Text($"walk.{name}", english, values);
    }
}
