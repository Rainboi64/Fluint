//
// MachineComponents.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Text.Json.Serialization;
using Fluint.Layer.Ecs;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Properties;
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
    Cable,

    /// <summary>
    ///     The part rides on the outline of the other one, which pushes it and never pulls it. Both outlines are those of the blocks themselves where the plane through the
    ///     position of the joint, at right angles to its axis, cuts them. So there is nothing to say about them here.
    /// </summary>
    Cam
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
    [property: Value("The most it goes to: degrees for a hinge, metres for a slider.", Step = 1)] float Most) : IItemPart
{
    string IItemPart.Title => "Limits";

    string IItemPart.About => "How far it goes to both sides.";

    bool IItemPart.Fits(IItem item)
    {
        return JointUnits.Moves(item);
    }

    ValueInfo IItemPart.Describe(ValueInfo value, IItem item)
    {
        return value with { Unit = JointUnits.Place(item) };
    }

    string? IItemPart.WhyFixed(string? value)
    {
        return "Only while the level is stopped, because the machine is worked out anew with it.";
    }
}

/// <summary>Moves a hinge or a slider while the machine runs.</summary>
/// <remarks>
///     With a <paramref name="Strongest" /> force the whole machine feels its weight, and the motor becomes slower when it has too much to do. It never runs backwards:
///     what is too heavy for it stands still. It also holds back what wants to be faster than its speed, until <paramref name="LetsGo" /> says that it lets go.
/// </remarks>
/// <param name="Speed">Turns per minute for a hinge, metres per second for a slider. Negative for the other way.</param>
/// <param name="Strongest">The most it can give: the turning force in N·m of a hinge, the force in N of a slider. 0 is as much as it takes, so that it always keeps its speed.</param>
/// <param name="LetsGo">
///     Where the joint is faster than this in the direction of the motor, the motor lets go: it no longer drives and no longer brakes, until the level is played again or
///     it is given another speed. 0 is never. Only a motor with a <paramref name="Strongest" /> force can let go, because the others always keep their speed.
/// </param>
[Component("fluint.motor")]
public readonly record struct Motor(
    [property: Value("Turns per minute for a hinge, metres per second for a slider. Negative for the other way.", Step = 1)] float Speed,
    [property: Value("The most it can give: N·m for a hinge, N for a slider. With more to do it becomes slower or stands still. 0 is as much as it takes.", Title = "Strongest", Min = 0, Step = 1)]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] float Strongest = 0,
    [property: Value("Faster than this it lets go: it no longer drives and no longer brakes, until Play or another speed. Only with a strongest force. 0 is never.", Title = "Lets go above", Min = 0, Step = 1)]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] float LetsGo = 0) : IItemPart
{
    string IItemPart.Title => "Motor";

    string IItemPart.About => "Drives it by itself.";

    bool IItemPart.Fits(IItem item)
    {
        return JointUnits.Moves(item);
    }

    ValueInfo IItemPart.Describe(ValueInfo value, IItem item)
    {
        return value with { Unit = value.Name == "strongest" ? JointUnits.Force(item) : JointUnits.Speed(item) };
    }

    Type? IItemPart.Ends(string value, IItem item)
    {
        return value == "speed" && item.TryGet<MotorPlace>(out _) ? typeof(MotorPlace) : null;
    }
}

/// <summary>The <see cref="Motor" /> goes to one place and holds it, instead of going on and on. Then its speed is how fast it goes there, whatever its sign.</summary>
/// <remarks>
///     With a <see cref="Machines.Motor.Strongest" /> force it slows down before it gets there, gives way when something is stronger, and comes back. Without one it goes there evenly
///     and nothing moves it away. It never lets go. <see cref="IMachines.SetPlace" /> gives it another place while it runs.
/// </remarks>
/// <param name="To">Counted as in <see cref="JointLimits" />. Beyond a limit it stays at that end.</param>
[Component("fluint.motor_place")]
public readonly record struct MotorPlace(
    [property: Value("Where it goes and stays: degrees for a hinge, metres for a slider, counted from where the part is at rest.", Step = 1)] float To) : IItemPart
{
    string IItemPart.Title => "Goes to a place";

    string IItemPart.About => "The motor goes to a place and stays there.";

    bool IItemPart.Fits(IItem item)
    {
        return JointUnits.Moves(item) && item.TryGet<Motor>(out _);
    }

    ValueInfo IItemPart.Describe(ValueInfo value, IItem item)
    {
        return value with { Unit = JointUnits.Place(item) };
    }
}

/// <summary>What holds a hinge or a slider back when it moves. It only matters where the machine feels its weight.</summary>
/// <param name="Friction">Always the same, and what it takes to begin to move: N·m for a hinge, N for a slider.</param>
/// <param name="Damping">Grows with the speed: N·m for each turn per minute, or N for each metre per second.</param>
[Component("fluint.joint_resistance")]
public readonly record struct JointResistance(
    [property: Value("Always the same against the movement, and what it takes to begin to move.", Min = 0, Step = 1)] float Friction,
    [property: Value("Grows with the speed, like in oil.", Min = 0, Step = 0.1)] float Damping) : IItemPart
{
    string IItemPart.Title => "Friction";

    string IItemPart.About => "It does not move for nothing.";

    bool IItemPart.Fits(IItem item)
    {
        return JointUnits.Moves(item);
    }

    ValueInfo IItemPart.Describe(ValueInfo value, IItem item)
    {
        return value with { Unit = value.Name == "friction" ? JointUnits.Force(item) : JointUnits.PerSpeed(item) };
    }
}

/// <summary>A spring in a hinge or a slider. It pulls the part to one place, and twice as far away it pulls twice as hard.</summary>
/// <remarks>With it the whole machine feels its weight, as with a motor that has a strongest force: a spring is a force, and a force only moves what has a weight.</remarks>
/// <param name="Stiffness">How much harder it pulls the farther it is away: N·m for each degree of a hinge, N for each metre of a slider.</param>
/// <param name="Relaxed">Where it does not pull, counted as in <see cref="JointLimits" />. When that is beyond a limit, the spring presses the part against its end.</param>
[Component("fluint.joint_spring")]
public readonly record struct JointSpring(
    [property: Value("How much harder it pulls the farther it is away.", Min = 0.001, Step = 1)] float Stiffness = 1,
    [property: Value("Where it is relaxed: degrees for a hinge, metres for a slider. Beyond a limit, it presses the part against that end.", Step = 1)] float Relaxed = 0) : IItemPart
{
    string IItemPart.Title => "Spring";

    string IItemPart.About => "It pulls towards a place.";

    bool IItemPart.Fits(IItem item)
    {
        return JointUnits.Moves(item);
    }

    ValueInfo IItemPart.Describe(ValueInfo value, IItem item)
    {
        return value with { Unit = value.Name == "relaxed" ? JointUnits.Place(item) : JointUnits.PerPlace(item) };
    }
}

/// <summary>The gears of a joint. The position of the joint is the middle of the part's gear.</summary>
/// <param name="Teeth">Of the part's gear.</param>
/// <param name="OnTeeth">Of the other gear.</param>
/// <param name="Inside">The other gear is a ring with its teeth inside, and the part's gear runs in it.</param>
/// <param name="Other">From the middle of the part's gear to that of the other one, along the joint's own axes.</param>
[Component("fluint.gears")]
public readonly record struct GearPair(
    [property: Value("How many teeth the part's gear has.", Min = 1, Step = 1)] int Teeth = 1,
    [property: Value("How many teeth the other gear has.", Min = 1, Step = 1)] int OnTeeth = 1,
    [property: Value("The other gear is a ring with its teeth inside.")] bool Inside = false,
    Vector3 Other = default) : IItemPart
{
    string IItemPart.Title => "Teeth";

    string IItemPart.About => "How two gears turn each other.";

    bool IItemPart.Fits(IItem item)
    {
        return JointUnits.Is(item, JointKind.Gears);
    }

    string? IItemPart.WhyFixed(string? value)
    {
        return "Only while the level is stopped, because the machine is worked out anew with it.";
    }
}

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
    Vector3 Other) : IItemPart
{
    string IItemPart.Title => "Wheels";

    string IItemPart.About => "What a cable runs around.";

    bool IItemPart.Fits(IItem item)
    {
        return JointUnits.Is(item, JointKind.Cable);
    }

    string? IItemPart.WhyFixed(string? value)
    {
        return "Only while the level is stopped, because the machine is worked out anew with it.";
    }
}

/// <summary>In what a joint counts, by its kind.</summary>
internal static class JointUnits
{
    public static bool Is(IItem item, JointKind kind)
    {
        return item.TryGet<Joint>(out var joint) && joint.Kind == kind;
    }

    public static bool Moves(IItem item)
    {
        return item.TryGet<Joint>(out var joint) && joint.Kind is JointKind.Hinge or JointKind.Slider;
    }

    public static string Place(IItem item)
    {
        return Is(item, JointKind.Slider) ? "m" : "°";
    }

    public static string Speed(IItem item)
    {
        return Is(item, JointKind.Slider) ? "m/s" : "rpm";
    }

    public static string Force(IItem item)
    {
        return Is(item, JointKind.Slider) ? "N" : "N·m";
    }

    public static string PerPlace(IItem item)
    {
        return Is(item, JointKind.Slider) ? "N/m" : "N·m/°";
    }

    public static string PerSpeed(IItem item)
    {
        return Is(item, JointKind.Slider) ? "N·s/m" : "N·m/rpm";
    }
}
