//
// SeededDice.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Runtime.CompilerServices;

namespace Fluint.Layer.Playing;

/// <summary>Chance that is calculated and not drawn, so that it does not matter who asks first.</summary>
public static class SeededDice
{
    /// <summary>Mixes a number into another. The steps are those of SplitMix64, which has no visible pattern left.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ulong Mix(ulong state, ulong value)
    {
        var mixed = (state ^ value) + 0x9E3779B97F4A7C15;
        mixed = (mixed ^ (mixed >> 30)) * 0xBF58476D1CE4E5B9;
        mixed = (mixed ^ (mixed >> 27)) * 0x94D049BB133111EB;
        return mixed ^ (mixed >> 31);
    }

    /// <summary>A number for a text that is the same in every run of the program, which <c>GetHashCode</c> is not.</summary>
    public static ulong Mix(ulong state, string text)
    {
        foreach (var letter in text)
        {
            state = Mix(state, letter);
        }

        return Mix(state, (ulong)text.Length);
    }

    public static ulong Mix(ulong state, float value)
    {
        return Mix(state, BitConverter.SingleToUInt32Bits(value));
    }

    /// <summary>From 0 up to but not including 1, in 2^53 steps.</summary>
    public static double ToFraction(ulong mixed)
    {
        return (mixed >> 11) * (1.0 / (1UL << 53));
    }
}
