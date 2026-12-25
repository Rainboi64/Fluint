//
// StageThing.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Immutable;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;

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
    /// <summary>
    ///     When it is loose, by which number it falls: all things with the same one are one piece. Null for what stands still, or goes where a script says. Then loose
    ///     things bump into it, and it does not give way.
    /// </summary>
    public int? FallsWith
    {
        get;
        init;
    }

    /// <summary>Whether it falls by itself.</summary>
    public bool IsLoose => FallsWith != null && !IsOnlyLook;

    /// <summary>It only looks different. What loose things meet, and what moves it, is still the <see cref="Owner" /> in the level.</summary>
    public bool IsOnlyLook
    {
        get;
        init;
    }

    /// <summary>
    ///     Whether it was above the ground when it was last put somewhere. The ground can come up over what stands still, and when that begins to fall, it belongs on top of it.
    /// </summary>
    public bool StoodAbove
    {
        get;
        init;
    }

    /// <summary>For a loose one: how fast the place of its <see cref="Pose" /> moves, in metres per second.</summary>
    public Vector3 Speed
    {
        get;
        private set;
    }

    /// <summary>For a loose one: the axis it turns about, as long as it is fast, in radians per second.</summary>
    public Vector3 Turning
    {
        get;
        private set;
    }

    /// <summary>For a loose one: it has come to rest, and nothing is calculated for it until something touches it.</summary>
    public bool IsAsleep
    {
        get;
        private set;
    }

    /// <summary>Where it is now.</summary>
    public Pose Pose
    {
        get;
        private set;
    } = Pose.Identity;

    /// <summary>Goes up when it has moved, or moves in another way than before.</summary>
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

    /// <summary>Says where it is now and how it moves. Only for the <see cref="IMover" /> that lets it fall, and for whoever makes it.</summary>
    public StageThing Fall(Pose pose, Vector3 speed, Vector3 turning, bool isAsleep = false)
    {
        // Exactly, because a very slow one still moves.
        if (!Exact.Same(speed, Speed) || !Exact.Same(turning, Turning) || isAsleep != IsAsleep)
        {
            (Speed, Turning, IsAsleep) = (speed, turning, isAsleep);
            Version++;
        }

        return MoveTo(pose);
    }
}
