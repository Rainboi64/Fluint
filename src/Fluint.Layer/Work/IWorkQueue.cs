//
// IWorkQueue.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Fluint.Layer.Work;

/// <summary>
///     Background jobs in named queues, after the model of BullMQ. Add a job by name with JSON data; a worker in
///     this process runs it on the thread pool through the matching <see cref="IWorkHandler" />.
/// </summary>
/// <remarks>
///     <para>
///         BullMQ has a class for each side (Queue, Worker, QueueEvents, FlowProducer) because they usually live in
///         different programs. Here they share one process, so this one service is all of them.
///     </para>
///     <para>
///         Every method may be called from any thread. Calls that change something write to the database before
///         they return, which takes about a millisecond: fine for a click, not for every frame.
///     </para>
///     <para>
///         Ask for it when it is needed, not in the constructor of a handler or another instanced module.
///     </para>
/// </remarks>
/// <example>
///     <code>
///     var queue = packet.GetSingleton&lt;IWorkQueue&gt;();
///     var added = queue.Add(new WorkRequest
///     {
///         Name = "import-geometry",
///         Queue = "import",
///         Data = WorkJson.From(new { path = "castle.obj" }),
///         Origin = new WorkOrigin(WorkOriginKind.Person, "yaman"),
///         Attempts = 3,
///         Backoff = WorkBackoff.Exponential(TimeSpan.FromSeconds(1))
///     });
///     var finished = await queue.WaitAsync(added.Item.Id, cancellation);
///     </code>
/// </example>
[Initialization(InitializationMethod.Singleton)]
public interface IWorkQueue : IModule, IDisposable
{
    // ---- running ----

    /// <summary>
    ///     Starts running jobs, beginning with those left from last time. Called by the host once the modules are
    ///     ready. Before this, jobs can be added and only wait. Calling it again does nothing.
    /// </summary>
    void Start();

    /// <summary>
    ///     Stops for good: starts nothing new, cancels what is running, and waits for it to stop. Jobs that were
    ///     interrupted, including those that ignored the request until the deadline, wait to be run again; it does
    ///     not count as one of their attempts. Disposing does the same with a deadline of a few seconds.
    /// </summary>
    /// <returns>The interrupted jobs.</returns>
    Task<IReadOnlyList<WorkItem>> StopAsync(TimeSpan deadline);

    /// <summary>
    ///     Looks again for work that can start. A module swap and everything else that matters wakes the queue by
    ///     itself, so this is only needed when handlers changed in some other way.
    /// </summary>
    void Refresh();

    // ---- changing ----

    /// <summary>Adds a job, with its children if it has any.</summary>
    /// <exception cref="ArgumentException">The request makes no sense; the message says why.</exception>
    /// <exception cref="InvalidOperationException">Another queue, or a child, already uses the id.</exception>
    WorkAdded Add(WorkRequest request);

    /// <summary>
    ///     Runs a finished job again, with a fresh set of attempts. A parent takes its failed children with it.
    /// </summary>
    /// <returns>The job, or null when there is none with that id or it has not finished.</returns>
    WorkItem Retry(string id);

    /// <summary>
    ///     Cancels a job and its children. One that has not started is cancelled at once. A running one is asked
    ///     to stop and stays <see cref="WorkState.Active" /> until its handler does; if the handler finishes its
    ///     work instead, the job is completed.
    /// </summary>
    /// <returns>The job, or null when there is none with that id or it had already finished.</returns>
    WorkItem Cancel(string id);

    /// <summary>Lets a delayed job run now.</summary>
    /// <returns>The job, or null when there is none with that id or it is not delayed.</returns>
    WorkItem Promote(string id);

    /// <summary>Deletes a job and its log.</summary>
    /// <returns>False when there is none with that id, it is running, or an unfinished parent needs it.</returns>
    bool Remove(string id);

    /// <summary>
    ///     Deletes the jobs of a queue that are in <paramref name="state" /> and have been finished, or for
    ///     unfinished ones added, for at least <paramref name="olderThan" />. Running jobs cannot be deleted.
    /// </summary>
    /// <returns>How many were deleted.</returns>
    int Clean(string queue, WorkState state, TimeSpan olderThan);

    /// <summary>
    ///     Starts no more jobs from this queue until <see cref="Resume" />. Running ones carry on and new ones can
    ///     be added. It is remembered after a restart, for memory-only queues too.
    /// </summary>
    void Pause(string queue);

    void Resume(string queue);

    /// <summary>
    ///     Sets up a repeating job, or changes the one with the same id. If its times did not change, the next run
    ///     stays when it was, so doing this at every start does not keep postponing it.
    /// </summary>
    /// <returns>The schedule with <see cref="WorkSchedule.NextAt" /> filled in.</returns>
    /// <exception cref="ArgumentException">The schedule makes no sense; the message says why.</exception>
    WorkSchedule Schedule(WorkSchedule schedule);

    /// <summary>Stops a repeating job. A job it already added stays.</summary>
    bool Unschedule(string id);

    // ---- looking ----

    /// <summary>The job, or null.</summary>
    WorkItem Get(string id);

    WorkPage List(WorkQuery query);

    /// <summary>The newest lines of a job's log, oldest first.</summary>
    IReadOnlyList<WorkLogLine> Logs(string id, int limit = 1000);

    /// <summary>Every queue that is defined, holds jobs or is paused, by name.</summary>
    IReadOnlyList<WorkQueueInfo> Queues();

    IReadOnlyList<WorkSchedule> Schedules();

    /// <summary>
    ///     Waits for a job to finish, whichever way it ends; look at <see cref="WorkItem.State" />. Do not block
    ///     the main thread on this: the handler may need the main thread to finish.
    /// </summary>
    /// <returns>The finished job, or null when there is none with that id or it was deleted.</returns>
    /// <exception cref="OperationCanceledException">
    ///     <paramref name="cancellation" /> was cancelled, or the queue stopped first.
    /// </exception>
    Task<WorkItem> WaitAsync(string id, CancellationToken cancellation = default);

    /// <summary>
    ///     What happens to jobs from now on, until <paramref name="cancellation" /> or the queue stops. A reader
    ///     that falls more than a thousand events behind loses the oldest ones.
    /// </summary>
    IAsyncEnumerable<WorkEvent> Watch(CancellationToken cancellation = default);
}
