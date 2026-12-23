//
// WorkRun.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Fluint.Layer.Storage;
using Fluint.Layer.Work;

namespace Fluint.Work.Base;

/// <summary>
///     One handler working on one job: what the queue keeps about it, and what the handler sees of the queue.
///     The settable properties are only touched while holding the queue's lock.
/// </summary>
internal sealed class WorkRun(WorkQueue queue, IWorkStore store, WorkItem claim, WorkQueueOptions options,
    IWorkHandler handler)
    : IWorkContext
{
    public IWorkStore Store => store;

    public WorkQueueOptions Options => options;

    public IWorkHandler Handler => handler;

    /// <summary>The handler was asked to stop because its module is being replaced.</summary>
    public bool HandlerLeaves
    {
        get;
        set;
    }

    /// <remarks>
    ///     Never disposed: someone may be about to cancel it at the very moment the handler finishes, and
    ///     without a timer or a wait handle there is nothing in it that needs disposing.
    /// </remarks>
    public CancellationTokenSource Cancellation
    {
        get;
    } = new();

    public Task Task
    {
        get;
        set;
    }

    /// <summary>Somebody cancelled this job, as opposed to the queue stopping.</summary>
    public bool CancelRequested
    {
        get;
        set;
    }

    /// <summary>The outcome is stored. Whatever the handler still says is ignored.</summary>
    public bool Over
    {
        get;
        set;
    }

    /// <summary>Reported but not stored yet, because the previous report was only just stored.</summary>
    public JsonElement? PendingProgress
    {
        get;
        set;
    }

    public DateTimeOffset ProgressStoredAt
    {
        get;
        set;
    }

    public ITimer ProgressTimer
    {
        get;
        set;
    }

    public WorkItem Item => claim;

    public T Data<T>()
    {
        return WorkJson.To<T>(claim.Data);
    }

    public void ReportProgress(object progress)
    {
        queue.ReportProgress(this, WorkJson.From(progress));
    }

    public void Log(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        queue.AppendLog(store, claim.Id, message);
    }

    public IReadOnlyList<WorkItem> Children()
    {
        return store.List(new WorkQuery { ParentId = claim.Id, OldestFirst = true, Limit = int.MaxValue }).Items;
    }
}
