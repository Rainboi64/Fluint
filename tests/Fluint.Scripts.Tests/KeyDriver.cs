//
// KeyDriver.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using Fluint.Layer.Input;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Scripts.Tests;

/// <summary>Drives a cart around the course of the sample with keys that are held or not, and nothing in between.</summary>
internal static class KeyDriver
{
    /// <summary>How far from the middle there is nothing in the way: outside of the crates in the bend.</summary>
    public const double Outside = 14.2;

    /// <param name="at">Where the cart is.</param>
    /// <param name="front">Where its front points.</param>
    /// <param name="radius">How far from the middle it should be: two straights of 28 m and two half circles.</param>
    public static List<Key> Steer(Double3 at, Double3 front, double radius)
    {
        // A point on the way, 4 m ahead.
        var middle = Math.Clamp(at.X, -14, 14);
        var (x, z) = (at.X - middle, at.Z);
        var length = Math.Max(Math.Sqrt(x * x + z * z), 1e-6);
        (x, z) = (x / length, z / length);
        var goal = new Double3(middle + x * radius + z * 4, 0, z * radius - x * 4);
        var (toX, toZ) = (goal.X - at.X, goal.Z - at.Z);
        var turn = Math.Atan2(front.Z * toX - front.X * toZ, front.X * toX + front.Z * toZ);
        var keys = new List<Key> { Key.W };

        if (Math.Abs(turn) > 0.08)
        {
            keys.Add(turn > 0 ? Key.A : Key.D);
        }

        return keys;
    }
}
