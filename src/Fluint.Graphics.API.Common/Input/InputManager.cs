//
// InputManager.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using Fluint.Layer.Graphics.API;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Windowing;
using OpenTK.Windowing.GraphicsLibraryFramework;
using MouseButton = Fluint.Layer.Input.MouseButton;

namespace Fluint.Graphics.API.Common.Input;

public class InputManager(IInputScript script) : IInputManager
{
    private KeyboardState _nativeKeyboard;
    private MouseState _nativeMouse;
    private IWindowProvider _windowProvider;

    // Where the pointer was let go. The window says so only once the hand has moved again.
    private Vector2? _letGoAt;

    public void Load(IWindowProvider windowProvider)
    {
        _windowProvider = windowProvider;
        // Keyboard and mouse state are OpenTK types, so they are taken from the OpenTK window directly and are
        // not part of the IWindowProvider contract.
        var window = (Windowing.WindowProvider)windowProvider;
        _nativeKeyboard = window.KeyboardState;
        _nativeMouse = window.MouseState;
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

    // This class only samples the two levels OpenTK keeps (this frame and the previous frame, which OpenTK
    // advances once per update frame). Turning two levels into an edge is ButtonState's job, so that logic can
    // be tested without a window.
    private ButtonState StateOf(Key key)
    {
        if (script.Current is { } now)
        {
            return new ButtonState(now.Keys.Contains(key), script.Previous.Keys.Contains(key));
        }

        var native = (Keys)key;
        return new ButtonState(_nativeKeyboard.IsKeyDown(native), _nativeKeyboard.WasKeyDown(native));
    }

    private ButtonState StateOf(MouseButton button)
    {
        if (script.Current is { } now)
        {
            return new ButtonState(now.Buttons.Contains(button), script.Previous.Buttons.Contains(button));
        }

        var native = (OpenTK.Windowing.GraphicsLibraryFramework.MouseButton)button;
        return new ButtonState(_nativeMouse.IsButtonDown(native), _nativeMouse.WasButtonDown(native));
    }

    public Vector2 MouseScroll => OpenTKConversions.ToFluint(_nativeMouse.Scroll);

    public Vector2 MouseScrollDelta => script.Current?.Scroll ?? OpenTKConversions.ToFluint(_nativeMouse.ScrollDelta);

    Vector2 IInputManager.MouseLocation
    {
        get => HeldAt ?? script.Current?.Pointer ?? LetGoAt ?? OpenTKConversions.ToFluint(_nativeMouse.Position);
        set => _windowProvider.SetMouseLocation(value);
    }

    public Vector2? HeldAt
    {
        get;
        set
        {
            var before = field;
            field = value;
            if (value.HasValue == before.HasValue || script.IsEnabled || script.Current != null)
            {
                return; // Neither a test nor a showing takes the pointer away from the person.
            }

            _windowProvider.IsPointerHeld = value.HasValue;
            _letGoAt = before;
            if (before is { } last)
            {
                _windowProvider.SetMouseLocation(last);
            }
        }
    }

    private Vector2? LetGoAt
    {
        get
        {
            _letGoAt = _nativeMouse.Delta == default ? _letGoAt : null;
            return _letGoAt;
        }
    }

    public Vector2 LastMouseLocation => script.Previous?.Pointer ?? OpenTKConversions.ToFluint(_nativeMouse.PreviousPosition);
    public Vector2 MouseMovementDelta => script.Current is { } now
        ? now.Pointer - script.Previous.Pointer
        : OpenTKConversions.ToFluint(_nativeMouse.Delta);
}