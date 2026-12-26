//
// IMachines.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using System.Threading;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Machines;

/// <summary>
///     Moves the parts of a level that are joined (<see cref="Joint" />), as exactly as a CAD program. Works without a window. All machines
///     of a level run together; <see cref="ILevelRunner" /> has Play and Stop. Nothing here ever changes the level: what moves is in <see cref="LevelDocument.Motion" />.
/// </summary>
/// <remarks>
///     <para>Angles are in degrees and speeds of hinges in turns per minute; sliders are in metres and metres per second.</para>
///     <para>
///         A machine, which is everything that is joined with each other, feels its weight as soon as one of its parts is marked as <see cref="Loose" /> or one of its
///         motors has a strongest force or one of its joints a <see cref="JointSpring" />. Then all joints in it that no motor moves give way to it. All other machines only move as their motors say, and nothing
///         holds them back.
///     </para>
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

    /// <summary>Lets a motor go to a place and hold it, until the level is stopped. Nothing is changed when it goes there already, so it can be said again and again.</summary>
    /// <param name="document">The level.</param>
    /// <param name="joint">A hinge or a slider. Without a motor of its own it goes there at a usual speed.</param>
    /// <param name="place">Degrees or metres, counted from where it is at rest. Null goes back to what the level says.</param>
    void SetPlace(LevelDocument document, StableId joint, double? place);

    /// <summary>Changes the friction in a joint until the level is stopped, as a brake does. It only matters where the machine feels its weight.</summary>
    /// <param name="document">The level.</param>
    /// <param name="joint">A hinge or a slider.</param>
    /// <param name="friction">N·m for a hinge, N for a slider. Null goes back to what the level says.</param>
    void SetFriction(LevelDocument document, StableId joint, double? friction);

    /// <summary>
    ///     Turns a hinge to an angle, or moves a slider to a place, and everything that is joined goes along. It is an exact place and has no speed, so time stands still
    ///     afterwards. To push a machine that goes on, use <see cref="ILevelHand" />.
    /// </summary>
    /// <returns>Whether it got there, or what is in the way.</returns>
    MoveResult Drive(LevelDocument document, StableId joint, double value);

    /// <summary>
    ///     Moves a part by one point while time stands still, and pauses it if it does not. The part goes as near to the target as the joints allow, and everything that is
    ///     joined goes along. <see cref="ILevelHand" /> pulls while time goes on.
    /// </summary>
    /// <param name="document">The level.</param>
    /// <param name="entity">An object in the part.</param>
    /// <param name="point">Where it is held, in the world as it is shown now.</param>
    /// <param name="target">Where that point should go.</param>
    MoveResult Drag(LevelDocument document, Entity entity, Vector3 point, Vector3 target);

    /// <summary>
    ///     Moves the parts that feel their weight by one of the <see cref="LevelMotion.PartsOfStep" /> parts of a step, together with the loose things that touch
    ///     them, so that both feel each other at once. Only for the <see cref="ILooseThings" />, between <see cref="IMover.Step" /> and <see cref="IMover.Finish" />.
    /// </summary>
    /// <param name="document">The level.</param>
    /// <param name="touching">What touches them, and what touches that. The speeds and the pushes in it are changed.</param>
    /// <returns>Why time cannot go on, as a sentence, or null.</returns>
    string? StepTogether(LevelDocument document, Touching touching);

    /// <summary>Parts that are inside each other where they are now, but are not at rest. The largest first.</summary>
    /// <remarks>In a large machine this takes long. Ask about a <see cref="LevelDocument.CopyToRead" /> on another thread then.</remarks>
    /// <exception cref="System.OperationCanceledException"><paramref name="stop" /> was cancelled.</exception>
    IReadOnlyList<PartOverlap> Overlaps(LevelDocument document, CancellationToken stop = default);

    /// <summary>What the air does now to all that joints carry, for whoever shows it. Nothing while the level is stopped or has no air.</summary>
    /// <param name="document">The level.</param>
    /// <param name="touches">They are added here.</param>
    void AirOn(LevelDocument document, ICollection<AirTouch> touches);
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

    /// <summary>How many machines nothing joins to the level, so that they fall and roll as a whole. What carries them is marked as <see cref="Loose" />.</summary>
    public int Free
    {
        get;
        init;
    }

    /// <summary>How many of those have not come to rest. None while the level is stopped.</summary>
    public int Awake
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
public sealed record JointReading(StableId Id, string Name, JointKind Kind, string Part, string? On, double? Value, double? Speed, double? Motor)
{
    /// <summary>Whether it is in a machine that feels its weight, see <see cref="IMachines" />.</summary>
    public bool FeelsWeight
    {
        get;
        init;
    }

    /// <summary>The most that its motor can give, in <see cref="ForceUnit" />, or null when that is as much as it takes.</summary>
    public double? Strongest
    {
        get;
        init;
    }

    /// <summary>Where its motor goes to and stays, in degrees or metres, or null when it goes on and on.</summary>
    public double? GoesTo
    {
        get;
        init;
    }

    /// <summary>The friction in it at this moment, in <see cref="ForceUnit" />, or null without any.</summary>
    public double? Friction
    {
        get;
        init;
    }

    /// <summary>What its motor gives at this moment, in <see cref="ForceUnit" />. Null without a motor, and where the machine does not feel its weight.</summary>
    public double? MotorForce
    {
        get;
        init;
    }

    /// <summary>The most that its motor has given in this run.</summary>
    public double? MostMotorForce
    {
        get;
        init;
    }

    /// <summary>Above this speed its motor lets go, or null when it never does. See <see cref="Machines.Motor.LetsGo" />.</summary>
    public double? LetsGo
    {
        get;
        init;
    }

    /// <summary>Its motor has let go and does nothing any more.</summary>
    public bool HasLetGo
    {
        get;
        init;
    }

    /// <summary>What its spring gives where the joint is now, in <see cref="ForceUnit" />, positive in the direction of the joint. Null without a spring, and while the level is stopped.</summary>
    public double? SpringForce
    {
        get;
        init;
    }

    /// <summary>
    ///     Into how many parts its machine divides each step at the moment. <see cref="LevelMotion.PartsOfStep" />, or more when it is fast or has a stiff spring. Null where the
    ///     machine does not feel its weight.
    /// </summary>
    public int? PartsOfStep
    {
        get;
        init;
    }

    /// <summary>N·m for a hinge and N for a slider. Null for the other kinds.</summary>
    public string? ForceUnit
    {
        get;
        init;
    }

    /// <summary>For a cam: how far the part is away from the outline that it rides on, in metres. 0 while they touch. Null for the other kinds, and while the level is stopped.</summary>
    public double? Gap
    {
        get;
        init;
    }

    /// <summary>In newtons, see <see cref="JointForces.Load" />. Null where the machine does not feel its weight.</summary>
    public double? LoadInNewtons
    {
        get;
        init;
    }
}

/// <summary>Something that is wrong with a machine.</summary>
/// <param name="Code">Always the same for the same kind of problem: <c>missing_part</c>, <c>same_part</c>, <c>nothing_holds</c>, <c>locked</c>, <c>gears_apart</c>, <c>gear_axes</c>, <c>no_weight</c>, <c>too_fast</c>, <c>cam_axes</c>, <c>cam_outline</c>, <c>cam_apart</c>, <c>cam_inside</c>, <c>cam_returns</c>, <c>stands_still</c>.</param>
/// <param name="Message">As a sentence.</param>
/// <param name="Joints">The joints it is about.</param>
public sealed record MachineProblem(string Code, string Message, IReadOnlyList<StableId> Joints)
{
    /// <summary>The part it is about: where somebody has to look, and usually what has to change. None when that is the first joint.</summary>
    public StableId Part
    {
        get;
        init;
    }

    /// <summary>See <see cref="LevelFinding.Measured" />. For <c>gears_apart</c>: <c>distance</c> and <c>needed</c>, in metres. For <c>gear_teeth</c>: <c>teeth</c> there are.</summary>
    [JsonIgnore]
    public IReadOnlyDictionary<string, double> Measured
    {
        get;
        init;
    } = new Dictionary<string, double>();

    /// <summary>See <see cref="LevelFinding.Short" />.</summary>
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
