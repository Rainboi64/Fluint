//
// MainThreadDispatcher.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Fluint.Layer.Commands;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Threading;

namespace Fluint.Tasks.Base;

/// <param name="logger">Is told which command kept the window from drawing. Null when no loaded module provides it.</param>
public sealed class MainThreadDispatcher(ILogger logger = null) : IMainThreadDispatcher
{
    // Everybody notices that the window stands still for so long.
    private static readonly TimeSpan TooLong = TimeSpan.FromMilliseconds(500);

    // Guards _pump and _pending. It is only held to add to or swap the list, never while user code runs,
    // so a slow or re-entrant action cannot block the threads that are queueing work.
    private readonly object _gate = new();

    private List<WorkItem> _pending = [];
    private Pump _pump;

    // How many commands were named in the log. Only the main thread has it.
    private int _named;

    public bool IsBound => Volatile.Read(ref _pump) is not null;

    public bool IsMainThread =>
        Volatile.Read(ref _pump) is { } pump && pump.ThreadId == Environment.CurrentManagedThreadId;

    public void Post(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);

        if (!TryEnqueue(new WorkItem(action, null, null)))
        {
            // Nothing drains the queue, so queueing would lose the work.
            action();
        }
    }

    public Task InvokeAsync(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);

        return InvokeAsync<object>(() =>
        {
            action();
            return null;
        });
    }

    public Task<T> InvokeAsync<T>(Func<T> function)
    {
        ArgumentNullException.ThrowIfNull(function);

        if (IsMainThread)
        {
            return RunInline(() => Watched(function, CommandContext.Current));
        }

        // Without RunContinuationsAsynchronously, code awaiting this task would resume inside SetResult,
        // which means on the main thread in the middle of the frame's drain.
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var context = CommandContext.Current;
        var item = new WorkItem(
            () => completion.TrySetResult(Watched(function, context)),
            exception => completion.TrySetException(exception),
            () => completion.TrySetCanceled());

        return TryEnqueue(item) ? completion.Task : RunInline(function);
    }

    public void Invoke(Action action)
    {
        // GetAwaiter().GetResult() rethrows the action's own exception; Wait() would wrap it in an
        // AggregateException.
        InvokeAsync(action).GetAwaiter().GetResult();
    }

    public T Invoke<T>(Func<T> function)
    {
        return InvokeAsync(function).GetAwaiter().GetResult();
    }

    public IMainThreadPump BindToCurrentThread(Action<Exception> onUnhandledException = null)
    {
        lock (_gate)
        {
            if (_pump is not null)
            {
                throw new InvalidOperationException(
                    "The main thread dispatcher is already bound to a thread. Dispose the current pump first.");
            }

            var pump = new Pump(this, Environment.CurrentManagedThreadId, onUnhandledException);
            Volatile.Write(ref _pump, pump);
            return pump;
        }
    }

    /// <summary>Runs something on the main thread, and leaves a warning when it is a command that takes too long: the next time the window stands still, the log says why.</summary>
    private T Watched<T>(Func<T> function, CommandContext context)
    {
        if (logger is null || context?.Command is not { } command)
        {
            return function();
        }

        var (started, named) = (Stopwatch.GetTimestamp(), _named);
        try
        {
            return function();
        }
        finally
        {
            // One warning for each time: when it ran another command that took so long, that one was named already.
            if (Stopwatch.GetElapsedTime(started) is var took && took > TooLong && named == _named)
            {
                _named++;
                logger.Warning("[{0}] The window stood still for {1} ms, because the command '{2}' ran on the main thread.", "Commands", (long)took.TotalMilliseconds, command);
            }
        }
    }

    private static Task<T> RunInline<T>(Func<T> function)
    {
        try
        {
            return Task.FromResult(function());
        }
        catch (Exception exception)
        {
            // Same contract on both paths: the task carries the outcome.
            return Task.FromException<T>(exception);
        }
    }

    private bool TryEnqueue(WorkItem item)
    {
        lock (_gate)
        {
            if (_pump is null)
            {
                return false;
            }

            _pending.Add(item);
            return true;
        }
    }

    private int RunPending(Pump pump)
    {
        if (pump.ThreadId != Environment.CurrentManagedThreadId)
        {
            throw new InvalidOperationException("The queue can only be drained on the thread it was bound to.");
        }

        if (pump.IsDraining)
        {
            throw new InvalidOperationException("The queue is already being drained by an action further up the stack.");
        }

        List<WorkItem> batch;

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(!ReferenceEquals(_pump, pump), pump);

            if (_pending.Count == 0)
            {
                return 0;
            }

            // Take everything queued so far and leave an empty list behind. Whatever the actions below
            // queue lands in the new list and runs next frame, so one frame can never drain forever.
            batch = _pending;
            _pending = [];
        }

        pump.IsDraining = true;

        try
        {
            foreach (var item in batch)
            {
                try
                {
                    item.Run();
                }
                catch (Exception exception)
                {
                    item.Fault?.Invoke(exception);
                    pump.Report(exception);
                }
            }
        }
        finally
        {
            pump.IsDraining = false;
        }

        return batch.Count;
    }

    private void Release(Pump pump)
    {
        List<WorkItem> orphaned;

        lock (_gate)
        {
            if (!ReferenceEquals(_pump, pump))
            {
                return;
            }

            Volatile.Write(ref _pump, null);

            orphaned = _pending;
            _pending = [];
        }

        // The loop is gone, so these will never run. Cancel them or their callers would wait forever.
        foreach (var item in orphaned)
        {
            item.Cancel?.Invoke();
        }
    }

    private readonly record struct WorkItem(Action Run, Action<Exception> Fault, Action Cancel);

    private sealed class Pump : IMainThreadPump
    {
        private readonly MainThreadDispatcher _owner;
        private readonly Action<Exception> _onUnhandledException;

        public Pump(MainThreadDispatcher owner, int threadId, Action<Exception> onUnhandledException)
        {
            _owner = owner;
            _onUnhandledException = onUnhandledException;
            ThreadId = threadId;
        }

        public int ThreadId
        {
            get;
        }

        // Only read and written on the bound thread.
        public bool IsDraining
        {
            get;
            set;
        }

        public int RunPending()
        {
            return _owner.RunPending(this);
        }

        public void Report(Exception exception)
        {
            try
            {
                _onUnhandledException?.Invoke(exception);
            }
            catch
            {
                // A failing error handler must not take the loop down with it.
            }
        }

        public void Dispose()
        {
            _owner.Release(this);
        }
    }
}
