//
// MachineComponents.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using Fluint.Layer.Ecs;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Values;

namespace Fluint.Layer.Machines;

/// <summary>How two parts are joined.</summary>
public enum JointKind
{
    /// <summary>The part turns about the axis.</summary>
    Hinge,

    /// <summary>The part moves along the axis and does not turn.</summary>
    Slider,

    /// <summary>The part is held as it is.</summary>
    Fixed,

    /// <summary>Two gears turn in the exact ratio of their teeth. See <see cref="GearPair" />.</summary>
    Gears,

    /// <summary>A cable that is always tight runs from the part to the other one. See <see cref="Cable" />.</summary>
    Cable
}

/// <summary>
///     Joins two parts of a machine. A joint is an object of its own with a name. Its <see cref="Levels.Pose" /> says where it is: the
///     position is on the axis and the own Y axis is the direction of the axis.
/// </summary>
/// <remarks>
///     <para>A part is any object or group. It moves when a hinge, a slider or a fixed joint names it as <see cref="Part" />. All else stands still.</para>
///     <para>
///         A joint belongs to its part like a member to a group (<see cref="Levels.LevelDocument.GroupOf" />), so it is moved, copied and
///         deleted with it.
///     </para>
/// </remarks>
/// <param name="Kind">How they are joined.</param>
/// <param name="Part">What moves.</param>
/// <param name="On">What it moves on, which can move too. <see cref="StableId.None" /> for the level, which stands still.</param>
[Component("fluint.joint")]
public readonly record struct Joint(JointKind Kind, StableId Part, StableId On)
{
    /// <summary>Whether this kind says how a part moves. The others only say how the movements of two parts depend on each other.</summary>
    public bool Carries => Kind is JointKind.Hinge or JointKind.Slider or JointKind.Fixed;
}

/// <summary>How far a hinge or a slider goes, counted from where the part is while the machine stands still.</summary>
[Component("fluint.joint_limits")]
public readonly record struct JointLimits(
    [property: Value("The least it goes to: degrees for a hinge, metres for a slider.", Step = 1)] float Least,
    [property: Value("The most it goes to: degrees for a hinge, metres for a slider.", Step = 1)] float Most);

/// <summary>Moves a hinge or a slider while the machine runs.</summary>
/// <param name="Speed">Turns per minute for a hinge, metres per second for a slider. Negative for the other way.</param>
[Component("fluint.motor")]
public readonly record struct Motor(
    [property: Value("Turns per minute for a hinge, metres per second for a slider. Negative for the other way.", Step = 1)] float Speed);

/// <summary>The gears of a joint. The position of the joint is the middle of the part's gear.</summary>
/// <param name="Teeth">Of the part's gear.</param>
/// <param name="OnTeeth">Of the other gear.</param>
/// <param name="Inside">The other gear is a ring with its teeth inside, and the part's gear runs in it.</param>
/// <param name="Other">From the middle of the part's gear to that of the other one, along the joint's own axes.</param>
[Component("fluint.gears")]
public readonly record struct GearPair(
    [property: Value("How many teeth the part's gear has.", Min = 1, Step = 1)] int Teeth,
    [property: Value("How many teeth the other gear has.", Min = 1, Step = 1)] int OnTeeth,
    [property: Value("The other gear is a ring with its teeth inside.")] bool Inside,
    Vector3 Other);

/// <summary>
///     One straight piece of a cable, from the part to the other one. At each end is a wheel that the cable lies on without slipping, or a
///     point that it is tied to. The position of the joint is the middle of the part's wheel, or that point.
/// </summary>
/// <param name="Radius">
///     Of the part's wheel, up to the middle of the cable, or 0 when it is tied. Positive when the middle of the wheel is on the left of
///     the cable: looked at with the axis pointing at you, along the cable from the part to the other one.
/// </param>
/// <param name="OnRadius">The same for the other end.</param>
/// <param name="Other">From the position of the joint to the middle of the other wheel or to the other point, along the joint's own axes.</param>
[Component("fluint.cable")]
public readonly record struct Cable(
    [property: Value("The radius of the part's wheel, or 0 when the cable is tied to it. The sign says on which side of the cable the wheel is.", Step = 0.01, Unit = "m")] float Radius,
    [property: Value("The radius of the other wheel, or 0 when the cable is tied to it. The sign says on which side of the cable the wheel is.", Step = 0.01, Unit = "m")] float OnRadius,
    Vector3 Other);
