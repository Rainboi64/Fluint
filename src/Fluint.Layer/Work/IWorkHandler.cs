//
// IWorkHandler.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Fluint.Layer.Work;

/// <summary>
///     The code that runs queued jobs of one name. In BullMQ terms, the processor function of a worker. Any
///     module can add one: write a class that implements this, and jobs added under its <see cref="Name" /> run
///     through it.
/// </summary>
/// <remarks>
///     <para>
///         <b>Not the same as <see cref="Jobs.IJob" />.</b> An <c>IJob</c> is a lifecycle hook: it is called at a
///         fixed moment (startup, every frame), at once, on the thread that reached that moment, and is
///         forgotten afterwards. A queued job is a stored request: it runs later, on a thread-pool thread, can
///         be listed, retried and cancelled, and can outlive the process. The names share no word on purpose.
///     </para>
///     <para>
///         <b>Write it so that running it twice is harmless</b> ("idempotent"). A job runs <i>at least</i> once,
///         not exactly once: if the program dies after the handler did its work but before that was saved, the
///         job runs again. "Set the title to X" and "write this file" are safe to repeat; "add 1" is not.
///     </para>
///     <para>
///         <b>One object, many threads.</b> There is one instance per module container and it may run several jobs
///         at the same time, so keep per-job values in local variables, not in fields.
///     </para>
///     <para>
///         <b>Not the main thread.</b> To touch the scene or the UI, use
///         <c>await dispatcher.InvokeAsync(...).WaitAsync(cancellation)</c>. Do not use the blocking
///         <c>Invoke</c>: during shutdown the main thread may be waiting for this handler to stop.
///     </para>
/// </remarks>
[Initialization(InitializationMethod.Instanced)]
public interface IWorkHandler : IModule
{
    /// <summary>
    ///     The job name it handles, for example <c>import-geometry</c>. It is stored with every job, so treat it
    ///     as a saved format: jobs added under an old name wait forever once nothing handles it.
    /// </summary>
    string Name
    {
        get;
    }

    /// <summary>
    ///     Does the work. Returning completes the job; throwing fails the attempt, which is repeated if the job
    ///     has attempts left. Throw <see cref="UnrecoverableWorkException" /> when trying again cannot help.
    /// </summary>
    /// <param name="work">The job, and the ways to report on it.</param>
    /// <param name="cancellation">
    ///     Cancelled when somebody cancels the job or the program is closing. .NET cannot stop a running thread
    ///     from outside, so this only works if the handler looks: pass it on to everything that accepts one, and
    ///     call <c>ThrowIfCancellationRequested</c> between steps.
    /// </param>
    /// <returns>The result, stored as JSON, or null.</returns>
    Task<object> RunAsync(IWorkContext work, CancellationToken cancellation);
}

/// <summary>
///     What a running handler can see and say about its job.
/// </summary>
public interface IWorkContext
{
    /// <summary>The job as it was when this run started.</summary>
    WorkItem Item
    {
        get;
    }

    /// <summary>The job's data as an object.</summary>
    T Data<T>();

    /// <summary>
    ///     Reports how far along the job is: a number from 0 to 100, or any object that turns into JSON.
    ///     Call it as often as is convenient. Reports that follow each other closely are merged, and the last
    ///     one is always kept.
    /// </summary>
    void ReportProgress(object progress);

    /// <summary>Adds a line to the job's own log, which is stored with it.</summary>
    void Log(string message);

    /// <summary>The job's children, all completed, with their results. Empty when it has none.</summary>
    IReadOnlyList<WorkItem> Children();
}

/// <summary>
///     Thrown by a handler to fail the job at once, whatever attempts it has left: the file does not exist, the
///     data makes no sense.
/// </summary>
public class UnrecoverableWorkException : Exception
{
    public UnrecoverableWorkException(string message, Exception innerException = null)
        : base(message, innerException)
    {
    }
}
