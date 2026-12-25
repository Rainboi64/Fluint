//
// PlayTime.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;

namespace Fluint.Layer.Playing;

/// <summary>Time in a flow: whole millionths of a second, so that things that are sent to the same moment really meet there.</summary>
public static class PlayTime
{
    private const double Unit = 1e6;

    /// <summary>The most seconds that something can wait.</summary>
    public const double Longest = 1e9;

    /// <summary>Later is always later: nothing arrives in the moment in which it was sent.</summary>
    public static long From(double seconds)
    {
        return Math.Max(1, (long)Math.Round(seconds * Unit));
    }

    public static double ToSeconds(long time)
    {
        return time / Unit;
    }
}
