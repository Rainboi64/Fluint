//
// IPanelHost.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using Fluint.Layer.Input;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.UI.Panels;

/// <summary>Finds the panels, draws them for a person, and reads and uses them for an agent. For the main thread only.</summary>
[Initialization(InitializationMethod.Singleton)]
public interface IPanelHost : IModule
{
    /// <summary>All panels there are at this moment, by id. They come and go with their modules.</summary>
    IReadOnlyList<PanelInfo> Panels
    {
        get;
    }

    /// <summary>What panels were called in earlier versions, with what each is called now. The same object until a module comes or goes.</summary>
    /// <seealso cref="IEditorPanel.FormerIds" />
    IReadOnlyDictionary<string, string> FormerIds
    {
        get;
    }

    /// <summary>A panel, or one copy of it with the title it has there. Null when no loaded module has it.</summary>
    /// <param name="panel">The id of a panel or of a copy.</param>
    PanelInfo? Find(string panel);

    /// <summary>
    ///     Draws a panel into the window that is being drawn. It never throws because of the panel: when that fails, the error is
    ///     shown in its place, with a button to try again.
    /// </summary>
    /// <param name="panel">The id of the panel, or of a copy of it. The same everywhere here.</param>
    /// <param name="fingers">What happens on the touchpad in this frame, for a canvas under the mouse.</param>
    void Draw(string panel, GestureSnapshot fingers = default);

    /// <summary>
    ///     The panel with a canvas that has the keyboard, because the person clicked into it, or null. Until they click somewhere else,
    ///     keys mean something there and nothing in the rest of the editor.
    /// </summary>
    string? Keyboard
    {
        get;
    }

    /// <summary>What the wheel offers in a panel now, with the letters of the person. Empty when there is nothing, no such panel, or when it failed.</summary>
    /// <param name="panel">The id of a panel or of a copy.</param>
    /// <seealso cref="IEditorPanel.WheelOf" />
    WheelContent WheelOf(string panel);

    /// <summary>Which letters the person has chosen for the wheel. The window that has the key bindings sets it, and takes it away again when it closes.</summary>
    IWheelKeys? WheelKeys
    {
        get;
        set;
    }

    /// <summary>
    ///     Everything that can be done while a panel has the keyboard, with its name and the keys that do it now: what the panel says itself, what the window can do with
    ///     every panel, and what is on the wheel. What is in several of these is in it once.
    /// </summary>
    /// <param name="panel">The id of a panel or of a copy. For one that is not there it is what the window can do.</param>
    /// <seealso cref="IEditorPanel.ActionsOf" />
    IReadOnlyList<PanelAction> ActionsOf(string panel);

    /// <summary>What the window can do, whichever panel has the keyboard. The window sets it, and takes it away again when it closes.</summary>
    /// <remarks>It is told whether a panel has the keyboard for itself. Then only those keys are in it that work all the same.</remarks>
    Func<bool, IReadOnlyList<PanelAction>>? WindowActions
    {
        get;
        set;
    }

    /// <summary>What a panel shows now, whether or not it is on the screen.</summary>
    /// <exception cref="PanelException">There is no such panel.</exception>
    PanelContent Read(string panel);

    /// <summary>Gives a control a new value, as if a person had entered it and within the same limits.</summary>
    /// <param name="panel">The id of the panel.</param>
    /// <param name="control">The id of the control.</param>
    /// <param name="value">The value as text: <c>7.5</c>, <c>true</c>, <c>Oak</c>.</param>
    /// <returns>What the panel shows afterwards.</returns>
    /// <exception cref="PanelException">It was refused, and the message says why; or the panel failed while it did this.</exception>
    PanelContent Set(string panel, string control, string value);

    /// <summary>Presses a button or clicks a row.</summary>
    /// <inheritdoc cref="Set" />
    PanelContent Press(string panel, string control, RowAction action = RowAction.Select);

    /// <summary>What the person has at the mouse now, or null. Until it is let go, Esc puts it back and means nothing else.</summary>
    PanelDrag? Dragged
    {
        get;
    }

    /// <summary>Takes what one control offers to another one that accepts it, as if a person had dragged it there.</summary>
    /// <param name="fromPanel">The panel with the control that offers something.</param>
    /// <param name="fromControl">The id of that control.</param>
    /// <param name="toPanel">The panel it is taken to. It can be the same one.</param>
    /// <param name="toControl">The id of the control that accepts it.</param>
    /// <param name="position">Where on that control, in points from its corner, or null.</param>
    /// <returns>What the second panel shows afterwards.</returns>
    /// <exception cref="PanelException">It was refused, and the message says why; or the panel failed while it did this.</exception>
    PanelContent Drop(string fromPanel, string fromControl, string toPanel, string toControl, Vector2? position = null);
}

/// <param name="Id">The id of the panel.</param>
/// <param name="Title">What the person sees on it.</param>
/// <param name="Problem">Why it cannot be shown, or null.</param>
/// <param name="IsView">See <see cref="IEditorPanel.IsView" />.</param>
/// <param name="IsOverlay">Whether it is an <see cref="IPanelOverlay" />, which has no place among the others.</param>
public sealed record PanelInfo(string Id, string Title, string? Problem, bool IsView = false, bool IsOverlay = false)
{
    /// <inheritdoc cref="IEditorPanel.IsTallWhileTyping" />
    public bool IsTallWhileTyping
    {
        get;
        init;
    }

    /// <inheritdoc cref="IEditorPanel.AllowsCopies" />
    public bool AllowsCopies
    {
        get;
        init;
    }

    /// <inheritdoc cref="IEditorPanel.Variants" />
    public IReadOnlyList<PanelVariant> Variants
    {
        get;
        init;
    } = [];
}

/// <param name="Panel">The panel.</param>
/// <param name="Controls">Everything in it, from top to bottom.</param>
public sealed record PanelContent(PanelInfo Panel, IReadOnlyList<PanelControl> Controls);

public enum PanelControlKind
{
    Heading,
    Text,
    Button,
    Checkbox,
    Number,
    Slider,
    TextField,
    Choice,

    /// <summary>Its value is written as #RRGGBB.</summary>
    Color,
    Row,
    Canvas,

    /// <summary>The list that the rows after it are in. Pressing it means the free space below them.</summary>
    List,

    /// <summary>One line of a menu that a person opens with the right mouse button.</summary>
    MenuItem
}

/// <summary>One thing in a panel, as data.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Id">Unique in the panel. Null for headings and texts, which cannot be used.</param>
/// <param name="Label">What is written on or beside it.</param>
public sealed record PanelControl(PanelControlKind Kind, string? Id, string Label)
{
    /// <summary>A bool, a double or a string; null when it has none.</summary>
    public object? Value
    {
        get;
        init;
    }

    public double? Min
    {
        get;
        init;
    }

    public double? Max
    {
        get;
        init;
    }

    public bool IsWholeNumber
    {
        get;
        init;
    }

    public IReadOnlyList<string>? Choices
    {
        get;
        init;
    }

    /// <summary>Whether a choice also takes other words.</summary>
    public bool AllowsOther
    {
        get;
        init;
    }

    public int Depth
    {
        get;
        init;
    }

    public bool IsSelected
    {
        get;
        init;
    }

    public bool? IsExpanded
    {
        get;
        init;
    }

    public string? Hint
    {
        get;
        init;
    }

    /// <summary>What a number is measured in.</summary>
    public string? Unit
    {
        get;
        init;
    }

    /// <summary>What a row has besides its text.</summary>
    public RowLook? Look
    {
        get;
        init;
    }

    public bool IsEnabled
    {
        get;
        init;
    } = true;

    /// <summary>What can be picked up here and dropped on another control, or null.</summary>
    public PanelDrag? Offers
    {
        get;
        init;
    }

    /// <summary>Whether things can be dropped on it. What it takes, it says when something is dropped.</summary>
    public bool TakesDrops
    {
        get;
        init;
    }

    /// <summary>Whether only a person can use it.</summary>
    public bool IsPersonOnly
    {
        get;
        init;
    }
}

/// <summary>A panel was built or used in a wrong way. The message says how, in words a person or an agent can act on.</summary>
public sealed class PanelException(string message) : Exception(message);
