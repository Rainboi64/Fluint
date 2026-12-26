//
// StageChange.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Playing;

/// <summary>What has become of one object while the level plays: it is new, or it is not as the level says. Whoever keeps a run writes these into the level.</summary>
/// <param name="Name">What it is called while the level plays.</param>
/// <param name="Of">The object of the level. Null for something new.</param>
public sealed record StageChange(string Name, Entity? Of)
{
    /// <summary>It is not there any more.</summary>
    public bool IsGone
    {
        get;
        init;
    }

    /// <summary>Where the object is now: its <see cref="Pose" />, as the level would say it. Null when it was not moved from here, but perhaps by a joint, or because it is loose.</summary>
    public Pose? Place
    {
        get;
        init;
    }

    /// <summary>For something new: of which prefab it is a copy. Otherwise empty.</summary>
    public string Prefab
    {
        get;
        init;
    } = "";

    /// <summary>For something new that is no copy: what it looks like, relative to <see cref="Place" />.</summary>
    public LevelPiece? Piece
    {
        get;
        init;
    }

    /// <summary>For a block of the level: what all of it is made of now. Null when that is as before.</summary>
    public string? Material
    {
        get;
        init;
    }

    /// <summary>What it means to the game now; with an empty name nothing any more. Null when that is as before, or as the prefab says.</summary>
    public EntityClass? Role
    {
        get;
        init;
    }

    /// <summary>How much larger it is than the level says, along its own axes. Null when that is as before.</summary>
    public Vector3? Factor
    {
        get;
        init;
    }

    /// <summary>Whether it is hidden now. Null when that is as before.</summary>
    public bool? IsHidden
    {
        get;
        init;
    }

    /// <summary>The components that are other than the level says, such as a motor that got another speed. Without a value it does not have it any more.</summary>
    public IReadOnlyList<(Type Type, object? Value)> Parts
    {
        get;
        init;
    } = [];

    /// <summary>For something new: who made it, as said to <see cref="IPlayStage.From" />.</summary>
    public string By
    {
        get;
        init;
    } = "";

    /// <summary>
    ///     For a copy: something in it has another place or look than the prefab says. A copy in a level cannot say that. <see cref="Place" /> is where most of it is.
    /// </summary>
    public bool IsOtherInside
    {
        get;
        init;
    }

    /// <summary>For something new: whether it is loose, and by which number it falls. All with the same one are one piece.</summary>
    public int? FallsWith
    {
        get;
        init;
    }

    /// <summary>
    ///     For a piece of a copy that fell apart: that copy. Nobody puts it together again, so its pieces are blocks of their own from then on. When it was in the
    ///     level, it is also among the changes, as gone.
    /// </summary>
    public StageChange? Whole
    {
        get;
        init;
    }

    /// <summary>For such a piece: the name of the group that it was in inside the prefab, or empty.</summary>
    public string Group
    {
        get;
        init;
    } = "";

    /// <summary>Whether a level can say what is different about it.</summary>
    public bool CanKeep => IsGone || Of == null || Place != null || Material != null || Role != null || Factor != null || IsHidden != null || Parts.Count > 0;
}
