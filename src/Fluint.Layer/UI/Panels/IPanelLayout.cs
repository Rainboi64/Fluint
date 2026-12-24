//
// IPanelLayout.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.UI.Panels;

/// <summary>Where the panels are: docked beside each other, behind tabs, in windows of their own, or closed. For the main thread only.</summary>
/// <remarks>
///     The layout belongs to the person and not to a level. It is kept in the database of the application, and has its own undo.
///     As with <see cref="ITheme" /> there is no event: whoever shows something that depends on it compares <see cref="Version" />
///     on every frame.
/// </remarks>
[Initialization(InitializationMethod.Singleton)]
public interface IPanelLayout : IModule
{
    /// <summary>The ones that come with Fluint, and then those the person has saved.</summary>
    IReadOnlyList<PanelWorkspace> Workspaces
    {
        get;
    }

    /// <summary>The one that is on the screen.</summary>
    PanelWorkspace Workspace
    {
        get;
    }

    /// <summary>Where the panels of <see cref="Workspace" /> are now.</summary>
    PanelArrangement Arrangement
    {
        get;
    }

    /// <summary>Higher after every change.</summary>
    int Version
    {
        get;
    }

    /// <summary>The newest change the person should know about. Null when there was none since the start of the program.</summary>
    LayoutChange? LastChange
    {
        get;
    }

    /// <summary>Whether there is something for <see cref="Undo" />.</summary>
    bool CanUndo
    {
        get;
    }

    /// <summary>What the screen shows differently from <see cref="Arrangement" /> for now.</summary>
    PanelGlimpse Glimpse
    {
        get;
        set;
    }

    bool IsOpen(string panel);

    /// <summary>Whether a panel is open, not behind another one, and not away for now.</summary>
    bool IsInFront(string panel);

    /// <summary>Shows another workspace.</summary>
    /// <param name="workspace">Its id.</param>
    /// <param name="by">Who does it, for the message.</param>
    /// <returns>What changed, or null when nothing did. The same for all others here.</returns>
    /// <exception cref="PanelException">It cannot be done, and the message says why. Nothing has changed.</exception>
    LayoutChange? Switch(string workspace, string by);

    /// <summary>Puts all panels of this workspace back to where they were at the beginning, or when it was saved.</summary>
    /// <inheritdoc cref="Switch" />
    LayoutChange? Reset(string by);

    /// <summary>Keeps the panels as they are now as a workspace of the person, and shows that one. A saved one with this name is replaced.</summary>
    /// <inheritdoc cref="Switch" />
    LayoutChange? Save(string name, string by);

    /// <summary>Forgets a workspace that was saved.</summary>
    /// <inheritdoc cref="Switch" />
    LayoutChange? Delete(string workspace, string by);

    /// <summary>Opens a panel where it was, or brings it to the front of its tabs.</summary>
    /// <inheritdoc cref="Switch" />
    LayoutChange? Open(string panel, string by);

    /// <summary>
    ///     Opens a panel for work on what a view shows: it takes the place of all other views, and only this one stays beside it.
    ///     Closing the panel brings the others back as they were.
    /// </summary>
    /// <remarks>Where the person has put the panel somewhere else before, it opens there and no view has to go.</remarks>
    /// <param name="panel">The id of the panel.</param>
    /// <param name="view">The id of the view that stays. It is opened when it is closed.</param>
    /// <param name="by">Who does it, for the message.</param>
    /// <inheritdoc cref="Switch" />
    LayoutChange? OpenBeside(string panel, string view, string by);

    /// <inheritdoc cref="Switch" />
    LayoutChange? Close(string panel, string by);

    /// <summary>Puts a panel next to another one. It is opened when it is closed.</summary>
    /// <param name="panel">The id of the panel.</param>
    /// <param name="side">Where to.</param>
    /// <param name="beside">The other panel, or null for a side of all of them.</param>
    /// <param name="by">Who does it, for the message.</param>
    /// <inheritdoc cref="Switch" />
    LayoutChange? Move(string panel, PanelSide side, string? beside, string by);

    /// <summary>Takes back the newest change that is still there, whoever made it. Call it again for the one before.</summary>
    /// <exception cref="PanelException">There is nothing to take back.</exception>
    LayoutChange Undo(string by);

    /// <summary>Draws all panels. For the screen that has them; once per frame.</summary>
    void Draw(PanelFrame frame);
}

/// <param name="Id">Unique. For one that was saved, it is the name.</param>
/// <param name="Title">What the person sees.</param>
/// <param name="IsBuiltIn">Whether it comes with Fluint. Otherwise the person has saved it, and can delete it.</param>
public sealed record PanelWorkspace(string Id, string Title, bool IsBuiltIn);

/// <param name="Text">What happened, as a sentence.</param>
/// <param name="IsUndo">Whether it took back an earlier change.</param>
public sealed record LayoutChange(string Text, bool IsUndo);

/// <summary>What the screen says about one frame.</summary>
/// <param name="Position">The upper left corner of the space for the panels, in window points.</param>
/// <param name="Size">Its size.</param>
public sealed record PanelFrame(Vector2 Position, Vector2 Size)
{
    /// <summary>One view that takes the place of all other views for a while. The layout itself stays as it is.</summary>
    public string? Alone
    {
        get;
        init;
    }

    /// <summary>
    ///     Whether something has to stay in front, such as a question to the person. Until it is gone, no panel is opened, moved or
    ///     brought to the front, whoever wants it.
    /// </summary>
    public bool IsHeld
    {
        get;
        init;
    }

    /// <summary>What happens on the touchpad in this frame.</summary>
    public GestureSnapshot Fingers
    {
        get;
        init;
    }

    /// <summary>
    ///     Called when it is known where the mouse is, and before any panel is drawn, so that what it does is on the screen in the
    ///     same frame. It gets the panel under the mouse, or null when that is something else, and returns whether panels
    ///     other than views ignore the mouse in this frame.
    /// </summary>
    public Func<string?, bool>? Update
    {
        get;
        init;
    }
}
