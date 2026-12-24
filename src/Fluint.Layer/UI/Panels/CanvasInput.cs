//
// CanvasInput.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.UI.Panels;

/// <summary>What the person does on a canvas in this frame, with all mouse buttons, the touchpad and the keyboard.</summary>
/// <remarks>
///     A canvas that asks for it gets the keyboard when the person clicks into its panel, until they click somewhere else or type
///     into a field. While it has the keyboard, no shortcut of the editor behind it runs.
/// </remarks>
public sealed record CanvasInput
{
    /// <summary>Nothing happens.</summary>
    public static CanvasInput None
    {
        get;
    } = new();

    /// <summary>The mouse button that went down on the canvas in this frame.</summary>
    public MouseButton? Pressed
    {
        get;
        init;
    }

    /// <summary>The mouse button that went down on the canvas before and is still down.</summary>
    public MouseButton? Held
    {
        get;
        init;
    }

    /// <summary>The mouse button that went down on the canvas and came up in this frame, wherever the mouse is now.</summary>
    public MouseButton? Released
    {
        get;
        init;
    }

    /// <summary>Whether <see cref="Pressed" /> is the second click of a double click.</summary>
    public bool IsDoubleClick
    {
        get;
        init;
    }

    /// <summary>Turns of the mouse wheel over the canvas; up is positive. 0 when the fingers on a touchpad scroll, see <see cref="Pan" />.</summary>
    public float Wheel
    {
        get;
        init;
    }

    /// <summary>Two fingers sliding on a touchpad: how far the picture under them should move, in points.</summary>
    public Vector2 Pan
    {
        get;
        init;
    }

    /// <summary>Two fingers moving apart on a touchpad; 0.1 is a tenth larger.</summary>
    public float Zoom
    {
        get;
        init;
    }

    public bool Shift
    {
        get;
        init;
    }

    /// <summary>Ctrl, or Command on a Mac.</summary>
    public bool Command
    {
        get;
        init;
    }

    public bool Alt
    {
        get;
        init;
    }

    /// <summary>Whether the keyboard belongs to the canvas now.</summary>
    public bool HasKeyboard
    {
        get;
        init;
    }

    /// <summary>
    ///     The keys that went down in this frame, or are repeated because they are held. Empty without the keyboard. Letters, digits, arrows and the keys with a
    ///     name; Shift and the like are above.
    /// </summary>
    public IReadOnlyList<Key> Keys
    {
        get;
        init;
    } = [];
}
