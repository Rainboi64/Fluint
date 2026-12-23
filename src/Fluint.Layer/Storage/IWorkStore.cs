//
// IWorkStore.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Text.Json;
using Fluint.Layer.Work;

namespace Fluint.Layer.Storage;

/// <summary>
///     Where queued jobs are kept. This is the part Redis plays for BullMQ: every method is one step that happens
///     completely or not at all, whatever other threads or processes do at the same time (BullMQ gets that from
///     Lua scripts, this from database transactions).
/// </summary>
/// <remarks>
///     <para>
///         For the queue's own use. Features use <see cref="IWorkQueue" />, which also wakes the workers and tells
///         the observers; a change made here directly does neither.
///     </para>
///     <para>
///         It decides nothing and has no clock: retries, schedules and limits are worked out by the queue, which
///         passes the current time in.
///     </para>
///     <para>
///         <b>The claim.</b> A worker gets a job from <see cref="Claim" />. When it reports back it hands in that
///         same <see cref="WorkItem" />, and the report only counts if the job is still active under the same
///         worker and the same <see cref="WorkItem.Starts" />. Someone who lost the job in the meantime (it was
///         declared stalled, or interrupted) is ignored. BullMQ does this with a lock token.
///     </para>
/// </remarks>
public interface IWorkStore
{
    // ---- adding ----

    /// <summary>Adds a job and its children, unless its id is taken.</summary>
    /// <exception cref="InvalidOperationException">The id is used in another queue, or a child's id is taken.</exception>
    WorkAdded Add(WorkRequest request, DateTimeOffset now);

    // ---- running ----

    /// <summary>
    ///     Takes the next waiting job of a queue: lowest priority number first, then oldest. Only jobs whose name
    ///     is in <paramref name="names" /> are considered, so a job nobody can run keeps waiting.
    /// </summary>
    /// <returns>The job, now active, or null.</returns>
    WorkItem Claim(string queue, IReadOnlyCollection<string> names, string worker, DateTimeOffset now);

    /// <summary>
    ///     Ends a run. If the job is finished by this, its parent is unblocked or failed in the same step.
    /// </summary>
    /// <returns>
    ///     The job, followed by any parents that changed. Empty when the claim no longer holds and nothing was
    ///     changed.
    /// </returns>
    IReadOnlyList<WorkItem> Finish(WorkItem claim, WorkOutcome outcome, DateTimeOffset now);

    /// <summary>Stores progress. Returns the job, or null when the claim no longer holds.</summary>
    WorkItem ReportProgress(WorkItem claim, JsonElement progress);

    /// <summary>Adds a log line. Only the newest thousand lines of a job are kept.</summary>
    void AppendLog(string id, string message, DateTimeOffset now);

    /// <summary>Every active job, of any worker in any process.</summary>
    IReadOnlyList<WorkItem> Active();

    /// <summary>Moves delayed jobs whose time has come to waiting.</summary>
    /// <returns>When the next delayed job is due, or null when there is none.</returns>
    DateTimeOffset? PromoteDue(DateTimeOffset now);

    /// <summary>The queues that have waiting jobs, and the names of those jobs.</summary>
    IReadOnlyList<(string Queue, string Name)> WaitingNames();

    // ---- managing ----

    /// <summary>See <see cref="IWorkQueue.Retry" />.</summary>
    /// <returns>The jobs that changed, the requested one first; empty when nothing did.</returns>
    IReadOnlyList<WorkItem> Retry(string id, DateTimeOffset now);

    /// <summary>
    ///     Cancels a job that is not running, or marks a running one. A cancelled job also fails its parent.
    /// </summary>
    /// <returns>The jobs that changed, the requested one first; empty when nothing did.</returns>
    IReadOnlyList<WorkItem> Cancel(string id, DateTimeOffset now);

    /// <summary>Moves one delayed job to waiting. Null when it is not delayed.</summary>
    WorkItem Promote(string id);

    bool Remove(string id);

    /// <summary>
    ///     Deletes jobs in one state, but never an active one, nor a child whose parent still needs its result.
    /// </summary>
    /// <param name="before">Deletes jobs that finished, or if unfinished were added, at or before this.</param>
    /// <param name="keep">How many of the newest to spare, whatever their age. 0 spares none.</param>
    /// <returns>How many were deleted.</returns>
    int Clean(string queue, WorkState state, DateTimeOffset before, int keep = 0);

    /// <summary>Applies a queue's retention limits to its jobs in one finished state.</summary>
    void Trim(string queue, WorkState state, WorkRetention retention, DateTimeOffset now);

    IReadOnlyCollection<string> PausedQueues();

    void SetPaused(string queue, bool paused);

    // ---- schedules ----

    /// <summary>Stores the schedule, replacing the one with the same id.</summary>
    void SetSchedule(WorkSchedule schedule);

    bool RemoveSchedule(string id);

    IReadOnlyList<WorkSchedule> Schedules();

    /// <summary>
    ///     Adds the schedule's job and moves the schedule on to <paramref name="next" />. If the previous job it
    ///     added is unfinished, it only moves on. Does nothing if another process was first.
    /// </summary>
    /// <param name="schedule">The schedule as it was read, including the time that has come due.</param>
    /// <returns>The added job, or null.</returns>
    WorkItem FireSchedule(WorkSchedule schedule, DateTimeOffset next, DateTimeOffset now);

    // ---- looking ----

    WorkItem Get(string id);

    WorkPage List(WorkQuery query);

    IReadOnlyList<WorkLogLine> Logs(string id, int limit);

    IReadOnlyList<(string Queue, WorkState State, int Count)> Counts();
}

/// <summary>
///     How a run ended, as decided by the queue.
/// </summary>
/// <param name="State">
///     The state the job goes to. <see cref="WorkState.Delayed" /> and <see cref="WorkState.Waiting" /> mean it
///     will run again. If the job was asked to cancel in the meantime, it becomes
///     <see cref="WorkState.Cancelled" /> instead of running again.
/// </param>
public sealed record WorkOutcome(WorkState State)
{
    public JsonElement? Result { get; init; }

    /// <summary>The last reported progress, when it was not stored yet.</summary>
    public JsonElement? Progress { get; init; }

    public string Error { get; init; }

    public string ErrorDetails { get; init; }

    /// <summary>When a <see cref="WorkState.Delayed" /> job is due.</summary>
    public DateTimeOffset? RunAt { get; init; }

    /// <summary>The run used up one of the job's attempts.</summary>
    public bool CountsAsAttempt { get; init; }

    /// <summary>The worker disappeared.</summary>
    public bool CountsAsStall { get; init; }
}
