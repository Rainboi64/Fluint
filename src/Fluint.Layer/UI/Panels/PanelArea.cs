//
// PanelArea.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Fluint.Layer.UI.Panels;

/// <summary>A part of the window with panels in it: either some of them behind each other, or two parts side by side.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(PanelTabs), "tabs")]
[JsonDerivedType(typeof(PanelSplit), "split")]
public abstract record PanelArea;

/// <summary>Panels behind each other, with a tab for each.</summary>
/// <param name="Panels">The ids of the panels, from left to right.</param>
/// <param name="Front">The one that can be seen. The first when it is null.</param>
public sealed record PanelTabs(IReadOnlyList<string> Panels, string? Front = null) : PanelArea;

/// <summary>Two parts with a border between them that the person can move.</summary>
/// <param name="Direction">Whether they are side by side or one below the other.</param>
/// <param name="Share">How much of the space the first one has, between 0 and 1.</param>
/// <param name="First">The left or upper part.</param>
/// <param name="Second">The right or lower part.</param>
public sealed record PanelSplit(PanelDirection Direction, float Share, PanelArea First, PanelArea Second) : PanelArea;

public enum PanelDirection
{
    /// <summary>Left and right.</summary>
    Across,

    /// <summary>Above and below.</summary>
    Down
}

/// <summary>Where all panels are. This is data: it can be saved, compared, written by hand and read by an agent.</summary>
/// <param name="Main">The space between tool bar and status bar. Null when no panel is there.</param>
public sealed record PanelArrangement(PanelArea? Main)
{
    /// <summary>Panels in windows of their own above the others.</summary>
    public IReadOnlyList<PanelFloating> Floating
    {
        get;
        init;
    } = [];

    /// <summary>Where closed panels were, so that they open there again.</summary>
    public IReadOnlyDictionary<string, PanelSpot> Closed
    {
        get;
        init;
    } = new Dictionary<string, PanelSpot>();

    /// <summary>What had to go for a panel that is open now, by its id, so that closing it brings that back. See <see cref="IPanelLayout.OpenBeside" />.</summary>
    public IReadOnlyDictionary<string, PanelInstead> Instead
    {
        get;
        init;
    } = new Dictionary<string, PanelInstead>();

    /// <summary>What was chosen for a copy of a panel, by its id: which direction a view has, for example. The panel knows what it means.</summary>
    public IReadOnlyDictionary<string, JsonElement> States
    {
        get;
        init;
    } = new Dictionary<string, JsonElement>();

    /// <summary>
    ///     What copies had noted when this was saved, by id, such as where a camera was. While the arrangement is on the screen,
    ///     <see cref="IPanelLayout.NoteOf" /> has the newest.
    /// </summary>
    public IReadOnlyDictionary<string, JsonElement> Notes
    {
        get;
        init;
    } = new Dictionary<string, JsonElement>();

    /// <summary>
    ///     Panels that are not views but have a place among them, because somebody chose to see them there. The part of the window that
    ///     belongs to the views includes them.
    /// </summary>
    public IReadOnlyList<string> AmongViews
    {
        get;
        init;
    } = [];
}

/// <summary>The part of an arrangement whose place a panel took for a while.</summary>
/// <param name="View">The view that stayed beside the panel.</param>
/// <param name="Area">That part as it was before.</param>
public sealed record PanelInstead(string View, PanelArea Area);

/// <param name="Area">What is in the window.</param>
/// <param name="X">In points from the left edge of the space for panels.</param>
/// <param name="Y">In points from its upper edge.</param>
/// <param name="Width">In points.</param>
/// <param name="Height">In points.</param>
public sealed record PanelFloating(PanelArea Area, float X, float Y, float Width, float Height);

/// <summary>A place described by its neighbours.</summary>
/// <param name="Side">On which side of them.</param>
/// <param name="Beside">The panels next to it. Null for all of them.</param>
/// <param name="Share">How much of the space the place has, between 0 and 1.</param>
public sealed record PanelSpot(PanelSide Side, IReadOnlyList<string>? Beside = null, float Share = 0.5f);

public enum PanelSide
{
    Left,
    Right,
    Above,
    Below,

    /// <summary>Behind the same tabs as the other panel.</summary>
    Tab,

    /// <summary>In a window of its own.</summary>
    Float
}
