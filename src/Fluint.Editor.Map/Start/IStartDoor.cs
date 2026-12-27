//
// IStartDoor.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using Fluint.Layer.Graphics.API;

namespace Fluint.Editor.Map.Start;

/// <summary>Where the projects of the person are, for the start screen: in folders of a computer, or on the shelf of a page.</summary>
internal interface IStartDoor
{
    /// <summary>What was open last, newest first.</summary>
    IReadOnlyList<StartEntry> Last
    {
        get;
    }

    /// <summary>What there is to play with, in the order it is shown. Also what is hidden.</summary>
    IReadOnlyList<StartEntry> Samples
    {
        get;
    }

    /// <summary>What does not work now, for the person, or null.</summary>
    string? Problem
    {
        get;
    }

    /// <summary>A small picture, or null as long as there is none.</summary>
    TextureView? PictureOf(StartEntry entry);

    /// <summary>Begins an empty level. What is open is not lost.</summary>
    void New();

    /// <summary>Lets the person choose what to open.</summary>
    void Choose();

    /// <summary>Opens one of <see cref="Last" />, or a copy of one of <see cref="Samples" />. What is open is not lost.</summary>
    /// <remarks>It may come a little later.</remarks>
    void Open(StartEntry entry);

    /// <summary>Once per frame, also while the start screen is not shown.</summary>
    /// <param name="isSeen">Whether the level can be seen now, with nothing over it.</param>
    /// <exception cref="Fluint.Layer.Levels.LevelEditException">What comes later than it was asked for cannot be opened.</exception>
    void Follow(bool isSeen);
}

/// <param name="Id">Unique among all entries.</param>
/// <param name="Title">What it is called.</param>
/// <param name="IsSample">Whether it is something to play with.</param>
/// <param name="Changed">When it was open or changed last.</param>
internal sealed record StartEntry(string Id, string Title, bool IsSample, DateTime? Changed = null)
{
    /// <summary>Why it cannot be opened now, or null.</summary>
    public string? Problem
    {
        get;
        init;
    }

    /// <summary>A word or two that tell it apart, when another one has the same name.</summary>
    public string? Where
    {
        get;
        init;
    }

    /// <summary>Where exactly it is.</summary>
    public string? Hint
    {
        get;
        init;
    }

    /// <summary>Whether it has no card on the screen, and is only opened by something else.</summary>
    public bool IsHidden
    {
        get;
        init;
    }

    /// <summary>What the door knows it by.</summary>
    public object? Key
    {
        get;
        init;
    }
}
