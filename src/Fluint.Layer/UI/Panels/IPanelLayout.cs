//
// IPanelLayout.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Text.Json;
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

    /// <summary>The panel that fills the space of all views for a while, or null when everything is where the workspace has it.</summary>
    string? Alone
    {
        get;
    }

    /// <summary>What the screen shows differently from <see cref="Arrangement" /> for now.</summary>
    PanelGlimpse Glimpse
    {
        get;
        set;
    }

    /// <summary>Whether a panel is open, not behind another one, and not away for now.</summary>
    bool IsInFront(string panel);

    /// <param name="panel">
    ///     The id of a copy, or a variant such as <c>map.view:front</c>, which is any copy that shows it. All methods here take both. Of
    ///     several copies a variant means the one that the mouse was in last.
    /// </param>
    bool IsOpen(string panel);

    /// <summary>The id of the copy that a name means, or null when none is open. A variant and a former id are names too.</summary>
    string? Find(string panel);

    /// <inheritdoc cref="PanelArrangement.States" />
    JsonElement? StateOf(string panel);

    /// <summary>What a copy has noted last. See <see cref="IPanelUi.Note" />.</summary>
    JsonElement? NoteOf(string panel);

    /// <summary>Keeps a note of a copy. It is no change of the layout, and written to the database a moment later.</summary>
    void Note(string panel, JsonElement? note);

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

    /// <summary>
    ///     Puts back only the views, as many as this workspace has at the beginning. A panel that stands among them goes back to its own
    ///     place, and all others stay where they are.
    /// </summary>
    /// <inheritdoc cref="Switch" />
    LayoutChange? ResetViews(string by);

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

    /// <summary>
    ///     Changes what one place shows. A panel that can only be open once moves there. What was there before is closed, and other tabs of
    ///     the place stay.
    /// </summary>
    /// <param name="place">The id of the panel that is there now.</param>
    /// <param name="panel">What it shows from now on. Another variant of the same panel keeps the copy, and so its id and its notes.</param>
    /// <param name="by">Who does it, for the message.</param>
    /// <inheritdoc cref="Switch" />
    LayoutChange? Show(string place, string panel, string by);

    /// <summary>Changes the state of an open copy.</summary>
    /// <param name="panel">The id of the copy.</param>
    /// <param name="state">All of its new state.</param>
    /// <param name="by">Who does it, for the message.</param>
    /// <inheritdoc cref="Switch" />
    LayoutChange? Change(string panel, JsonElement state, string by);

    /// <summary>Divides a place in two halves.</summary>
    /// <param name="place">The id of the panel that is there now. It stays in one half.</param>
    /// <param name="side">On which side of it the new half is.</param>
    /// <param name="panel">
    ///     What the new half shows. When it is null, the same as the old one; and beside a panel that can only be open once, the view that
    ///     was used last.
    /// </param>
    /// <param name="by">Who does it, for the message.</param>
    /// <inheritdoc cref="Switch" />
    LayoutChange? Split(string place, PanelSide side, string? panel, string by);

    /// <summary>
    ///     Lets one panel fill the space of all views, or brings everything back with null. This is for a moment: it is not saved, and
    ///     ends when anything is moved, opened or closed.
    /// </summary>
    /// <exception cref="PanelException">The panel is not open.</exception>
    void ShowAlone(string? panel);

    /// <summary>Closes a panel. The last one that is not in a window of its own cannot be closed.</summary>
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
