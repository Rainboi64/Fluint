//
// PressureRule.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;

namespace Fluint.Machines.Air;

/// <summary>How hard the air presses on a face, as a part of the pressure that it would have if the face stopped it (½ · thickness of the air · speed²).</summary>
/// <remarks>
///     <para>
///         Nothing in here knows what anything is. A flat plate that is thin is pushed as plates were in wind tunnels, from a small angle, where the air follows it, over the angle where it
///         tears off, to a right angle. What is thick or round is pushed as boxes and balls were. The sources are in the article about air.
///     </para>
///     <para>Angles are given as their sine <c>s</c>: 0 when the air goes along the face, and 1 when it hits it straight.</para>
/// </remarks>
internal static class PressureRule
{
    /// <summary>What rubs along each face, as a part of the same pressure.</summary>
    public const double Rubbing = 0.006;

    // An endless plate that is hit straight. One that is as wide as it is long has 1.15.
    private const double MostStraight = 1.98;

    // No more than this can press on the front in the mean, because the air gets away at the edges. The rest pulls at the back.
    private const double MostInFront = 0.8, InFront = 0.6;

    /// <summary>A plate that is hit straight, front and back together.</summary>
    /// <param name="aspect">How many times wider than long it is, or the other way around.</param>
    public static double Straight(double aspect)
    {
        return Math.Min(MostStraight, 1.11 + 0.02 * (aspect + 1 / aspect));
    }

    public static double FrontOf(double straight)
    {
        return Math.Min(InFront * straight, MostInFront);
    }

    /// <summary>How much of the pull at the back is left when there is a long body behind the front, along which the air comes together again.</summary>
    /// <param name="depth">How long the body is, in lengths of the shorter side of the face.</param>
    public static double Behind(double depth)
    {
        return depth <= 1 ? 1 - 0.217 * depth : Math.Max(0.35, 0.783 - 0.433 * (depth - 1));
    }

    /// <summary>The face of something thick, as a part of <see cref="Straight" />.</summary>
    public static double Thick(double s)
    {
        return s / (0.56 + 0.44 * s);
    }

    /// <summary>A thin plate, as a part of <see cref="Straight" />.</summary>
    /// <param name="s">The sine of the angle.</param>
    /// <param name="aspect">How many times wider across the air than long it is.</param>
    /// <param name="thickness">In lengths along the air.</param>
    /// <param name="straight">What <see cref="Straight" /> says.</param>
    public static double Thin(double s, double aspect, double thickness, double straight)
    {
        // As long as the air follows it: by the formula of Helmbold, and what the swirls at the side edges of a short one add.
        var half = aspect / 2;
        var follows = SlopeOf(aspect) * s + 3 / (1 + half * half) * s * s;

        // Where it has torn off. A short plate holds on longer, and so does one that is not quite thin.
        var ratio = aspect / 1.5;
        ratio *= ratio;
        var low = 1 / (1 + ratio * ratio);
        var thick = Math.Clamp((thickness - 0.03) / 0.09, 0, 1);
        var holds = Math.Max(0, 1 - Math.Max(0, (s - 0.30 - 0.30 * low) / 0.25));
        var torn = straight * (0.5 + 0.5 * s) * (1 + (0.45 * thick + 0.5 * low) * holds);

        // The smaller of both, with a round corner between them.
        var (small, large) = follows < torn ? (follows, torn) : (torn, follows);
        var part = small / large;
        part *= part;
        part *= part;
        part *= part;
        return small / Math.Sqrt(Math.Sqrt(Math.Sqrt(1 + part))) / straight;
    }

    /// <summary>How fast the push on a thin plate grows with the angle, while the air follows it.</summary>
    public static double SlopeOf(double aspect)
    {
        return Math.Tau * aspect / (2 + Math.Sqrt(aspect * aspect + 4));
    }

    /// <summary>A place on something round.</summary>
    /// <param name="s">The sine of the angle there.</param>
    /// <param name="isInFront">Whether it moves into the air.</param>
    /// <param name="isHollow">Whether it is the inside of something like a bowl.</param>
    /// <param name="inFront">How much of the round surface moves into the air: half of a ball, and nothing of the outside of a bowl that catches the wind.</param>
    public static double Round(double s, bool isInFront, bool isHollow, double inFront)
    {
        if (isInFront)
        {
            return isHollow ? 1.1 * s / (0.1 + s) : 0.6 * s * s;
        }

        var begins = 1.05 * s / (0.05 + s);
        return begins * (isHollow ? 0.1 : 0.42 - 0.25 * Math.Min(1, 2 * inFront));
    }

    /// <summary>Whether something is thin enough to be a plate: 1 for yes, 0 for no, and in between a little of both.</summary>
    /// <param name="thickness">In lengths along the air.</param>
    public static double IsThin(double thickness)
    {
        return 1 - Smooth((thickness - 0.12) / 0.38);
    }

    /// <summary>What part of the push on a plate works on its first piece, while the air follows it. Nearly half of it is on the first eighth.</summary>
    /// <param name="part">How long that piece is, as a part of the whole length.</param>
    public static double FirstPart(double part)
    {
        var angle = Math.Acos(1 - 2 * Math.Clamp(part, 0, 1));
        return (angle + Math.Sin(angle)) / Math.PI;
    }

    /// <summary>How much of a plate the air still follows, for where the push is. It moves to the middle little by little.</summary>
    public static double Follows(double s)
    {
        return 1 - Smooth((s - 0.2) / 0.4);
    }

    private static double Smooth(double part)
    {
        part = Math.Clamp(part, 0, 1);
        return part * part * (3 - 2 * part);
    }
}
