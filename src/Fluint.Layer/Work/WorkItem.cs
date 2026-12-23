//
// WorkItem.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Text.Json;

namespace Fluint.Layer.Work;

/// <summary>
///     A queued job as it was at one moment. It is a copy: it does not change when the job does, so it is safe
///     to keep, compare and pass between threads. Ask <see cref="IWorkQueue.Get" /> for a newer one.
/// </summary>
public sealed record WorkItem
{
    public required string Id { get; init; }

    public required string Queue { get; init; }

    public required string Name { get; init; }

    public required JsonElement Data { get; init; }

    public required WorkState State { get; init; }

    public required WorkOrigin Origin { get; init; }

    public int Priority { get; init; }

    /// <summary>Adding order: a higher number was added later.</summary>
    public long Sequence { get; init; }

    /// <summary>How many attempts are allowed.</summary>
    public int MaxAttempts { get; init; } = 1;

    public WorkBackoff Backoff { get; init; }

    /// <summary>How many attempts ended in an error. Interrupted and stalled runs are not counted.</summary>
    public int FailedAttempts { get; init; }

    /// <summary>How many times a handler was started, for whatever reason.</summary>
    public int Starts { get; init; }

    /// <summary>How many times the program disappeared while running it.</summary>
    public int Stalls { get; init; }

    /// <summary>What the handler last reported: a number from 0 to 100, or any JSON.</summary>
    public JsonElement? Progress { get; init; }

    /// <summary>What the handler returned.</summary>
    public JsonElement? Result { get; init; }

    /// <summary>Why the last attempt failed. It stays visible while the job waits for its next attempt.</summary>
    public string Error { get; init; }

    /// <summary>The full exception text of <see cref="Error" />, with its stack trace.</summary>
    public string ErrorDetails { get; init; }

    public string ParentId { get; init; }

    /// <summary>The <see cref="WorkSchedule" /> that created it, if one did.</summary>
    public string ScheduleId { get; init; }

    /// <summary>
    ///     The worker that is running it, or ran it last: <c>process id:process start time:random</c>.
    /// </summary>
    public string Worker { get; init; }

    /// <summary>Somebody asked for it to stop and the handler has not stopped yet.</summary>
    public bool CancelRequested { get; init; }

    public DateTimeOffset AddedAt { get; init; }

    /// <summary>The earliest time it may start, when it was given one.</summary>
    public DateTimeOffset? RunAt { get; init; }

    public DateTimeOffset? StartedAt { get; init; }

    public DateTimeOffset? FinishedAt { get; init; }
}

/// <param name="Item">The job that was added, or the one that already had the id.</param>
/// <param name="Added">False when a job with the requested id existed, so nothing was added.</param>
public sealed record WorkAdded(WorkItem Item, bool Added);

/// <summary>One line of a job's log.</summary>
public sealed record WorkLogLine(DateTimeOffset Time, string Message);
