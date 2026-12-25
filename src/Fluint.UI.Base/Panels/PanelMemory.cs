//
// PanelMemory.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using Fluint.Layer.Input;
using Fluint.Layer.UI.Panels;
using Fluint.UI.Base.Panels.Nodes;

namespace Fluint.UI.Base.Panels;

/// <summary>What a panel on the screen has to know from one frame to the next, apart from what ImGui remembers itself.</summary>
internal sealed class PanelMemory
{
    private readonly Dictionary<string, string> _reasons = new(StringComparer.Ordinal);

    /// <summary>How wide the longest label was in the last frame. All fields begin behind it.</summary>
    public float LabelWidth
    {
        get;
        set;
    }

    /// <summary>The same for this frame, so far.</summary>
    public float WidestLabel
    {
        get;
        set;
    }

    /// <summary>The control that is, or was last, dragged.</summary>
    public string? Drag
    {
        get;
        private set;
    }

    /// <summary>The value it had then.</summary>
    public double DragStart
    {
        get;
        private set;
    }

    /// <summary>Whether this drag has changed anything yet.</summary>
    public bool HasReported
    {
        get;
        private set;
    }

    /// <summary>How high the part below a scrolling part was in the last frame, by the id of the scrolling part.</summary>
    public Dictionary<string, float> HeightBelow
    {
        get;
    } = new(StringComparer.Ordinal);

    /// <summary>The field that gets the keyboard back on the next frame.</summary>
    public string? Refocus
    {
        get;
        set;
    }

    /// <summary>The search field that had the keyboard in the last frame.</summary>
    public string? Typing
    {
        get;
        set;
    }

    /// <summary>The field for a number that the person is typing into.</summary>
    public string? Entry
    {
        get;
        set;
    }

    /// <summary>The canvases with other controls on them, which the mouse has to find first.</summary>
    public HashSet<string> Covered
    {
        get;
    } = new(StringComparer.Ordinal);

    /// <summary>The drawings of boxes, by their ids.</summary>
    public Dictionary<string, NodeBoard> Boards
    {
        get;
    } = new(StringComparer.Ordinal);

    /// <summary>What was typed into the menu that is open.</summary>
    public string Search
    {
        get;
        set;
    } = "";

    /// <summary>The canvas on which a mouse button went down, and which one, until it comes up.</summary>
    public (string Canvas, MouseButton Button)? CanvasPress
    {
        get;
        set;
    }

    /// <summary>What the panel has in the menu of its place in this frame.</summary>
    public PlaceLines? Place
    {
        get;
        set;
    }

    /// <summary>The line of it that was chosen, until the panel asks.</summary>
    public string? PlaceChoice
    {
        get;
        set;
    }

    public void BeginDrag(string control, double value)
    {
        (Drag, DragStart, HasReported) = (control, value, false);
    }

    /// <summary>The drag has changed the value. Returns whether it had before.</summary>
    public bool Report(string control)
    {
        var isContinuing = Drag == control && HasReported;
        HasReported = Drag == control;
        return isContinuing;
    }

    /// <summary>Whether a list has another reason to scroll than the last time it was asked.</summary>
    public bool IsNewReason(string list, string reason)
    {
        var isNew = _reasons.GetValueOrDefault(list) != reason;
        _reasons[list] = reason;
        return isNew;
    }
}

/// <param name="Title">See <see cref="IPanelUi.PlaceMenu" />.</param>
/// <param name="Opens">Whether the panel wants it open now.</param>
/// <param name="Items">Asked for only while the menu is open.</param>
internal sealed record PlaceLines(string Title, bool Opens, Func<IReadOnlyList<PanelMenuItem>> Items);
