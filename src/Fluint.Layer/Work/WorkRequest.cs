//
// WorkRequest.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Text.Json;

namespace Fluint.Layer.Work;

/// <summary>
///     A job to add to a queue: the name of the <see cref="IWorkHandler" /> that will run it, and the data to
///     give it. In BullMQ terms, the arguments of <c>queue.add(name, data, options)</c>.
/// </summary>
public sealed record WorkRequest
{
    public const string DefaultQueue = "default";

    /// <summary>Which handler runs it: matches <see cref="IWorkHandler.Name" />, case included.</summary>
    public required string Name
    {
        get;
        init;
    }

    /// <summary>Who asks for it.</summary>
    public required WorkOrigin Origin
    {
        get;
        init;
    }

    /// <summary>What the handler works on, as JSON. Build it with <see cref="WorkJson.From" />.</summary>
    public JsonElement Data
    {
        get;
        init;
    }

    public string Queue
    {
        get;
        init;
    } = DefaultQueue;

    /// <summary>
    ///     Leave it null to get a number. Set it to make the job unique: while a job with this id is still
    ///     stored, finished or not, adding another one does nothing and returns the existing job. Ids are shared
    ///     by all queues. A plain number is refused, because those are handed out automatically.
    /// </summary>
    public string Id
    {
        get;
        init;
    }

    /// <summary>
    ///     With <see cref="Id" />: a job that has finished no longer blocks a new one; it is deleted and
    ///     replaced. This gives "at most one at a time" instead of "at most one ever".
    /// </summary>
    public bool ReplaceFinished
    {
        get;
        init;
    }

    /// <summary>
    ///     Lower runs first, as in BullMQ. Jobs with equal priority run in the order they were added.
    /// </summary>
    public int Priority
    {
        get;
        init;
    }

    /// <summary>How long to wait before the first attempt.</summary>
    public TimeSpan Delay
    {
        get;
        init;
    }

    /// <summary>How many times the handler may be tried before the job counts as failed.</summary>
    public int Attempts
    {
        get;
        init;
    } = 1;

    /// <summary>How long to wait between attempts. Null means not at all.</summary>
    public WorkBackoff Backoff
    {
        get;
        init;
    }

    /// <summary>
    ///     Jobs that must complete before this one starts (a BullMQ "flow"). They are added together with it or
    ///     not at all, and may have children themselves. If one fails or is cancelled, this job fails too. All
    ///     of them must be in queues with the same <see cref="WorkPersistence" />.
    /// </summary>
    public IReadOnlyList<WorkRequest> Children
    {
        get;
        init;
    } = [];
}

public enum WorkBackoffKind
{
    /// <summary>The same wait every time.</summary>
    Fixed,

    /// <summary>The wait doubles after every attempt: d, 2d, 4d, 8d ...</summary>
    Exponential
}

/// <summary>
///     How long a job waits between a failed attempt and the next one.
/// </summary>
public sealed record WorkBackoff(WorkBackoffKind Kind, TimeSpan Delay)
{
    /// <summary>Doubling grows quickly: from one second it passes a day at the 18th attempt. It stops here.</summary>
    public static readonly TimeSpan Longest = TimeSpan.FromDays(1);

    public static WorkBackoff Fixed(TimeSpan delay)
    {
        return new WorkBackoff(WorkBackoffKind.Fixed, delay);
    }

    public static WorkBackoff Exponential(TimeSpan firstDelay)
    {
        return new WorkBackoff(WorkBackoffKind.Exponential, firstDelay);
    }

    /// <param name="failedAttempts">How many attempts have failed so far; 1 after the first.</param>
    public TimeSpan DelayAfter(int failedAttempts)
    {
        if (Kind == WorkBackoffKind.Fixed)
        {
            return Delay;
        }

        // In floating point, because 2 to the power of the attempt overflows a TimeSpan soon enough.
        var ticks = Delay.Ticks * Math.Pow(2, failedAttempts - 1);
        return ticks >= Longest.Ticks ? Longest : TimeSpan.FromTicks((long)ticks);
    }
}
