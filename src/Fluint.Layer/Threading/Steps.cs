//
// Steps.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Fluint.Layer.Threading;

/// <summary>Something large that is made piece by piece, so that <see cref="IBackground" /> can do it beside the picture.</summary>
/// <remarks>
///     It is written as a method with <c>yield</c>: <c>yield return null</c> after every piece, and the finished thing at the end. What it makes does not
///     depend on who calls it, or on how long they wait in between.
/// </remarks>
/// <example>
///     <code>
///     var steps = export.Begin(level, "glb");
///     var work = background.Start("Export", steps.Next);
///     // in a later frame, when work.HasEnded:
///     Use(steps.Result);
///     </code>
/// </example>
public sealed class Steps<T>(IEnumerable<T?> pieces) where T : class
{
    private readonly IEnumerator<T?> _pieces = pieces.GetEnumerator();
    private T? _result;

    /// <param name="all">Makes it in one piece, when somebody calls <see cref="Next" />.</param>
    public Steps(Func<T> all) : this(InOne(all))
    {
    }

    /// <summary>Whether it is finished.</summary>
    public bool HasResult => _result != null;

    /// <summary>What was made.</summary>
    /// <exception cref="InvalidOperationException">It is not finished yet.</exception>
    public T Result => _result ?? throw new InvalidOperationException("It is not finished yet.");

    /// <summary>Does the next piece. False when there is nothing more to do.</summary>
    public bool Next()
    {
        if (_result == null && _pieces.MoveNext())
        {
            _result = _pieces.Current;
            if (_result == null)
            {
                return true;
            }
        }

        _pieces.Dispose();
        return false;
    }

    /// <summary>All of it at once.</summary>
    public T ToEnd()
    {
        while (Next())
        {
        }

        return Result;
    }

    private static IEnumerable<T?> InOne(Func<T> all)
    {
        yield return all();
    }
}

/// <summary>How long a piece of <see cref="Steps{T}" /> may take: so short that a picture is still in time, and so long that the pauses cost nothing.</summary>
public sealed class Pace
{
    private static readonly TimeSpan Piece = TimeSpan.FromMilliseconds(3);

    private long _began = Stopwatch.GetTimestamp();

    /// <summary>Whether it is time for a <c>yield return null</c>. When it is, the next piece begins with this call.</summary>
    public bool IsOver
    {
        get
        {
            if (Stopwatch.GetElapsedTime(_began) < Piece)
            {
                return false;
            }

            Begin();
            return true;
        }
    }

    /// <summary>The next piece begins now. Needed right after a <c>yield return null</c>, because others have worked meanwhile.</summary>
    public void Begin()
    {
        _began = Stopwatch.GetTimestamp();
    }
}
