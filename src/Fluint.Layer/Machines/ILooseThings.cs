//
// ILooseThings.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;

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

    /// <summary>Holds a loose thing by one point, as with a hand, and pulls it to a place while time goes on. Call it again to pull it elsewhere.</summary>
    /// <param name="document">The level. It has to be running.</param>
    /// <param name="entity">An object in the thing.</param>
    /// <param name="point">Where it is held, in the world as it is shown now. Only counts when the thing was not held before.</param>
    /// <param name="target">Where that point should go.</param>
    /// <returns>False when it is not a loose thing that moves.</returns>
    bool Hold(LevelDocument document, Entity entity, Vector3 point, Vector3 target);

    /// <summary>Lets go of what is held. It flies on with the speed it has.</summary>
    void LetGo(LevelDocument document);
}

/// <summary>The loose things of a level.</summary>
/// <param name="Things">How many there are.</param>
/// <param name="Awake">How many of them are not lying still. None while the level is stopped.</param>
/// <param name="Problems">What does not work.</param>
public sealed record LooseReport(int Things, int Awake, IReadOnlyList<LooseProblem> Problems);

/// <summary>Something about a loose thing that does not work or is not exact.</summary>
/// <param name="Code">Always the same for the same kind of problem: <c>no_volume</c>, <c>rough_shape</c>, <c>joint_on_loose</c>.</param>
/// <param name="Message">As a sentence.</param>
/// <param name="Thing">The object or group it is about.</param>
public sealed record LooseProblem(string Code, string Message, StableId Thing);
