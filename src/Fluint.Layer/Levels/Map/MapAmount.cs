//
// MapAmount.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Levels.Map;

/// <summary>
///     An operation with one number that follows the mouse, such as how far a face is pulled out or how wide a rim is.
///     Give it to <see cref="IMapContext.BeginAmount" />.
/// </summary>
public sealed record MapAmount
{
    /// <summary>What to call the undo step, for example <c>extrude faces</c>.</summary>
    public required string Label
    {
        get;
        init;
    }

    /// <summary>
    ///     The operation for a number in metres: a typed request, or its JSON as a string. It always starts from the level as
    ///     it was at the beginning. It is not asked for 0, which means "as it was". Null when it cannot be done; then say why with
    ///     <see cref="IMapContext.Say" />.
    /// </summary>
    public required Func<float, object?> Request
    {
        get;
        init;
    }

    /// <summary>
    ///     The direction, of length 1, in which the mouse makes the number larger; against it the number is negative. Null when
    ///     there is none: then it is how far the mouse has gone, whichever way.
    /// </summary>
    public Vector3? Along
    {
        get;
        init;
    }

    /// <summary>
    ///     Where the thing is. It says how long a metre is on the screen, and when <see cref="Along" /> is one of the axes, this
    ///     point moved by the number is on the grid.
    /// </summary>
    public required Vector3 Origin
    {
        get;
        init;
    }

    /// <summary>
    ///     The number to begin with where the view looks along <see cref="Along" />, so that there is something to see. There the
    ///     mouse then changes nothing, only scrolling and digits do. When null it begins at 0, and up on the screen is more.
    /// </summary>
    public float? Start
    {
        get;
        init;
    }

    /// <summary>
    ///     The number never goes below this, however it is given. Null for no limit. It is asked for on every frame, because it can depend on
    ///     <see cref="Counts" />.
    /// </summary>
    public Func<float>? Least
    {
        get;
        init;
    }

    /// <summary>The number never goes above this. Null for no limit.</summary>
    public float? Most
    {
        get;
        init;
    }

    /// <summary>What to write beside the mouse for a number, when that is more than its length in metres.</summary>
    public Func<float, string>? Text
    {
        get;
        init;
    }

    /// <summary>
    ///     The mouse button is held while the number changes, and letting it go is what a click is otherwise. The view then cannot be moved meanwhile.
    /// </summary>
    public bool IsDrag
    {
        get;
        init;
    }

    /// <summary>Whether <see cref="Request" /> is asked for 0 too, because something is there then as well.</summary>
    public bool CountsZero
    {
        get;
        init;
    }

    /// <summary>For the line at the bottom: what more and less mean here. When null it says that in general words.</summary>
    public string? Hint
    {
        get;
        init;
    }

    /// <summary>What else can be changed meanwhile, by scrolling and with digits. Null when there is nothing.</summary>
    public IMapCounts? Counts
    {
        get;
        init;
    }

    /// <summary>Lines in the world that are shown meanwhile, such as the outline that is pulled up.</summary>
    public IReadOnlyList<(Vector3 From, Vector3 To)> Lines
    {
        get;
        init;
    } = [];
}
