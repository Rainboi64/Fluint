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
/// <param name="script">Whoever leads the mouse and the keyboard for a while, see <see cref="IInputScript.Lead" />.</param>
public sealed class PageInput(IInputScript? script = null) : IInputManager
{
    private PageEvents _events = new();
    private IWindowProvider? _window;

    /// <summary>Whether the pointer was last a finger on the screen.</summary>
    public bool IsTouch => _events.IsTouch && script?.Current == null;

    public Vector2 MouseScroll
    {
        get;
        private set;
    }

    public Vector2 MouseScrollDelta => script?.Current?.Scroll ?? _events.Wheel;

    public Vector2 MouseLocation
    {
        get => HeldAt ?? script?.Current?.Pointer ?? _events.Pointer;
        set
        {
            // A page cannot move the pointer.
        }
    }

    public Vector2 LastMouseLocation => script?.Previous?.Pointer ?? _events.LastPointer;

    public Vector2 MouseMovementDelta => script?.Current is { } now ? now.Pointer - script.Previous.Pointer : _events.Moved;

    public Vector2? HeldAt
    {
        get;
        set
        {
            var wasHeld = field.HasValue;
            field = value;
            if (value.HasValue != wasHeld && _window != null && script?.Current == null)
            {
                _window.IsPointerHeld = value.HasValue;
            }
        }
    }

    public void Load(IWindowProvider bindingContext)
    {
        (_window, _events) = (bindingContext, ((BrowserWindowProvider)bindingContext).Events);
    }

    private ButtonState StateOf(Key key)
    {
        return script?.Current is { } now ? new ButtonState(now.Keys.Contains(key), script.Previous.Keys.Contains(key)) : _events.StateOf(key);
    }

    private ButtonState StateOf(MouseButton button)
    {
        return script?.Current is { } now ? new ButtonState(now.Buttons.Contains(button), script.Previous.Buttons.Contains(button)) : _events.StateOf(button);
    }

    public bool IsKeyHeld(Key key)
    {
        return StateOf(key).Held;
    }

    public bool IsKeyJustPressed(Key key)
    {
        return StateOf(key).JustPressed;
    }

    public bool IsKeyJustReleased(Key key)
    {
        return StateOf(key).JustReleased;
    }

    public bool IsMouseButtonHeld(MouseButton button)
    {
        return StateOf(button).Held;
    }

    public bool IsMouseButtonJustPressed(MouseButton button)
    {
        return StateOf(button).JustPressed;
    }

    public bool IsMouseButtonJustReleased(MouseButton button)
    {
        return StateOf(button).JustReleased;
    }
}

/// <summary>Two fingers, on a touchpad or on the screen.</summary>
public sealed class PageGestures(IInputScript? script = null) : IGestureManager
{
    private PageEvents _events = new();

    public GestureSnapshot Snapshot => script?.Current?.Gestures ?? _events.Fingers;

    public void Load(IWindowProvider provider)
    {
        _events = ((BrowserWindowProvider)provider).Events;
    }

    // The window has done it already, for the mouse as well.
    public void Update()
    {
    }
}
