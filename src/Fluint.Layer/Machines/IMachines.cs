//
// IMachines.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Machines;

/// <summary>
///     Moves the parts of a level that are joined (<see cref="Joint" />), as exactly as a CAD program. Works without a window. All machines
///     of a level run together; <see cref="ILevelRunner" /> has Play and Stop. Nothing here ever changes the level: what moves is in <see cref="LevelDocument.Motion" />.
/// </summary>
/// <remarks>
///     <para>Angles are in degrees and speeds of hinges in turns per minute; sliders are in metres and metres per second.</para>
/// </remarks>
/// <example>
///     <code>
///         runner.RunTo(document, 10);                                  // Ten seconds, as fast as the computer can.
///         var angle = machines.Read(document, crank).Value;            // In degrees.
///         machines.SetSpeed(document, crank, 30);                      // Until it is stopped; the level still says 60.
///         runner.Stop(document);                                       // Everything is back in its place.
///     </code>
/// </example>
[Initialization(InitializationMethod.Singleton)]
public interface IMachines : IModule, IMover
{
    /// <summary>All joints with what they do now, and everything that is wrong with them.</summary>
    MachineReport Inspect(LevelDocument document);

    /// <summary>What one joint does now. While the level is stopped, everything is at 0.</summary>
    /// <exception cref="LevelEditException">It is not a joint.</exception>
    JointReading Read(LevelDocument document, StableId joint);

    /// <summary>Gives a motor another speed until the level is stopped, without changing the level. This is for programs that steer a machine.</summary>
    /// <param name="document">The level.</param>
    /// <param name="joint">A hinge or a slider. It needs no motor of its own.</param>
    /// <param name="speed">Null goes back to what the level says.</param>
    void SetSpeed(LevelDocument document, StableId joint, double? speed);

    /// <summary>Turns a hinge to an angle, or moves a slider to a place, and everything that is joined goes along. The motors let go meanwhile.</summary>
    /// <returns>Whether it got there, or what is in the way.</returns>
    MoveResult Drive(LevelDocument document, StableId joint, double value);

    /// <summary>Pulls a part by one point, as with a hand. It goes as near to the target as the joints allow, and everything that is joined goes along.</summary>
    /// <param name="document">The level.</param>
    /// <param name="entity">An object in the part.</param>
    /// <param name="point">Where it is held, in the world as it is shown now.</param>
    /// <param name="target">Where that point should go.</param>
    MoveResult Drag(LevelDocument document, Entity entity, Vector3 point, Vector3 target);

    /// <summary>Parts that are inside each other where they are now, but are not at rest. The largest first.</summary>
    IReadOnlyList<PartOverlap> Overlaps(LevelDocument document);
}

/// <summary>All machines of a level.</summary>
/// <param name="State">See <see cref="LevelMotion.State" />.</param>
/// <param name="Time">In seconds.</param>
/// <param name="Parts">How many parts can move.</param>
/// <param name="Freedom">In how many ways they can move independently of each other. 1 is a machine that one motor moves completely.</param>
/// <param name="Joints">All joints, oldest first.</param>
/// <param name="Problems">What is wrong.</param>
public sealed record MachineReport(MotionState State, double Time, int Parts, int Freedom, IReadOnlyList<JointReading> Joints, IReadOnlyList<MachineProblem> Problems)
{
    /// <summary>See <see cref="LevelMotion.Message" />.</summary>
    public string? Message
    {
        get;
        init;
    }
}

/// <summary>One joint.</summary>
/// <param name="Id">Its id, which never changes.</param>
/// <param name="Name">Its name.</param>
/// <param name="Kind">How the two are joined.</param>
/// <param name="Part">The name of what moves.</param>
/// <param name="On">The name of what it moves on, or null for the level.</param>
/// <param name="Value">Degrees of a hinge or metres of a slider since it stood still. Null for the other kinds.</param>
/// <param name="Speed">Turns per minute or metres per second at this moment.</param>
/// <param name="Motor">The speed of its motor, or null when it has none.</param>
public sealed record JointReading(StableId Id, string Name, JointKind Kind, string Part, string? On, double? Value, double? Speed, double? Motor);

/// <summary>Something that is wrong with a machine.</summary>
/// <param name="Code">Always the same for the same kind of problem: <c>missing_part</c>, <c>same_part</c>, <c>nothing_holds</c>, <c>locked</c>, <c>gears_apart</c>, <c>gear_axes</c>.</param>
/// <param name="Message">As a sentence.</param>
/// <param name="Joints">The joints it is about.</param>
public sealed record MachineProblem(string Code, string Message, IReadOnlyList<StableId> Joints);

/// <summary>What became of moving something by hand.</summary>
/// <param name="Arrived">Whether it got to where it should go.</param>
/// <param name="Reason">What was in the way, or null.</param>
public sealed record MoveResult(bool Arrived, string? Reason = null);

/// <summary>Two parts that are inside each other.</summary>
/// <param name="First">The name of an object in one part.</param>
/// <param name="Second">The name of an object in the other.</param>
/// <param name="Volume">What they share, in cubic metres.</param>
/// <param name="At">The middle of that.</param>
public sealed record PartOverlap(string First, string Second, double Volume, Vector3 At);
