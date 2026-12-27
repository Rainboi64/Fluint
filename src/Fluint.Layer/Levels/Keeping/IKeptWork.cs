//
// IKeptWork.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;

namespace Fluint.Layer.Levels.Keeping;

/// <summary>
///     Keeps a copy of every open level that is not saved, a moment after each change, and offers what was left behind when Fluint has ended unexpectedly. For the main
///     thread only.
/// </summary>
/// <remarks>
///     A kept copy is no save: the file of the level is never written, and the level still counts as not saved. The undo steps are not in it. The page of a browser has its
///     own way, so there is none of this there.
/// </remarks>
[Initialization(InitializationMethod.Singleton)]
public interface IKeptWork : IModule
{
    /// <summary>What was left behind by programs that have crashed, the last one first.</summary>
    IReadOnlyList<KeptOffer> Offers
    {
        get;
    }

    /// <summary>What was thrown away since Fluint was started, and can still be brought back.</summary>
    IReadOnlyList<KeptOffer> ThrownAway
    {
        get;
    }

    /// <summary>Whether the person has seen <see cref="Offers" /> and wants to hear of them the next time.</summary>
    bool IsPutOff
    {
        get;
    }

    /// <summary>What does not work now, in one sentence for the person, or null.</summary>
    string? Problem
    {
        get;
    }

    /// <summary>When the copy of an open level was written, in universal time, or null when there is none.</summary>
    DateTime? KeptAt(LevelDocument level);

    /// <summary>The person does not want to decide now. Everything stays where it is.</summary>
    void PutOff();

    /// <summary>Opens the levels as they were, in their project, instead of what is open. They have their own files and are not saved.</summary>
    /// <exception cref="LevelEditException">Something open is not saved, or nothing of it can be opened.</exception>
    void Open(KeptOffer offer);

    /// <summary>Takes an offer away. <see cref="BringBack" /> undoes that until Fluint is closed.</summary>
    /// <exception cref="LevelEditException">It is not there any more.</exception>
    void ThrowAway(KeptOffer offer);

    /// <summary>Offers again what was thrown away.</summary>
    /// <exception cref="LevelEditException">It is not there any more.</exception>
    void BringBack(KeptOffer offer);

    /// <summary>Looks whether something has to be kept now. Called for every frame by the module itself. Never throws.</summary>
    void Update();
}

/// <summary>What one program was working on when it ended, in one project.</summary>
/// <param name="Id">Unique among all.</param>
/// <param name="Folder">Of the project.</param>
/// <param name="Levels">Those that were not saved, the last one first. At least one.</param>
public sealed record KeptOffer(string Id, string Folder, IReadOnlyList<KeptLevel> Levels)
{
    /// <summary>When something was kept last, in universal time.</summary>
    public DateTime Changed => Levels[0].Changed;
}

/// <param name="Path">Its file in the project, or null when it was never saved.</param>
/// <param name="IsPrefab">Whether it is a prefab.</param>
/// <param name="Changed">When it was kept, in universal time.</param>
/// <param name="Size">Of the copy, in bytes.</param>
public sealed record KeptLevel(string? Path, bool IsPrefab, DateTime Changed, long Size);
