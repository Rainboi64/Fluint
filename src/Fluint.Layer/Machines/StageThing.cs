//
// StageThing.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Immutable;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;

namespace Fluint.Layer.Machines;

/// <summary>
///     Something that is only there while the level runs, or that looks different then: what a script has made, a part of a copy of a prefab that moves
///     by itself, a block with another material. It is drawn like an object, but it is not in the level.
/// </summary>
/// <param name="Number">The number that whoever runs the level gave it. Unique among the things.</param>
/// <param name="Owner">The object of the level that it is or belongs to, which is selected when somebody clicks on it. Null for something new.</param>
/// <param name="Name">For people.</param>
/// <param name="Pieces">What it consists of, relative to <see cref="Pose" />. It never changes: something that looks different is another thing with the same number.</param>
public sealed record StageThing(int Number, Entity? Owner, string Name, ImmutableArray<LevelPiece> Pieces)
{
    /// <summary>Where it is now.</summary>
    public Pose Pose
    {
        get;
        private set;
    } = Pose.Identity;

    /// <summary>Goes up when it has moved.</summary>
    public long Version
    {
        get;
        private set;
    }

    /// <summary>Says where it is now. Only for the <see cref="IMover" /> whose thing it is.</summary>
    public StageThing MoveTo(Pose pose)
    {
        if (pose != Pose)
        {
            Pose = pose;
            Version++;
        }

        return this;
    }
}
