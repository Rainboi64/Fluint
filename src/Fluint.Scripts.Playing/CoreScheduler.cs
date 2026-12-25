//
// CoreScheduler.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading;
using Fluint.Layer.Playing;

namespace Fluint.Scripts.Playing;

/// <summary>Threads that wait for work and take the parts of it one after the other.</summary>
/// <remarks>
///     They are not the threads of the thread pool: a box that hangs would keep those from everybody else, commands and the
///     server for agents included. They end by themselves when there is nothing to do, so a program in which nothing runs has
///     none.
/// </remarks>
public sealed class CoreScheduler : ICoreScheduler, IDisposable
{
    // Boxes in boxes call each other directly, thousands deep at worst.
    internal const int StackSize = 16 * 1024 * 1024;

    private static readonly TimeSpan Idle = TimeSpan.FromSeconds(1);

    private readonly Lock _gate = new();
    private readonly List<Job> _jobs = [];
    private readonly SemaphoreSlim _wake = new(0);
    private bool _isDisposed;
    private int _waiting;

    public void Run(int parts, int cores, Action<int, int> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        ArgumentOutOfRangeException.ThrowIfLessThan(cores, 1);
        var job = new Job(parts, Math.Min(cores, parts), work);
        var helpers = job.MostWorkers - 1;
        if (helpers > 0)
        {
            Call(job, helpers);
        }

        job.Work(0);
        if (helpers > 0)
        {
            lock (_gate)
            {
                _jobs.Remove(job); // Nobody joins any more.
            }

            job.WaitForHelpers();
        }

        job.ThrowIfFailed();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _isDisposed = true;
            _wake.Release(Math.Max(1, _waiting));
        }
    }

    private void Call(Job job, int helpers)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_isDisposed, this);
            _jobs.Add(job);
            for (; _waiting < helpers; _waiting++)
            {
                // One that hangs in a box is no longer counted, so there are always enough.
                new Thread(Help, StackSize) { IsBackground = true, Name = "Script helper" }.Start();
            }

            _wake.Release(helpers);
        }
    }

    private void Help()
    {
        while (HelpOnce(_wake.Wait(Idle)))
        {
        }
    }

    /// <returns>False when this thread is not needed any more.</returns>
    // On its own, so that a thread that waits does not keep the last job, its boxes and their module in memory.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool HelpOnce(bool isAwake)
    {
        Job? job = null;
        var worker = 0;
        lock (_gate)
        {
            if (_isDisposed || (!isAwake && !_wake.Wait(0)))
            {
                _waiting--;
                return false;
            }

            foreach (var candidate in _jobs)
            {
                if (candidate.TryJoin(out worker))
                {
                    job = candidate;
                    _waiting--;
                    break;
                }
            }
        }

        if (job == null)
        {
            return true; // The others were faster.
        }

        job.Work(worker);
        job.Leave();
        lock (_gate)
        {
            _waiting++;
        }

        return true;
    }

    private sealed class Job(int parts, int mostWorkers, Action<int, int> work)
    {
        private readonly Lock _failing = new();
        private Exception? _failure;
        private int _failedPart = int.MaxValue;
        private int _helping;
        private int _joined = 1;
        private int _next;

        public int MostWorkers => mostWorkers;

        /// <summary>Called under the lock of the scheduler.</summary>
        public bool TryJoin(out int worker)
        {
            worker = _joined;
            if (_joined >= mostWorkers || Volatile.Read(ref _next) >= parts)
            {
                return false;
            }

            _joined++;
            Interlocked.Increment(ref _helping);
            return true;
        }

        public void Work(int worker)
        {
            while (true)
            {
                var part = Interlocked.Increment(ref _next) - 1;
                if (part >= parts || part < 0)
                {
                    return;
                }

                try
                {
                    work(part, worker);
                }
                catch (Exception exception)
                {
                    lock (_failing)
                    {
                        // Parts are handed out in order, so every part below this one was started and will also get here if it
                        // fails. That is why the lowest one is the same however many cores there are.
                        if (part < _failedPart)
                        {
                            (_failedPart, _failure) = (part, exception);
                        }
                    }

                    Interlocked.Exchange(ref _next, parts);
                }
            }
        }

        public void Leave()
        {
            Interlocked.Decrement(ref _helping);
        }

        public void WaitForHelpers()
        {
            var spin = new SpinWait();
            while (Volatile.Read(ref _helping) > 0)
            {
                spin.SpinOnce(20);
            }
        }

        public void ThrowIfFailed()
        {
            if (_failure != null)
            {
                ExceptionDispatchInfo.Throw(_failure);
            }
        }
    }
}
