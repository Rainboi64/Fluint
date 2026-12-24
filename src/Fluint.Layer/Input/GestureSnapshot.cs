//
// GestureSnapshot.cs
//
// Copyright (C) 2022 Yaman Alhalabi

using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Input;

/// <summary>What the fingers did on the touchpad since the last frame. All zero where there is no touchpad.</summary>
public readonly record struct GestureSnapshot
{
    /// <summary>Pinch. Positive when the fingers move apart; 0.1 is a tenth larger.</summary>
    public float MagnificationDelta
    {
        get;
        init;
    }

    /// <summary>Two fingers turning, in radians. Positive is counter-clockwise.</summary>
    public float RotationDelta
    {
        get;
        init;
    }

    /// <summary>
    ///     Two fingers sliding, in window points, y down: how far the picture under them should move. It goes on for a
    ///     moment after the fingers are lifted (<i>inertia</i>).
    /// </summary>
    public Vector2 PanDelta
    {
        get;
        init;
    }

    /// <summary>
    ///     The scrolling of this frame came from a touchpad and is in <see cref="PanDelta" />. It is also reported as a
    ///     mouse wheel, for lists; whoever uses the one must leave the other alone.
    /// </summary>
    public bool IsTouchpadScroll
    {
        get;
        init;
    }

    /// <summary>
    ///     The part of <see cref="PanDelta" /> that came after the fingers were lifted. It suits a picture that glides on, and
    ///     nothing that is being measured.
    /// </summary>
    public Vector2 GlideDelta
    {
        get;
        init;
    }

    /// <summary>
    ///     How many notches the mouse wheel was turned, positive when its top went away from the hand, whatever the direction of
    ///     scrolling is set to. 0 where the system does not tell notches: then only the wheel's own scrolling is known.
    /// </summary>
    public int WheelNotches
    {
        get;
        init;
    }

    /// <summary>
    ///     The system turns scrolling around, which macOS calls natural: fingers that go away from the hand give a negative
    ///     y. False where the system does not tell.
    /// </summary>
    public bool IsScrollInverted
    {
        get;
        init;
    }

    /// <summary>The fingers were just put down for something new.</summary>
    public bool HasBegun
    {
        get;
        init;
    }

    /// <summary>A double tap with two fingers.</summary>
    public bool IsDoubleTap
    {
        get;
        init;
    }

    /// <summary>Whether nothing happened on the touchpad.</summary>
    public bool IsEmpty => this with { WheelNotches = 0, IsScrollInverted = false } == default;
}
