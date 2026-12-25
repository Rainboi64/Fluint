//
// LeastSquares.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Fluint.Machines.Engine;

/// <summary>
///     Small systems of equations that can have too few or too many equations. Of all solutions it finds the shortest, and when there is none
///     the one that is least wrong. (QR decomposition with column pivoting and Householder reflections, twice when columns depend on each
///     other.)
/// </summary>
internal static class LeastSquares
{
    /// <summary>What is smaller than this part of the largest number counts as nothing.</summary>
    /// <remarks>
    ///     Places in a level are stored with single precision. So two parallel rods can differ by a millionth, and must not be taken for two
    ///     equations that fix something.
    /// </remarks>
    public const double Nothing = 1e-6;

    /// <summary>Solves a · x = b.</summary>
    /// <param name="a">Column after column: the number in row i and column j is at j * rows + i. It is overwritten.</param>
    /// <param name="rows">The number of equations.</param>
    /// <param name="columns">The number of unknowns.</param>
    /// <param name="b">The right side. It is overwritten; from the returned rank on it has what could not be reached.</param>
    /// <param name="x">Gets the solution.</param>
    /// <returns>How many of the equations are independent.</returns>
    public static int Solve(Span<double> a, int rows, int columns, Span<double> b, Span<double> x)
    {
        x.Clear();
        var order = columns <= 64 ? stackalloc int[columns] : new int[columns];
        var factors = columns <= 64 ? stackalloc double[columns] : new double[columns];
        var rank = Triangle(a, rows, columns, order, factors);
        for (var k = 0; k < rank; k++)
        {
            Reflect(a.Slice(k * rows + k, rows - k), factors[k], b[k..rows]);
        }

        if (rank == columns)
        {
            BackSubstitute(a, rows, rank, b, x, order);
            return rank;
        }

        if (rank == 0)
        {
            return 0;
        }

        // The rows of the triangle as columns: what is at right angles to them changes nothing and stays 0.
        var turned = new double[columns * rank];
        for (var i = 0; i < rank; i++)
        {
            turned[i * columns + i] = a[i * rows + i];
            for (var j = i + 1; j < columns; j++)
            {
                turned[i * columns + j] = a[j * rows + i];
            }
        }

        Span<double> second = new double[rank];
        for (var k = 0; k < rank; k++)
        {
            var column = turned.AsSpan(k * columns + k, columns - k);
            second[k] = Reflector(column);
            for (var j = k + 1; j < rank; j++)
            {
                Reflect(column, second[k], turned.AsSpan(j * columns + k, columns - k));
            }
        }

        Span<double> y = new double[columns];
        for (var i = 0; i < rank; i++)
        {
            var sum = b[i];
            for (var j = 0; j < i; j++)
            {
                sum -= turned[i * columns + j] * y[j];
            }

            y[i] = sum / turned[i * columns + i];
        }

        for (var k = rank - 1; k >= 0; k--)
        {
            Reflect(turned.AsSpan(k * columns + k, columns - k), second[k], y[k..]);
        }

        for (var j = 0; j < columns; j++)
        {
            x[order[j]] = y[j];
        }

        return rank;
    }

    /// <summary>The directions in which x can change without changing a · x, each with length 1 and at right angles to the others.</summary>
    /// <param name="a">Column after column, as in <see cref="Solve" />. It is not changed.</param>
    /// <param name="rows">The number of equations.</param>
    /// <param name="columns">The number of unknowns.</param>
    public static double[][] Freedom(ReadOnlySpan<double> a, int rows, int columns)
    {
        // Of the turned around system, whose columns are the equations.
        var turned = new double[rows * columns];
        for (var i = 0; i < rows; i++)
        {
            for (var j = 0; j < columns; j++)
            {
                turned[i * columns + j] = a[j * rows + i];
            }
        }

        var factors = new double[rows];
        var rank = Triangle(turned, columns, rows, new int[rows], factors);
        var free = new double[columns - rank][];
        for (var i = 0; i < free.Length; i++)
        {
            var direction = new double[columns];
            direction[rank + i] = 1;
            for (var k = rank - 1; k >= 0; k--)
            {
                Reflect(turned.AsSpan(k * columns + k, columns - k), factors[k], direction.AsSpan(k));
            }

            free[i] = direction;
        }

        return free;
    }

    /// <summary>Makes a triangle of the columns, the longest first.</summary>
    /// <param name="a">Column after column. Gets the triangle, and below it the mirrors that <see cref="Reflect" /> takes.</param>
    /// <param name="rows">How long a column is.</param>
    /// <param name="columns">How many there are.</param>
    /// <param name="order">Gets which column has become which.</param>
    /// <param name="factors">Gets one number for each mirror.</param>
    /// <returns>How many columns are independent.</returns>
    public static int Triangle(Span<double> a, int rows, int columns, Span<int> order, Span<double> factors)
    {
        for (var j = 0; j < columns; j++)
        {
            order[j] = j;
        }

        var first = 0.0;
        var most = Math.Min(rows, columns);
        for (var k = 0; k < most; k++)
        {
            var (best, longest) = (k, -1.0);
            for (var j = k; j < columns; j++)
            {
                var length = Dot(a.Slice(j * rows + k, rows - k), a.Slice(j * rows + k, rows - k));
                if (length > longest)
                {
                    (best, longest) = (j, length);
                }
            }

            longest = Math.Sqrt(longest);
            first = k == 0 ? longest : first;
            if (longest <= first * Nothing || longest < 1e-12)
            {
                return k;
            }

            if (best != k)
            {
                (order[k], order[best]) = (order[best], order[k]);
                for (var i = 0; i < rows; i++)
                {
                    (a[k * rows + i], a[best * rows + i]) = (a[best * rows + i], a[k * rows + i]);
                }
            }

            var column = a.Slice(k * rows + k, rows - k);
            factors[k] = Reflector(column);
            for (var j = k + 1; j < columns; j++)
            {
                Reflect(column, factors[k], a.Slice(j * rows + k, rows - k));
            }
        }

        return most;
    }

    // Finds the mirror that puts the column on its first axis. The column keeps its length there and the mirror in the rest, whose own
    // first number is always 1.
    private static double Reflector(Span<double> column)
    {
        var rest = Dot(column[1..], column[1..]);
        if (rest == 0)
        {
            return 0;
        }

        var length = Math.Sqrt(column[0] * column[0] + rest);
        var end = column[0] > 0 ? -length : length;
        var start = column[0] - end;
        for (var i = 1; i < column.Length; i++)
        {
            column[i] /= start;
        }

        column[0] = end;
        return -start / end;
    }

    public static void Reflect(ReadOnlySpan<double> mirror, double factor, Span<double> column)
    {
        if (factor == 0)
        {
            return;
        }

        var sum = factor * (column[0] + Dot(mirror[1..], column[1..]));
        column[0] -= sum;
        Subtract(sum, mirror[1..], column[1..]);
    }

    /// <summary>Takes a multiple of one line from another, number by number.</summary>
    /// <remarks>Several at once where the processor can. Each number is still multiplied, rounded, subtracted and rounded by itself, so the result is the same on every processor.</remarks>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void Subtract(double factor, ReadOnlySpan<double> from, Span<double> to)
    {
        var i = 0;
        ArgumentOutOfRangeException.ThrowIfLessThan(to.Length, from.Length);
        if (Vector.IsHardwareAccelerated)
        {
            var (factors, width) = (new Vector<double>(factor), Vector<double>.Count);
            ref var first = ref MemoryMarshal.GetReference(from);
            ref var second = ref MemoryMarshal.GetReference(to);
            for (; i <= from.Length - 4 * width; i += 4 * width)
            {
                (Vector.LoadUnsafe(ref second, (nuint)i) - factors * Vector.LoadUnsafe(ref first, (nuint)i)).StoreUnsafe(ref second, (nuint)i);
                (Vector.LoadUnsafe(ref second, (nuint)(i + width)) - factors * Vector.LoadUnsafe(ref first, (nuint)(i + width))).StoreUnsafe(ref second, (nuint)(i + width));
                (Vector.LoadUnsafe(ref second, (nuint)(i + 2 * width)) - factors * Vector.LoadUnsafe(ref first, (nuint)(i + 2 * width))).StoreUnsafe(ref second, (nuint)(i + 2 * width));
                (Vector.LoadUnsafe(ref second, (nuint)(i + 3 * width)) - factors * Vector.LoadUnsafe(ref first, (nuint)(i + 3 * width))).StoreUnsafe(ref second, (nuint)(i + 3 * width));
            }

            for (; i <= from.Length - width; i += width)
            {
                (Vector.LoadUnsafe(ref second, (nuint)i) - factors * Vector.LoadUnsafe(ref first, (nuint)i)).StoreUnsafe(ref second, (nuint)i);
            }
        }

        for (; i < from.Length; i++)
        {
            to[i] -= factor * from[i];
        }
    }

    private static void BackSubstitute(ReadOnlySpan<double> a, int rows, int rank, ReadOnlySpan<double> b, Span<double> x, ReadOnlySpan<int> order)
    {
        for (var i = rank - 1; i >= 0; i--)
        {
            var sum = b[i];
            for (var j = i + 1; j < rank; j++)
            {
                sum -= a[j * rows + i] * x[order[j]];
            }

            x[order[i]] = sum / a[i * rows + i];
        }
    }

    // In plain order and not with the processor's wide instructions, which add in another order on another processor.
    private static double Dot(ReadOnlySpan<double> a, ReadOnlySpan<double> b)
    {
        var sum = 0.0;
        for (var i = 0; i < a.Length; i++)
        {
            sum += a[i] * b[i];
        }

        return sum;
    }
}
