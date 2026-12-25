//
// Background.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using Fluint.Layer.Threading;

namespace Fluint.Tasks.Base;

/// <summary>Work beside the picture, on threads.</summary>
public sealed class Background : IBackground
{
    private const int DeepStack = 16 * 1024 * 1024;

    // One of them often uses all cores. With two, a small one does not have to wait for a large one.
    private const int MostPatient = 2;

    private readonly Lock _gate = new();
    private readonly Queue<Work> _patient = [];
    private int _threads;

    public IBackgroundWork Start(string name, Func<bool> step, BackgroundKind kind = BackgroundKind.Usual)
    {
        ArgumentNullException.ThrowIfNull(step);
        var work = new Work(step);
        switch (kind)
        {
            case BackgroundKind.Deep:
                new Thread(work.Run, DeepStack) { IsBackground = true, Name = name }.Start();
                break;
            case BackgroundKind.Patient:
                lock (_gate)
                {
                    _patient.Enqueue(work);
                    if (_threads < MostPatient)
                    {
                        _threads++;
                        new Thread(WorkPatiently) { IsBackground = true, Name = name, Priority = ThreadPriority.BelowNormal }.Start();
                    }
                }

                break;
            default:
                Task.Run(work.Run);
                break;
        }

        return work;
    }

    // A thread ends when there is nothing to do, so a program without such work has none.
    private void WorkPatiently()
    {
        while (RunNext())
        {
        }
    }

    // On its own, so that a thread does not keep the last work, and the module it came from, in memory.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool RunNext()
    {
        Work? work;
        lock (_gate)
        {
            if (!_patient.TryDequeue(out work))
            {
                _threads--;
                return false;
            }
        }

        work.Run();
        return true;
    }

    private sealed class Work(Func<bool> step) : IBackgroundWork
    {
        private readonly ManualResetEventSlim _ended = new();
        private ExceptionDispatchInfo? _problem;
        private Func<bool>? _step = step;

        public bool HasEnded => _ended.IsSet;

        public void Run()
        {
            try
            {
                while (_step!())
                {
                }
            }
            catch (Exception exception)
            {
                _problem = ExceptionDispatchInfo.Capture(exception);
            }
            finally
            {
                _step = null; // Its module may be unloaded, and somebody may keep this.
                _ended.Set();
            }
        }

        public bool Wait(TimeSpan patience)
        {
            if (!_ended.Wait(patience == TimeSpan.MaxValue ? Timeout.InfiniteTimeSpan : patience > TimeSpan.Zero ? patience : TimeSpan.Zero))
            {
                return false;
            }

            _problem?.Throw();
            return true;
        }
    }
}
