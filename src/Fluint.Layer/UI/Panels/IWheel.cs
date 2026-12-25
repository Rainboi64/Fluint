//
// IWheel.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.UI.Panels;

/// <summary>
///     The wheel: while a key is held, up to eight things to do stand around the mouse. Moving towards one and letting go does it. In
///     the middle, or with Esc, nothing happens; the key once more then shows the next <see cref="WheelPage" />. For the main thread only.
/// </summary>
/// <remarks>
///     It does not know what it offers. That comes from the panel that has the focus, see <see cref="IEditorPanel.WheelOf" />, and is
///     asked for again on every frame, so what a module brought goes with it.
/// </remarks>
[Initialization(InitializationMethod.Singleton)]
public interface IWheel : IModule
{
    /// <summary>Whether it is on the screen. Until the frame after it has closed, no key and no click means anything to the rest of the window.</summary>
    bool IsOpen
    {
        get;
    }

    /// <summary>Opens it, follows the mouse, does what was chosen and draws it. After everything else of the window, on every frame.</summary>
    void Draw(WheelFrame frame);
}

/// <summary>What the window knows in this frame.</summary>
/// <param name="Position">The upper left corner of the window.</param>
/// <param name="Size">How large it is.</param>
/// <param name="Pointer">Where the mouse is.</param>
public sealed record WheelFrame(Vector2 Position, Vector2 Size, Vector2 Pointer)
{
    /// <summary>The id of the panel that has the focus, or null when none has.</summary>
    public string? Panel
    {
        get;
        init;
    }

    /// <summary>Whether its key went down in this frame, and nobody else needs that key, such as a text field.</summary>
    public bool IsPressed
    {
        get;
        init;
    }

    /// <summary>Whether its key is down.</summary>
    public bool IsHeld
    {
        get;
        init;
    }

    /// <summary>Whether the left mouse button went down in this frame. On the line below the wheel that turns the page.</summary>
    public bool IsClicked
    {
        get;
        init;
    }

    /// <summary>What its key is called, for the line that names the next page.</summary>
    public string? KeyName
    {
        get;
        init;
    }

    /// <summary>Whether it goes away and nothing happens: Esc was pressed, or something more important came up.</summary>
    public bool IsGivenUp
    {
        get;
        init;
    }

    /// <summary>Tells the person why what they chose cannot be done now. A quick hand has not seen it on the wheel.</summary>
    public Action<string>? Refuse
    {
        get;
        init;
    }
}
