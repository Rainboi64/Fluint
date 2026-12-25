using System.Collections.Generic;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;

namespace Fluint.Implementation.Geometry.Tests.Support;

/// <summary>
///     An input manager driven by a script instead of a window. A test presses and releases buttons, then
///     calls <see cref="NextFrame" /> to move time forward by one frame; "last frame" becomes what was down
///     when it was called. Edges come from <see cref="ButtonState" />, the same code the real manager uses.
/// </summary>
public sealed class ScriptedInput : IInputManager
{
    private readonly HashSet<Key> _keys = [];
    private readonly HashSet<Key> _previousKeys = [];
    private readonly HashSet<MouseButton> _buttons = [];
    private readonly HashSet<MouseButton> _previousButtons = [];

    public Vector2 MouseScroll => Vector2.Zero;

    public Vector2 MouseScrollDelta
    {
        get;
        set;
    }

    // Where the hand is. Held, the pointer is somewhere else.
    private Vector2 _hand;

    public Vector2 MouseLocation
    {
        get => HeldAt ?? _hand;
        set => _hand = value;
    }

    public Vector2? HeldAt
    {
        get;
        set
        {
            if (value == null && field is { } last)
            {
                _hand = LastMouseLocation = last;
            }

            field = value;
        }
    }

    /// <summary>Moves the mouse by some points, wherever it is.</summary>
    public void Move(Vector2 by)
    {
        _hand += by;
    }

    public Vector2 LastMouseLocation
    {
        get;
        private set;
    }

    public Vector2 MouseMovementDelta => _hand - LastMouseLocation;

    public void Load(IWindowProvider bindingContext)
    {
    }

    public bool IsKeyHeld(Key key) => StateOf(key).Held;
    public bool IsKeyJustPressed(Key key) => StateOf(key).JustPressed;
    public bool IsKeyJustReleased(Key key) => StateOf(key).JustReleased;

    public bool IsMouseButtonHeld(MouseButton button) => StateOf(button).Held;
    public bool IsMouseButtonJustPressed(MouseButton button) => StateOf(button).JustPressed;
    public bool IsMouseButtonJustReleased(MouseButton button) => StateOf(button).JustReleased;

    public ScriptedInput Press(params Key[] keys)
    {
        foreach (var key in keys) _keys.Add(key);
        return this;
    }

    public ScriptedInput Release(params Key[] keys)
    {
        foreach (var key in keys) _keys.Remove(key);
        return this;
    }

    public ScriptedInput Press(MouseButton button)
    {
        _buttons.Add(button);
        return this;
    }

    public ScriptedInput Release(MouseButton button)
    {
        _buttons.Remove(button);
        return this;
    }

    /// <summary>Ends the current frame: what is down now is what "was down" on the next one.</summary>
    public void NextFrame()
    {
        _previousKeys.Clear();
        _previousKeys.UnionWith(_keys);
        _previousButtons.Clear();
        _previousButtons.UnionWith(_buttons);
        LastMouseLocation = _hand;
    }

    private ButtonState StateOf(Key key) => new(_keys.Contains(key), _previousKeys.Contains(key));
    private ButtonState StateOf(MouseButton button) => new(_buttons.Contains(button), _previousButtons.Contains(button));
}
