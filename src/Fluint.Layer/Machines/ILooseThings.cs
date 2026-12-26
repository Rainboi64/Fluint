//
// ILooseThings.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using System.Text.Json.Serialization;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Localization;

namespace Fluint.Layer.Machines;

/// <summary>
///     Lets everything that is marked as <see cref="Loose" /> fall and collide while the level runs. <see cref="ILevelRunner" /> has Play and Stop, and
///     <see cref="LevelMotion.Parts" /> says where the things are and how fast they move.
/// </summary>
/// <remarks>What joints move pushes loose things, and is pushed back where its machine feels its weight. Hidden things and triggers are left out: nothing falls on them.</remarks>
[Initialization(InitializationMethod.Singleton)]
public interface ILooseThings : IModule, IMover
{
    /// <summary>What is loose, and what about it does not work.</summary>
    LooseReport Inspect(LevelDocument document);

    /// <summary>What the air does now to all that falls, for whoever shows it. Nothing while the level is stopped or has no air.</summary>
    /// <param name="document">The level.</param>
    /// <param name="touches">They are added here.</param>
    void AirOn(LevelDocument document, ICollection<AirTouch> touches);
}

/// <summary>The loose things of a level.</summary>
/// <param name="Things">How many there are.</param>
/// <param name="Awake">How many of them are not lying still. None while the level is stopped.</param>
/// <param name="Problems">What does not work.</param>
public sealed record LooseReport(int Things, int Awake, IReadOnlyList<LooseProblem> Problems);

/// <summary>Something about a loose thing that does not work or is not exact.</summary>
/// <param name="Code">Always the same for the same kind of problem: <c>no_volume</c>, <c>rough_shape</c>, <c>partly_loose_repeat</c>, <c>repeat_in_pieces</c>.</param>
/// <param name="Message">As a sentence.</param>
/// <param name="Thing">The object or group it is about.</param>
public sealed record LooseProblem(string Code, string Message, StableId Thing)
{
    /// <summary>See <see cref="LevelFinding.Short" />. None where it is only not exact: that is no reason to interrupt somebody.</summary>
    [JsonIgnore]
    public LocalText? Short
    {
        get;
        init;
    }

    /// <summary>See <see cref="LevelFinding.Reason" />.</summary>
    [JsonIgnore]
    public LocalText? Reason
    {
        get;
        init;
    }
}
