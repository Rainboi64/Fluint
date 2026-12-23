//
// WorkEvent.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;

namespace Fluint.Layer.Work;

public enum WorkEventKind
{
    /// <summary>A job was added.</summary>
    Added,

    /// <summary>A handler started on it.</summary>
    Active,

    /// <summary>The handler reported progress; see <see cref="WorkItem.Progress" />.</summary>
    Progress,

    Completed,

    /// <summary>It failed for good.</summary>
    Failed,

    Cancelled,

    /// <summary>An attempt failed and another one will follow; see <see cref="WorkItem.RunAt" />.</summary>
    Retrying,

    /// <summary>The process that ran it disappeared. It waits again, or failed, depending on the queue.</summary>
    Stalled,

    /// <summary>The queue stopped before it was done. It waits again.</summary>
    Interrupted,

    /// <summary>It is ready to run again: a person retried it, its delay was cut short, or its children are done.</summary>
    Waiting
}

/// <summary>
///     Something that happened to a job.
/// </summary>
/// <param name="Item">The job directly after it happened.</param>
public sealed record WorkEvent(WorkEventKind Kind, WorkItem Item, DateTimeOffset Time);

/// <summary>
///     Is told about everything that happens to queued jobs, for as long as its module is loaded. For following
///     them only for a while (an open panel, one command), use <see cref="IWorkQueue.Watch" />.
/// </summary>
/// <remarks>
///     <para>
///         There is no C# <c>event</c> to subscribe to. A subscription is a delegate that keeps the subscriber's
///         module in memory until it is removed; a class the queue looks up each time disappears with its module.
///     </para>
///     <para>
///         Calls come one at a time and in the order things happened, on a thread-pool thread. To touch the UI,
///         hand over with <see cref="Threading.IMainThreadDispatcher.Post" />. Do not block: later events wait.
///     </para>
/// </remarks>
[Initialization(InitializationMethod.Instanced)]
public interface IWorkObserver : IModule
{
    void OnWorkEvent(WorkEvent workEvent);
}
