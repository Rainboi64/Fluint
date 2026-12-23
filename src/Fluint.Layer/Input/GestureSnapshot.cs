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

    /// <summary>Whether nothing happened.</summary>
    public bool IsEmpty => this == default;
}
