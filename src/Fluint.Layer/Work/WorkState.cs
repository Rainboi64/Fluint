//
// WorkState.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

namespace Fluint.Layer.Work;

/// <summary>
///     Where a queued job is in its life. The names are BullMQ's, except <see cref="Blocked" />, which BullMQ
///     calls "waiting-children".
/// </summary>
public enum WorkState
{
    /// <summary>Ready to run as soon as its queue has a free slot and a handler for its name exists.</summary>
    Waiting,

    /// <summary>Not to be started before <see cref="WorkItem.RunAt" />: a delayed job, or one between attempts.</summary>
    Delayed,

    /// <summary>A parent whose children have not all completed yet.</summary>
    Blocked,

    /// <summary>A worker is running it.</summary>
    Active,

    /// <summary>Finished: the handler returned.</summary>
    Completed,

    /// <summary>Finished: the last allowed attempt threw, or a child failed.</summary>
    Failed,

    /// <summary>Finished: somebody asked for it to stop.</summary>
    Cancelled
}

public static class WorkStateExtensions
{
    /// <summary>
    ///     True when the job will not run again unless someone calls <see cref="IWorkQueue.Retry" />.
    /// </summary>
    public static bool IsFinished(this WorkState state)
    {
        return state is WorkState.Completed or WorkState.Failed or WorkState.Cancelled;
    }
}
