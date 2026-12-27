//
// KeepTimer.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;

namespace Fluint.Layer.Levels.Keeping;

/// <summary>When unsaved work is kept: once the hand rests, but not much later while somebody works without a pause. The same on a computer and in a page.</summary>
public sealed class KeepTimer
{
    /// <summary>It waits until nothing has changed for <see cref="Rest" />, but not longer than <see cref="Longest" />. What did not work is tried again after <see cref="Again" />.</summary>
    public static readonly TimeSpan Rest = TimeSpan.FromSeconds(1.5), Longest = TimeSpan.FromSeconds(15), Again = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan LongAgo = TimeSpan.MinValue / 2;

    private TimeSpan _changed = LongAgo, _first = LongAgo, _tried = LongAgo;

    /// <summary>Whether something has changed that is not kept.</summary>
    public bool IsWaiting
    {
        get;
        private set;
    }

    /// <summary>Forgets everything.</summary>
    /// <param name="isWaiting">Whether there is something to keep at once.</param>
    public void Begin(bool isWaiting = false)
    {
        (IsWaiting, _changed, _first) = (isWaiting, LongAgo, LongAgo);
    }

    /// <summary>Something has changed.</summary>
    /// <param name="time">Of any clock, always the same.</param>
    public void Notice(TimeSpan time)
    {
        _changed = time;
        if (!IsWaiting)
        {
            (IsWaiting, _first) = (true, time);
        }
    }

    /// <param name="time">Of the same clock.</param>
    /// <param name="hasFailed">Whether it did not work the last time.</param>
    public bool IsDue(TimeSpan time, bool hasFailed)
    {
        return IsWaiting && (time - _changed >= Rest || time - _first >= Longest) && (!hasFailed || time - _tried >= Again);
    }

    /// <summary>It is being kept now.</summary>
    /// <param name="time">When, or null when nobody has waited for it.</param>
    public void Start(TimeSpan? time)
    {
        IsWaiting = false;
        _tried = time ?? _tried;
    }

    /// <summary>That did not work, so there is still something to keep.</summary>
    public void Fail()
    {
        IsWaiting = true;
    }
}
