//
// IJointFinder.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Layer.Machines;

/// <summary>
///     Finds out how something would move: around or along which axis, and on what it sits. So that a person needs one click, and an agent only the
///     name of the part.
/// </summary>
[Initialization(InitializationMethod.Singleton)]
public interface IJointFinder : IModule
{
    /// <summary>What somebody most likely means. Null when the object has no form, or cannot move this way.</summary>
    /// <param name="document">The level, which stays as it is.</param>
    /// <param name="question">What is known already. What is given is never replaced by a guess.</param>
    JointGuess? Find(LevelDocument document, JointQuestion question);
}

/// <summary>What is known about a joint before it is made.</summary>
/// <param name="Object">What somebody points at or names.</param>
public sealed record JointQuestion(Entity Object)
{
    /// <summary>A hinge or a slider. Null for whichever fits the form of the part.</summary>
    public JointKind? Kind
    {
        get;
        init;
    }

    /// <summary>The object is the part. Otherwise it may be one of the groups around it.</summary>
    public bool IsPart
    {
        get;
        init;
    }

    /// <summary>The round edge that somebody points at.</summary>
    public RoundEdge? Round
    {
        get;
        init;
    }

    /// <summary>Where the mouse is on the object.</summary>
    public Double3? Near
    {
        get;
        init;
    }

    /// <summary>The direction of the axis.</summary>
    public Double3? Axis
    {
        get;
        init;
    }

    /// <summary>What it sits on.</summary>
    public Entity? On
    {
        get;
        init;
    }

    /// <summary>Something that it touches and does not sit on, such as the cam that pushes it. The rest of its group does not count either.</summary>
    public Entity? Except
    {
        get;
        init;
    }

    /// <summary>It sits on the level and on no part.</summary>
    public bool IsOnLevel
    {
        get;
        init;
    }
}

/// <summary>What was found.</summary>
/// <param name="Part">What moves.</param>
/// <param name="Kind">A hinge or a slider, or that of the joint it has.</param>
/// <param name="At">A point on the axis.</param>
/// <param name="Axis">With length 1.</param>
/// <param name="On">What it moves on. Null for the level.</param>
public sealed record JointGuess(Entity Part, JointKind Kind, Double3 At, Double3 Axis, Entity? On)
{
    /// <summary>The joint that already moves the part. Then the rest is as this joint has it.</summary>
    public Entity? Joint
    {
        get;
        init;
    }

    /// <summary>What it could sit on just as well, where that would move differently. Whoever asks should ask back then.</summary>
    public IReadOnlyList<Entity> Others
    {
        get;
        init;
    } = [];

    public bool IsSure => Others.Count == 0;
}
