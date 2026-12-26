//
// VisitInput.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.Linq;
using Fluint.Editor.Map.Tools;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map;

/// <summary>
///     Mouse and keyboard for somebody who only looks. The left button works where there is something to take; elsewhere it turns the view, because there is nothing to
///     select. Keys that would change the level are not heard.
/// </summary>
internal sealed class VisitInput(MapController map) : IInputManager
{
    private readonly HashSet<Key> _always = KeysOf(map.Keys, MapKeys.Walk, MapKeys.Frame, MapKeys.Cancel);

    private readonly HashSet<Key> _moving =
        KeysOf(map.Keys, MapKeys.FlyForward, MapKeys.FlyBack, MapKeys.FlyLeft, MapKeys.FlyRight, MapKeys.FlyUp, MapKeys.FlyDown, MapKeys.WalkUp, MapKeys.WalkDown);

    private IInputManager _raw = null!;

    // What the left button is, from when it goes down until it is up.
    private MouseButton _left = MouseButton.Left;

    public Vector2 MouseScroll => _raw.MouseScroll;

    public Vector2 MouseScrollDelta => _raw.MouseScrollDelta;

    public Vector2 MouseLocation
    {
        get => _raw.MouseLocation;
        set => _raw.MouseLocation = value;
    }

    public Vector2 LastMouseLocation => _raw.LastMouseLocation;

    public Vector2 MouseMovementDelta => _raw.MouseMovementDelta;

    public Vector2? HeldAt
    {
        get => _raw.HeldAt;
        set => _raw.HeldAt = value;
    }

    // On a touchpad two fingers turn the view, and move it with Shift. On a screen one finger turns it, so two move it.
    private bool _moves;
    private bool _wasTouch;

    /// <summary>Call it at the beginning of every frame.</summary>
    /// <param name="raw">What the hands really do.</param>
    /// <param name="isTouch">The pointer is a finger on the screen.</param>
    /// <param name="slides">Two fingers slide.</param>
    public void Follow(IInputManager raw, bool isTouch = false, bool slides = false)
    {
        _raw = raw;
        if (isTouch || _wasTouch)
        {
            map.State.IsOnTouchpad = isTouch; // Nothing can hold a finger. Whoever goes on with the mouse has that in the hand.
        }

        _wasTouch = isTouch;
        _moves = isTouch && slides && !map.Walk.IsOn(map.State.ActiveView);
        if (raw.IsMouseButtonJustPressed(MouseButton.Left))
        {
            _left = CanTake(raw.MouseLocation) ? MouseButton.Left
                : map.Walk.IsOn(map.State.ActiveView) ? MouseButton.Right : MouseButton.Middle;
        }
    }

    /// <summary>Whether something is there that a hand could take now.</summary>
    public bool CanTake(Vector2 point)
    {
        return map.Document.Motion.State == MotionState.Playing && map.PickMover(point) != null;
    }

    public void Load(IWindowProvider bindingContext)
    {
    }

    public bool IsKeyHeld(Key key)
    {
        return (_moves && key == Key.LeftShift) || (Counts(key) && _raw.IsKeyHeld(key));
    }

    public bool IsKeyJustPressed(Key key)
    {
        return Counts(key) && _raw.IsKeyJustPressed(key);
    }

    public bool IsKeyJustReleased(Key key)
    {
        return Counts(key) && _raw.IsKeyJustReleased(key);
    }

    public bool IsMouseButtonHeld(MouseButton button)
    {
        return (button != MouseButton.Left && _raw.IsMouseButtonHeld(button)) || (button == _left && _raw.IsMouseButtonHeld(MouseButton.Left));
    }

    public bool IsMouseButtonJustPressed(MouseButton button)
    {
        return (button != MouseButton.Left && _raw.IsMouseButtonJustPressed(button)) || (button == _left && _raw.IsMouseButtonJustPressed(MouseButton.Left));
    }

    public bool IsMouseButtonJustReleased(MouseButton button)
    {
        return (button != MouseButton.Left && _raw.IsMouseButtonJustReleased(button)) || (button == _left && _raw.IsMouseButtonJustReleased(MouseButton.Left));
    }

    private bool Counts(Key key)
    {
        // Those that somebody drives with are not for the view.
        return Chord.IsModifier(key) || map.Keys.IsDriving || (!_raw.IsCommandHeld()
                                         && (_always.Contains(key) || (_moving.Contains(key) && (map.Walk.IsOn(map.State.ActiveView) || _raw.IsMouseButtonHeld(MouseButton.Right)))));
    }

    private static HashSet<Key> KeysOf(MapKeys keys, params string[] actions)
    {
        return [.. actions.SelectMany(keys.CombinationsOf).SelectMany(keys => keys).Where(key => !Chord.IsModifier(key))];
    }
}
