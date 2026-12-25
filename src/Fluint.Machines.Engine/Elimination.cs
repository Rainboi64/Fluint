//
// Elimination.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Fluint.Machines.Engine;

/// <summary>Solves as many equations as there are unknowns. (Gaussian elimination with pivoting.)</summary>
/// <remarks>
///     It prepares four lines and then takes all four from each of the others in one go. Every number still goes through the same steps in the same order as if it were done line by
///     line, so the result has the same digits on every processor, but the numbers are fetched a quarter as often.
/// </remarks>
internal static class Elimination
{
    private const int Together = 4;

    /// <summary>Solves table · x = right.</summary>
    /// <param name="table">Line after line. It is overwritten.</param>
    /// <param name="right">The right side. Gets x, with 0 for what no equation says anything about.</param>
    /// <param name="size">How many equations there are.</param>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void Solve(Span<double> table, Span<double> right, int size)
    {
        for (var start = 0; start < size; start += Together)
        {
            var end = Math.Min(start + Together, size);
            for (var k = start; k < end; k++)
            {
                Prepare(table, right, size, start, k, end);
            }

            // What is right of the four columns still has to follow: first in the four lines themselves, then in all below.
            for (var i = start + 1; i < end; i++)
            {
                var line = table.Slice(i * size, size);
                for (var k = start; k < i; k++)
                {
                    LeastSquares.Subtract(line[k], table.Slice(k * size + end, size - end), line[end..]);
                }
            }

            for (var i = end; i < size; i++)
            {
                var line = table.Slice(i * size, size);
                Subtract(line.Slice(start, Together), table.Slice(start * size, Together * size), size, end, line[end..]);
            }
        }

        for (var i = size - 1; i >= 0; i--)
        {
            var line = table.Slice(i * size, size);
            var sum = right[i];
            for (var j = i + 1; j < line.Length; j++)
            {
                sum -= line[j] * right[j];
            }

            var answer = line[i] != 0 ? sum / line[i] : 0;
            right[i] = double.IsFinite(answer) ? answer : 0;
        }
    }

    // Brings the line with the largest number in a column up, and takes it from all below, but only in the columns up to the end. How much of it was taken stays in the column.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Prepare(Span<double> table, Span<double> right, int size, int start, int k, int end)
    {
        var best = k;
        for (var i = k + 1; i < size; i++)
        {
            best = Math.Abs(table[i * size + k]) > Math.Abs(table[best * size + k]) ? i : best;
        }

        var upper = table.Slice(k * size, size);
        if (best != k)
        {
            var other = table.Slice(best * size, size);
            for (var j = start; j < size; j++)
            {
                (upper[j], other[j]) = (other[j], upper[j]);
            }

            (right[k], right[best]) = (right[best], right[k]);
        }

        var pivot = upper[k];
        for (var i = k + 1; i < size; i++)
        {
            var lower = table.Slice(i * size, size);
            var factor = pivot != 0 ? lower[k] / pivot : 0;
            lower[k] = factor;
            if (factor == 0)
            {
                continue;
            }

            for (var j = k + 1; j < end; j++)
            {
                lower[j] -= factor * upper[j];
            }

            right[i] -= factor * right[k];
        }
    }

    // Takes four lines from another, one after the other for each number.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Subtract(ReadOnlySpan<double> factors, ReadOnlySpan<double> lines, int size, int from, Span<double> to)
    {
        var (a, b, c, d) = (factors[0], factors[1], factors[2], factors[3]);
        if (a == 0 && b == 0 && c == 0 && d == 0)
        {
            return;
        }

        var one = lines.Slice(from, to.Length);
        var two = lines.Slice(size + from, to.Length);
        var three = lines.Slice(2 * size + from, to.Length);
        var four = lines.Slice(3 * size + from, to.Length);
        var i = 0;
        if (Vector.IsHardwareAccelerated)
        {
            var width = Vector<double>.Count;
            var (first, second, third, fourth) = (new Vector<double>(a), new Vector<double>(b), new Vector<double>(c), new Vector<double>(d));
            ref var target = ref MemoryMarshal.GetReference(to);
            ref var line1 = ref MemoryMarshal.GetReference(one);
            ref var line2 = ref MemoryMarshal.GetReference(two);
            ref var line3 = ref MemoryMarshal.GetReference(three);
            ref var line4 = ref MemoryMarshal.GetReference(four);
            for (; i <= to.Length - 2 * width; i += 2 * width)
            {
                var (here, next) = ((nuint)i, (nuint)(i + width));
                var left = Vector.LoadUnsafe(ref target, here) - first * Vector.LoadUnsafe(ref line1, here);
                var other = Vector.LoadUnsafe(ref target, next) - first * Vector.LoadUnsafe(ref line1, next);
                left -= second * Vector.LoadUnsafe(ref line2, here);
                other -= second * Vector.LoadUnsafe(ref line2, next);
                left -= third * Vector.LoadUnsafe(ref line3, here);
                other -= third * Vector.LoadUnsafe(ref line3, next);
                (left - fourth * Vector.LoadUnsafe(ref line4, here)).StoreUnsafe(ref target, here);
                (other - fourth * Vector.LoadUnsafe(ref line4, next)).StoreUnsafe(ref target, next);
            }
        }

        for (; i < to.Length; i++)
        {
            to[i] = to[i] - a * one[i] - b * two[i] - c * three[i] - d * four[i];
        }
    }
}
