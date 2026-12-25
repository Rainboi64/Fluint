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

/// <summary>A point in which a loose thing touches something, or soon will.</summary>
public struct TouchingPoint
{
    /// <summary>Its number in <see cref="Touching.Things" />.</summary>
    public int Thing;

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

    /// <summary>What the thing is pushed with, in newton-seconds. Goes in with a guess, such as the last one, and comes back as it is.</summary>
    public Double3 Push;
}
