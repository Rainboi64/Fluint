//
// PageInput.cs
//
// Copyright (C) 2026 Yaman Alhalabi

#nullable enable

using Fluint.Layer.Graphics.API;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;

namespace Fluint.Windowing.Browser;

/// <summary>Mouse, keyboard and one finger of a page.</summary>
public sealed class PageInput : IInputManager
{
    private PageEvents _events = new();
    private IWindowProvider? _window;

    /// <summary>Whether the pointer was last a finger on the screen.</summary>
    public bool IsTouch => _events.IsTouch;

    public Vector2 MouseScroll
    {
        get;
        private set;
    }

    public Vector2 MouseScrollDelta => _events.Wheel;

    public Vector2 MouseLocation
    {
        get => HeldAt ?? _events.Pointer;
        set
        {
            // A page cannot move the pointer.
        }
    }

    public Vector2 LastMouseLocation => _events.LastPointer;

    public Vector2 MouseMovementDelta => _events.Moved;

    public Vector2? HeldAt
    {
        get;
        set
        {
            var wasHeld = field.HasValue;
            field = value;
            if (value.HasValue != wasHeld && _window != null)
            {
                _window.IsPointerHeld = value.HasValue;
            }
        }
    }

    public void Load(IWindowProvider bindingContext)
    {
        (_window, _events) = (bindingContext, ((BrowserWindowProvider)bindingContext).Events);
    }

    public bool IsKeyHeld(Key key)
    {
        return _events.StateOf(key).Held;
    }

    public bool IsKeyJustPressed(Key key)
    {
        return _events.StateOf(key).JustPressed;
    }

    public bool IsKeyJustReleased(Key key)
    {
        return _events.StateOf(key).JustReleased;
    }

    public bool IsMouseButtonHeld(MouseButton button)
    {
        return _events.StateOf(button).Held;
    }

    public bool IsMouseButtonJustPressed(MouseButton button)
    {
        return _events.StateOf(button).JustPressed;
    }

    public bool IsMouseButtonJustReleased(MouseButton button)
    {
        return _events.StateOf(button).JustReleased;
    }
}

/// <summary>Two fingers, on a touchpad or on the screen.</summary>
public sealed class PageGestures : IGestureManager
{
    private PageEvents _events = new();

    public GestureSnapshot Snapshot => _events.Fingers;

    public void Load(IWindowProvider provider)
    {
        _events = ((BrowserWindowProvider)provider).Events;
    }

    // The window has done it already, for the mouse as well.
    public void Update()
    {
    }
}
