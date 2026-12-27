//
// WheelSlice.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using Fluint.Layer.Input;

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

/// <summary>One thing to do on the <see cref="IWheel" />: on the ring itself, or behind another one.</summary>
/// <remarks>
///     <para>
///         The hand learns where things are, so the same thing always has the same place and the same letter, whatever is selected. A place with nothing that
///         fits stays empty.
///     </para>
///     <para>
///         Give it either a <see cref="Place" /> or the id of the slice that it is <see cref="Behind" />. That can be one of another module. A slice that others are
///         behind and that does something itself is there once more in their middle, so nothing has to be declared twice.
///     </para>
/// </remarks>
/// <param name="Id">Unique on the wheel and never translated.</param>
/// <param name="Title">One short word, or two. In the language of the person.</param>
/// <param name="Letter">
///     The key that chooses it while the wheel is open, a letter or a digit. No two alike in one ring. When a key does the same without the wheel, take that one if it
///     is free. A person can choose another one: the key binding is called <c>wheel.</c> and then the id.
/// </param>
/// <param name="Run">
///     Does it: the same as its key, its menu or its command. Called on the main thread after all panels were drawn. When it changes a level, that is
///     one undo step as usual. Null when it is only there for what is behind it.
/// </param>
public sealed record WheelSlice(string Id, string Title, Key Letter, Action? Run)
{
    /// <summary>Where on the ring it is. Null when it is behind another one.</summary>
    public WheelPlace? Place
    {
        get;
        init;
    }

    /// <summary>
    ///     Whether it stands below the ring and takes no place there, because it is not about what fits now: how a view looks, for example. Its <see cref="Place" /> then
    ///     says to which side what is behind it opens. Its letter is one of the first ring.
    /// </summary>
    public bool IsAside
    {
        get;
        init;
    }

    /// <summary>The id of the slice on the ring that it is behind. They stand there in the order in which they were given.</summary>
    public string? Behind
    {
        get;
        init;
    }

    /// <summary>Behind another one: whether it is used most. It is straight on then, so that a long flick finds it. Without any it is the one in the middle.</summary>
    public bool IsUsual
    {
        get;
        init;
    }

    /// <summary>For one of several values, such as a material or a number: whether it is what is set now. Null for everything else.</summary>
    public bool? IsSet
    {
        get;
        init;
    }

    /// <summary>The name of the key binding that does the same without the wheel, such as <c>map.move</c>. Null when there is none.</summary>
    public string? Action
    {
        get;
        init;
    }

    /// <summary>The keys that do the same without the wheel, as a person reads them. It comes from <see cref="Action" /> by itself.</summary>
    public string? Shortcut
    {
        get;
        init;
    }

    /// <summary>What else somebody might call it, for the search: a few words with spaces between, in the language of the person.</summary>
    public string? OtherWords
    {
        get;
        init;
    }

    /// <summary>Why it cannot be done now, in a short sentence. It then keeps its place, and choosing it only says this. Null when it can.</summary>
    public string? Problem
    {
        get;
        init;
    }
}
