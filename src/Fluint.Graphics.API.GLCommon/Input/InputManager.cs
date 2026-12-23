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

namespace Fluint.Graphics.API.GLCommon.Input;

public class InputManager : IInputManager
{
    private KeyboardState _nativeKeyboard;
    private MouseState _nativeMouse;
    private IWindowProvider _windowProvider;

    public void Load(IWindowProvider windowProvider)
    {
        _windowProvider = windowProvider;
        _nativeKeyboard = (KeyboardState)windowProvider.NativeKeyboardObject;
        _nativeMouse = (MouseState)windowProvider.NativeMouseObject;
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
        var native = (Keys)key;
        return new ButtonState(_nativeKeyboard.IsKeyDown(native), _nativeKeyboard.WasKeyDown(native));
    }

    private ButtonState StateOf(MouseButton button)
    {
        var native = (OpenTK.Windowing.GraphicsLibraryFramework.MouseButton)button;
        return new ButtonState(_nativeMouse.IsButtonDown(native), _nativeMouse.WasButtonDown(native));
    }

    public Vector2 MouseScroll => GLExtensions.Vector2(_nativeMouse.Scroll);

    public Vector2 MouseScrollDelta => GLExtensions.Vector2(_nativeMouse.ScrollDelta);

    Vector2 IInputManager.MouseLocation
    {
        get => GLExtensions.Vector2(_nativeMouse.Position);
        set => _windowProvider.SetMouseLocation(value);
    }

    public Vector2 LastMouseLocation => GLExtensions.Vector2(_nativeMouse.PreviousPosition);
    public Vector2 MouseMovementDelta => GLExtensions.Vector2(_nativeMouse.Delta);
}