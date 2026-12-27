//
// IWheel.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.UI.Panels;

/// <summary>
///     The wheel: up to eight things to do stand around the mouse, and behind some of them there are more. For the main thread only.
/// </summary>
/// <remarks>
///     <para>
///         <b>With the mouse.</b> While its key is held, moving towards a slice and letting go does it. Pushing on past the edge opens what is behind it, and the one that
///         is used most is straight on, so a long flick finds it. Back in the middle nothing happens.
///     </para>
///     <para>
///         <b>With letters.</b> When the key is only tapped, it stays. The letter of a slice does it, or opens what is behind it, and then the letters there count. Esc or
///         the key again closes it.
///     </para>
///     <para>
///         It does not know what it offers. That comes from the panel that has the focus, see <see cref="IEditorPanel.WheelOf" />, and is
///         asked for again on every frame, so what a module brought goes with it.
///     </para>
/// </remarks>
[Initialization(InitializationMethod.Singleton)]
public interface IWheel : IModule
{
    /// <summary>Whether it is on the screen. Until the frame after it has closed, no key and no click means anything to the rest of the window.</summary>
    bool IsOpen
    {
        get;
    }

    /// <summary>Opens it, follows the mouse and the letters, does what was chosen and draws it. After everything else of the window, on every frame.</summary>
    void Draw(WheelFrame frame);

    /// <summary>
    ///     All that the wheel offers in a panel now, and the keys that lead there, beginning with that of the wheel itself. This is where everybody has them from who
    ///     shows or plays keys: the search, an introduction, an agent.
    /// </summary>
    /// <param name="panel">The id of the panel, as in <see cref="IPanelHost.WheelOf" />.</param>
    IReadOnlyList<WheelWay> WaysIn(string panel);
}

/// <summary>How to get to something on the wheel without the mouse.</summary>
/// <param name="Slice">What is there.</param>
/// <param name="Keys">The keys, one after the other, as a person reads them: <c>Q</c>, <c>J</c>, <c>M</c>.</param>
public sealed record WheelWay(WheelSlice Slice, IReadOnlyList<string> Keys);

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

    /// <summary>What has to stay readable when it opens, such as <see cref="IPanelOverlays.Lines" />, or null.</summary>
    public (Vector2 Position, Vector2 Size)? Uncovered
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

    /// <summary>The letters and digits that went down in this frame without Cmd, Ctrl or Alt. Only needed while it is open or opens.</summary>
    public IReadOnlyList<Key> Letters
    {
        get;
        init;
    } = [];

    /// <summary>Whether the left mouse button was let go in this frame. While the wheel stays open that chooses, like letting go of the key.</summary>
    public bool IsClicked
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
