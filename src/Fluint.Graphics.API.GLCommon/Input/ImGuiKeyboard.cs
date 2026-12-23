//
// ImGuiKeyboard.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using Fluint.Layer.Input;
using ImGuiNET;

namespace Fluint.Graphics.API.GLCommon.Input;

/// <summary>
///     Feeds keyboard state into Dear ImGui through its key event API.
///     ImGui 1.87 replaced the <c>io.KeyMap</c>/<c>io.KeysDown</c> arrays with <c>io.AddKeyEvent</c>,
///     and 1.91 removed the old arrays entirely.
/// </summary>
public static class ImGuiKeyboard
{
    private static readonly (Key Key, ImGuiKey ImGuiKey)[] KeyMap =
    [
        (Key.Tab, ImGuiKey.Tab),
        (Key.Left, ImGuiKey.LeftArrow),
        (Key.Right, ImGuiKey.RightArrow),
        (Key.Up, ImGuiKey.UpArrow),
        (Key.Down, ImGuiKey.DownArrow),
        (Key.PageUp, ImGuiKey.PageUp),
        (Key.PageDown, ImGuiKey.PageDown),
        (Key.Home, ImGuiKey.Home),
        (Key.End, ImGuiKey.End),
        (Key.Insert, ImGuiKey.Insert),
        (Key.Delete, ImGuiKey.Delete),
        (Key.Backspace, ImGuiKey.Backspace),
        (Key.Space, ImGuiKey.Space),
        (Key.Enter, ImGuiKey.Enter),
        (Key.Escape, ImGuiKey.Escape),
        (Key.LeftControl, ImGuiKey.LeftCtrl),
        (Key.LeftShift, ImGuiKey.LeftShift),
        (Key.LeftAlt, ImGuiKey.LeftAlt),
        (Key.LeftSuper, ImGuiKey.LeftSuper),
        (Key.RightControl, ImGuiKey.RightCtrl),
        (Key.RightShift, ImGuiKey.RightShift),
        (Key.RightAlt, ImGuiKey.RightAlt),
        (Key.RightSuper, ImGuiKey.RightSuper),
        (Key.Menu, ImGuiKey.Menu),
        (Key.D0, ImGuiKey._0),
        (Key.D1, ImGuiKey._1),
        (Key.D2, ImGuiKey._2),
        (Key.D3, ImGuiKey._3),
        (Key.D4, ImGuiKey._4),
        (Key.D5, ImGuiKey._5),
        (Key.D6, ImGuiKey._6),
        (Key.D7, ImGuiKey._7),
        (Key.D8, ImGuiKey._8),
        (Key.D9, ImGuiKey._9),
        (Key.A, ImGuiKey.A),
        (Key.B, ImGuiKey.B),
        (Key.C, ImGuiKey.C),
        (Key.D, ImGuiKey.D),
        (Key.E, ImGuiKey.E),
        (Key.F, ImGuiKey.F),
        (Key.G, ImGuiKey.G),
        (Key.H, ImGuiKey.H),
        (Key.I, ImGuiKey.I),
        (Key.J, ImGuiKey.J),
        (Key.K, ImGuiKey.K),
        (Key.L, ImGuiKey.L),
        (Key.M, ImGuiKey.M),
        (Key.N, ImGuiKey.N),
        (Key.O, ImGuiKey.O),
        (Key.P, ImGuiKey.P),
        (Key.Q, ImGuiKey.Q),
        (Key.R, ImGuiKey.R),
        (Key.S, ImGuiKey.S),
        (Key.T, ImGuiKey.T),
        (Key.U, ImGuiKey.U),
        (Key.V, ImGuiKey.V),
        (Key.W, ImGuiKey.W),
        (Key.X, ImGuiKey.X),
        (Key.Y, ImGuiKey.Y),
        (Key.Z, ImGuiKey.Z),
        (Key.F1, ImGuiKey.F1),
        (Key.F2, ImGuiKey.F2),
        (Key.F3, ImGuiKey.F3),
        (Key.F4, ImGuiKey.F4),
        (Key.F5, ImGuiKey.F5),
        (Key.F6, ImGuiKey.F6),
        (Key.F7, ImGuiKey.F7),
        (Key.F8, ImGuiKey.F8),
        (Key.F9, ImGuiKey.F9),
        (Key.F10, ImGuiKey.F10),
        (Key.F11, ImGuiKey.F11),
        (Key.F12, ImGuiKey.F12),
        (Key.F13, ImGuiKey.F13),
        (Key.F14, ImGuiKey.F14),
        (Key.F15, ImGuiKey.F15),
        (Key.F16, ImGuiKey.F16),
        (Key.F17, ImGuiKey.F17),
        (Key.F18, ImGuiKey.F18),
        (Key.F19, ImGuiKey.F19),
        (Key.F20, ImGuiKey.F20),
        (Key.F21, ImGuiKey.F21),
        (Key.F22, ImGuiKey.F22),
        (Key.F23, ImGuiKey.F23),
        (Key.F24, ImGuiKey.F24),
        (Key.Apostrophe, ImGuiKey.Apostrophe),
        (Key.Comma, ImGuiKey.Comma),
        (Key.Minus, ImGuiKey.Minus),
        (Key.Period, ImGuiKey.Period),
        (Key.Slash, ImGuiKey.Slash),
        (Key.Semicolon, ImGuiKey.Semicolon),
        (Key.Equal, ImGuiKey.Equal),
        (Key.LeftBracket, ImGuiKey.LeftBracket),
        (Key.Backslash, ImGuiKey.Backslash),
        (Key.RightBracket, ImGuiKey.RightBracket),
        (Key.GraveAccent, ImGuiKey.GraveAccent),
        (Key.CapsLock, ImGuiKey.CapsLock),
        (Key.ScrollLock, ImGuiKey.ScrollLock),
        (Key.NumLock, ImGuiKey.NumLock),
        (Key.PrintScreen, ImGuiKey.PrintScreen),
        (Key.Pause, ImGuiKey.Pause),
        (Key.KeyPad0, ImGuiKey.Keypad0),
        (Key.KeyPad1, ImGuiKey.Keypad1),
        (Key.KeyPad2, ImGuiKey.Keypad2),
        (Key.KeyPad3, ImGuiKey.Keypad3),
        (Key.KeyPad4, ImGuiKey.Keypad4),
        (Key.KeyPad5, ImGuiKey.Keypad5),
        (Key.KeyPad6, ImGuiKey.Keypad6),
        (Key.KeyPad7, ImGuiKey.Keypad7),
        (Key.KeyPad8, ImGuiKey.Keypad8),
        (Key.KeyPad9, ImGuiKey.Keypad9),
        (Key.KeyPadDecimal, ImGuiKey.KeypadDecimal),
        (Key.KeyPadDivide, ImGuiKey.KeypadDivide),
        (Key.KeyPadMultiply, ImGuiKey.KeypadMultiply),
        (Key.KeyPadSubtract, ImGuiKey.KeypadSubtract),
        (Key.KeyPadAdd, ImGuiKey.KeypadAdd),
        (Key.KeyPadEnter, ImGuiKey.KeypadEnter),
        (Key.KeyPadEqual, ImGuiKey.KeypadEqual)
    ];

    /// <summary>
    ///     Submits the current state of every key to ImGui. ImGui drops events that don't change a key's state,
    ///     so calling this once per frame is cheap.
    /// </summary>
    public static void Submit(ImGuiIOPtr io, IInputManager inputManager)
    {
        // Modifiers go first so a shortcut such as Ctrl+C sees the modifier on the same frame as the key.
        io.AddKeyEvent(ImGuiKey.ModCtrl,
            inputManager.IsKeyPressed(Key.LeftControl) || inputManager.IsKeyPressed(Key.RightControl));
        io.AddKeyEvent(ImGuiKey.ModShift,
            inputManager.IsKeyPressed(Key.LeftShift) || inputManager.IsKeyPressed(Key.RightShift));
        io.AddKeyEvent(ImGuiKey.ModAlt,
            inputManager.IsKeyPressed(Key.LeftAlt) || inputManager.IsKeyPressed(Key.RightAlt));
        io.AddKeyEvent(ImGuiKey.ModSuper,
            inputManager.IsKeyPressed(Key.LeftSuper) || inputManager.IsKeyPressed(Key.RightSuper));

        foreach (var (key, imGuiKey) in KeyMap)
        {
            io.AddKeyEvent(imGuiKey, inputManager.IsKeyPressed(key));
        }
    }
}
