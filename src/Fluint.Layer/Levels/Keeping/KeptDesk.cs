//
// KeptDesk.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;

namespace Fluint.Layer.Levels.Keeping;

/// <summary>Which copy belongs to which open level. Plain data, so that a new version of the module that keeps them goes on where the old one was. Ask <see cref="IKeptWork" />.</summary>
public sealed class KeptDesk
{
    public Dictionary<LevelDocument, KeptCopy> Copies
    {
        get;
    } = [];

    /// <summary>See <see cref="IKeptWork.Offers" />. Null before anybody has looked.</summary>
    public IReadOnlyList<KeptOffer>? Offers
    {
        get;
        set;
    }

    /// <summary>See <see cref="IKeptWork.ThrownAway" />.</summary>
    public IReadOnlyList<KeptOffer> ThrownAway
    {
        get;
        set;
    } = [];

    /// <summary>See <see cref="IKeptWork.Problem" />.</summary>
    public string? Problem
    {
        get;
        set;
    }

    /// <summary>See <see cref="IKeptWork.IsPutOff" />.</summary>
    public bool IsPutOff
    {
        get;
        set;
    }
}

/// <param name="Name">What it is called in <see cref="Storage.IKeptFiles" />.</param>
/// <param name="State">What is in it.</param>
/// <param name="Written">When, in universal time. Null while the first one is still being written.</param>
public sealed record KeptCopy(string Name, KeptState State, DateTime? Written);

/// <summary>Everything of a level that a copy has. When it is another one, the copy is old.</summary>
/// <param name="Revision">See <see cref="LevelDocument.Revision" />.</param>
/// <param name="Path">Its file.</param>
/// <param name="Fingerprint">Of that file.</param>
/// <param name="Folder">The project.</param>
public readonly record struct KeptState(long Revision, string? Path, string? Fingerprint, string Folder);
