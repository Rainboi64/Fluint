//
// WheelSlice.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;

namespace Fluint.Layer.UI.Panels;

/// <summary>Where on the <see cref="IWheel" /> something is, clockwise from the top.</summary>
public enum WheelPlace
{
    Up,
    UpRight,
    Right,
    DownRight,
    Down,
    DownLeft,
    Left,
    UpLeft
}

/// <summary>One thing to do on the <see cref="IWheel" />.</summary>
/// <remarks>
///     The hand learns where things are, so the same thing always has the same place, whatever is selected. A place with nothing that
///     fits stays empty.
/// </remarks>
/// <param name="Id">Unique on the wheel and never translated.</param>
/// <param name="Place">Where it is.</param>
/// <param name="Title">One short word, or two. In the language of the person.</param>
/// <param name="Run">
///     Does it: the same as its key, its menu or its command. Called on the main thread after all panels were drawn. When it changes a level, that is
///     one undo step as usual.
/// </param>
public sealed record WheelSlice(string Id, WheelPlace Place, string Title, Action Run)
{
    /// <summary>Why it cannot be done now, in a short sentence. It then keeps its place, and choosing it only says this. Null when it can.</summary>
    public string? Problem
    {
        get;
        init;
    }
}
