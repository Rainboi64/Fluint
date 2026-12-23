//
// WorkSchedule.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;

namespace Fluint.Layer.Work;

/// <summary>
///     A repeating job: "add this job at these times". BullMQ calls it a job scheduler.
/// </summary>
/// <remarks>
///     <para>
///         Runs never pile up. If the job from the previous time has not finished, this time is skipped, and if
///         the program was closed for several of the times, the job is added once when it starts again.
///     </para>
/// </remarks>
public sealed record WorkSchedule
{
    /// <summary>
    ///     Identifies the schedule. Setting another one with the same id replaces it, so a module can set its
    ///     schedule on every start without collecting copies.
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    ///     The job to add each time. Its <see cref="WorkRequest.Id" />, <see cref="WorkRequest.Delay" /> and
    ///     <see cref="WorkRequest.Children" /> must not be set.
    /// </summary>
    public required WorkRequest Request { get; init; }

    /// <summary>The time between runs. The first is one interval from now. Set this or <see cref="Cron" />.</summary>
    public TimeSpan? Every { get; init; }

    /// <summary>
    ///     A cron expression in local time: minute, hour, day of month, month, day of week. <c>0 9 * * 1-5</c> is
    ///     nine o'clock on weekdays. A sixth field in front adds seconds.
    /// </summary>
    public string Cron { get; init; }

    /// <summary>When it next adds a job. Filled in by the queue.</summary>
    public DateTimeOffset NextAt { get; init; }

    /// <summary>When it last came due. Filled in by the queue.</summary>
    public DateTimeOffset? LastAt { get; init; }
}
