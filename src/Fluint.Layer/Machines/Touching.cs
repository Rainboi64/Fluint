//
// Touching.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Layer.Machines;

/// <summary>Loose things that touch parts which feel their weight, for a moment. See <see cref="IMachines.StepTogether" />.</summary>
/// <remarks>Whoever moves the loose things fills it, and gets it back with other speeds and with the pushes. It is used again and again, so that nothing has to be made new.</remarks>
public sealed class Touching
{
    public List<TouchingThing> Things { get; } = [];

    public List<TouchingPoint> Points { get; } = [];
}

/// <summary>A thing that nothing holds.</summary>
public struct TouchingThing
{
    /// <summary>1 divided by its mass in kilograms.</summary>
    public double Lightness;

    /// <summary>The inverse of its inertia, as it is turned now.</summary>
    public Inertia Ease;

    /// <summary>Its centre of mass.</summary>
    public Double3 Middle;

    /// <summary>In metres per second. Its weight has worked already; the pushes of the points have not. Comes back with them.</summary>
    public Double3 Speed;

    /// <summary>In radians per second, as <see cref="Speed" />.</summary>
    public Double3 Turning;

    /// <summary>What both were before its weight and everything else have worked in this part of a step. A machine that makes it in several pieces lets that work evenly.</summary>
    public Double3 SpeedBefore, TurningBefore;
}

/// <summary>A round part of a machine, such as a wheel. It rolls on the circle through its corners and not on them.</summary>
/// <param name="Middle">On its axis, where the part is at rest.</param>
/// <param name="Axis">With length 1, where the part is at rest.</param>
/// <param name="Radius">In metres. 0 when it is not round.</param>
public readonly record struct RoundShape(Double3 Middle, Double3 Axis, double Radius)
{
    // Looked at more from the side than this, it is its flat end that touches.
    private const double LeastAcross = 0.3;

    /// <summary>The place on its surface that is farthest in a direction.</summary>
    /// <param name="motion">From where the part is at rest to where it is now.</param>
    /// <param name="near">A point of the part at rest. The place is as far along the axis as this.</param>
    /// <param name="direction">With length 1, in the world.</param>
    public Double3 Toward(in RigidMotion motion, Double3 near, Double3 direction)
    {
        var axis = motion.Turned(Axis);
        var across = direction - axis * Double3.Dot(direction, axis);
        var length = across.Length;
        return length < LeastAcross ? motion.Moved(near) : motion.Moved(Middle + Axis * Double3.Dot(near - Middle, Axis)) + across * (Radius / length);
    }

    /// <summary>The place on its surface that is nearest to a corner beside it, and the direction from the corner to it.</summary>
    /// <param name="motion">From where the part is at rest to where it is now.</param>
    /// <param name="corner">In the world.</param>
    public (Double3 At, Double3 Normal) Over(in RigidMotion motion, Double3 corner)
    {
        var (axis, middle) = (motion.Turned(Axis), motion.Moved(Middle));
        var foot = middle + axis * Double3.Dot(corner - middle, axis);
        var normal = (foot - corner).Normalized();
        return (foot - normal * Radius, normal);
    }
}

/// <summary>A point in which a loose thing, or a part of a machine that is free, touches something, or soon will.</summary>
public struct TouchingPoint
{
    /// <summary>Its number in <see cref="Touching.Things" />, or -1 when it is a part of a machine: <see cref="Own" />.</summary>
    public int Thing;

    /// <summary>The part of a free machine that touches something, instead of a thing. It must be null when there is a <see cref="Thing" />.</summary>
    public MovingPart? Own;

    /// <summary>Where <see cref="Own" /> is round there. Then the place where it touches does not turn with it.</summary>
    public RoundShape Round;

    /// <summary>For something round: it touches an edge or a corner and not a side, so the direction of the push changes while it goes over it.</summary>
    public bool IsEdge;

    /// <summary>The number of another loose thing that it touches, or -1.</summary>
    public int Other;

    /// <summary>The part that it touches and that feels its weight, or null. Without a part and without another thing, what it touches moves as <see cref="Speed" /> says.</summary>
    public MovingPart? Part;

    /// <summary>Of what gives way to nobody.</summary>
    public Double3 Speed;

    /// <summary>In the world.</summary>
    public Double3 At;

    /// <summary>Away from what it touches, towards the thing.</summary>
    public Double3 Normal;

    /// <summary>How far they are still apart. Negative when they are inside each other.</summary>
    public double Gap;

    /// <summary>What the sideways push is at most, as a part of the push itself.</summary>
    public double Friction;

    /// <summary>How much of the speed is left after a hit.</summary>
    public double Bounciness;

    /// <summary>For something round: how much of the push holds it back while it rolls.</summary>
    public double Rolling;

    /// <summary>What the thing is pushed with, in newton-seconds. Goes in with a guess, such as the last one, and comes back as it is.</summary>
    public Double3 Push;
}
