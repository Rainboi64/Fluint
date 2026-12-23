//
// ButtonState.cs
//
// Copyright (C) 2026 Yaman Alhalabi

namespace Fluint.Layer.Input;

/// <summary>
///     One button (a key or a mouse button) sampled on two consecutive frames.
///     <para>
///         A <b>level</b> is what the button is doing right now: it is down or it is up. It stays true for as long
///         as the button is held, which can be hundreds of frames.
///     </para>
///     <para>
///         An <b>edge</b> is the moment the level changes: up → down, or down → up. It is true for exactly one frame.
///         You cannot read an edge from one sample; you need this frame's level and the last frame's level, and you
///         compare them.
///     </para>
///     Use a level for things that continue while held (fly forward, orbit, drag) and an edge for things that
///     happen once per press (toggle, start an operation, type a digit).
/// </summary>
/// <param name="IsDown">The level this frame.</param>
/// <param name="WasDown">The level on the previous frame.</param>
public readonly record struct ButtonState(bool IsDown, bool WasDown)
{
    /// <summary>Level: the button is down right now.</summary>
    public bool Held => IsDown;

    /// <summary>Edge: the button went down this frame (it is down now and was up last frame).</summary>
    public bool JustPressed => IsDown && !WasDown;

    /// <summary>Edge: the button came up this frame (it is up now and was down last frame).</summary>
    public bool JustReleased => !IsDown && WasDown;
}
