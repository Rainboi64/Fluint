//
// HandFeel.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;

namespace Fluint.Layer.Machines;

/// <summary>How a hand on something that runs feels, all in one place. See <see cref="ILevelHand" />.</summary>
public static class HandFeel
{
    /// <summary>How quickly what is held follows the hand, as a spring that swings so many times in a second and does not swing past it.</summary>
    public const double Quickness = 6;

    /// <summary>The most a hand gives, in newtons for each kilogram that it moves. It lifts things quickly and does not push them through a wall.</summary>
    public const double Strength = 400;

    /// <summary>Nothing leaves the hand faster than this, in metres per second. A faster thing would come through a thin wall between two steps.</summary>
    public const double Fastest = 25;

    /// <summary>And nothing turns faster by it, in radians per second. This is ten turns.</summary>
    public const double FastestTurn = 10 * Math.Tau;

    /// <summary>After somebody has let go of a machine, a motor that always keeps its speed needs so many seconds to bring it back to that.</summary>
    public const double MotorReturns = 1;

    /// <summary>A machine without weight that nothing drives is slower by two thirds after so many seconds.</summary>
    public const double Coasts = 1.5;

    /// <summary>What coasts slower than this stands still, in metres or radians per second.</summary>
    public const double Still = 0.02;

    /// <summary>What part of the speed that somebody gave a motor's joint is left, from 1 at the beginning to 0 when the motor has it back.</summary>
    /// <param name="seconds">Since it was let go.</param>
    public static double LeftOfThrow(double seconds)
    {
        var part = Math.Clamp(seconds / MotorReturns, 0, 1);
        return 1 - part * part * (3 - 2 * part);
    }
}
