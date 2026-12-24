//
// InputFrame.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Editor.Tools;

/// <summary>
///     One viewport's input for one frame, handed down a fixed chain of consumers.
///     <para>
///         Each consumer reads input through this object. A consumer that acts on the mouse or the keyboard calls
///         <see cref="ConsumeMouse" /> or <see cref="ConsumeKeyboard" />; from then on the queries below answer
///         "nothing happened" for that device, so every consumer further down the chain ignores it without
///         having to know who took it. This is how one click ends up meaning exactly one thing.
///     </para>
/// </summary>
public sealed class InputFrame
{
    private bool _isScrollUsed;

    public InputFrame(IInputManager input, Vector2 pointer, double time, bool mouseAvailable, bool keyboardAvailable)
    {
        Raw = input;
        Pointer = pointer;
        Time = time;
        MouseAvailable = mouseAvailable;
        KeyboardAvailable = keyboardAvailable;
    }

    /// <summary>Seconds since the previous frame.</summary>
    public double Time
    {
        get;
    }

    /// <summary>The mouse position in pixels, relative to the top-left corner of the viewport.</summary>
    public Vector2 Pointer
    {
        get;
    }

    /// <summary>
    ///     The device state with no filtering. Use it for what is not a claim on the input: positions, movement
    ///     deltas, and the modifier keys of a mouse action (Shift+click). Everything that reacts to a press goes
    ///     through the filtered queries below.
    /// </summary>
    public IInputManager Raw
    {
        get;
    }

    /// <summary>False once the UI or a consumer higher in the chain has taken the mouse this frame.</summary>
    public bool MouseAvailable
    {
        get;
        private set;
    }

    /// <summary>False once the UI or a consumer higher in the chain has taken the keyboard this frame.</summary>
    public bool KeyboardAvailable
    {
        get;
        private set;
    }

    public Vector2 ScrollDelta => MouseAvailable && !_isScrollUsed ? Raw.MouseScrollDelta : Vector2.Zero;

    /// <summary>Uses only the wheel; the buttons are still there for whoever comes next.</summary>
    public void ConsumeScroll()
    {
        _isScrollUsed = true;
    }

    public void ConsumeMouse()
    {
        MouseAvailable = false;
    }

    public void ConsumeKeyboard()
    {
        KeyboardAvailable = false;
    }

    public void ConsumeAll()
    {
        MouseAvailable = false;
        KeyboardAvailable = false;
    }

    public bool IsKeyHeld(Key key)
    {
        return KeyboardAvailable && Raw.IsKeyHeld(key);
    }

    public bool IsKeyJustPressed(Key key)
    {
        return KeyboardAvailable && Raw.IsKeyJustPressed(key);
    }

    public bool IsKeyJustReleased(Key key)
    {
        return KeyboardAvailable && Raw.IsKeyJustReleased(key);
    }

    /// <summary>
    ///     Edge: a keyboard shortcut fired this frame. Pass the trigger key and its modifiers in any order:
    ///     <c>IsShortcutJustPressed(Key.Z, Key.LeftControl)</c>. A single key is a shortcut with no modifiers, so
    ///     <c>IsShortcutJustPressed(Key.S)</c> is false while Ctrl is held. See <see cref="Chord.IsJustPressed" />.
    /// </summary>
    public bool IsShortcutJustPressed(params Key[] keys)
    {
        return KeyboardAvailable && Chord.IsJustPressed(Raw, keys);
    }

    public bool IsMouseButtonHeld(MouseButton button)
    {
        return MouseAvailable && Raw.IsMouseButtonHeld(button);
    }

    public bool IsMouseButtonJustPressed(MouseButton button)
    {
        return MouseAvailable && Raw.IsMouseButtonJustPressed(button);
    }

    public bool IsMouseButtonJustReleased(MouseButton button)
    {
        return MouseAvailable && Raw.IsMouseButtonJustReleased(button);
    }
}
