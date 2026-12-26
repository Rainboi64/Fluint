//
// Slices.cs
//
// Copyright (C) 2026 Yaman Alhalabi

#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using Fluint.Layer.Threading;

namespace Fluint.Windowing.Browser;

/// <summary>Work beside the picture where there is only one thread: a slice of it after every frame.</summary>
/// <param name="time">The clock. A test brings its own.</param>
public sealed class Slices(TimeProvider? time) : IBackground
{
    // As the threads of the desktop do.
    private const int MostPatient = 2;

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly List<Work> _works = [];
    private long? _ends;
    private int _next;

    public Slices() : this(null)
    {
    }

    /// <summary>How many have not ended yet.</summary>
    public int Count => _works.Count;

    public bool HasThreads => false;

    public IBackgroundWork Start(string name, Func<bool> step, BackgroundKind kind = BackgroundKind.Usual)
    {
        ArgumentNullException.ThrowIfNull(step);
        var work = new Work(this, name, step, kind);
        _works.Add(work);
        return work;
    }

    /// <summary>Goes on with everything, one step of each in turn, until the time is over. At least one step is done, or nothing would ever end on a slow computer.</summary>
    public void Run(TimeSpan budget)
    {
        if (_works.Count == 0 || _ends != null)
        {
            return;
        }

        _ends = _time.GetTimestamp() + (long)(budget.TotalSeconds * _time.TimestampFrequency);
        try
        {
            do
            {
                Next()?.Step();
            } while (_works.Count > 0 && !IsOver);
        }
        finally
        {
            _ends = null;
        }
    }

    private bool IsOver => _ends is { } ends && _time.GetTimestamp() >= ends;

    private Work? Next()
    {
        for (var i = 0; i < _works.Count; i++)
        {
            var at = (_next + i) % _works.Count;
            if (_works[at] is var work && (work.Kind != BackgroundKind.Patient || IsTurnOf(work)))
            {
                _next = at + 1;
                return work;
            }
        }

        return null;
    }

    // Whoever comes next stays the next one.
    private void Remove(Work work)
    {
        var at = _works.IndexOf(work);
        _works.RemoveAt(at);
        _next -= at < _next ? 1 : 0;
    }

    private bool IsTurnOf(Work wanted)
    {
        var before = 0;
        foreach (var work in _works)
        {
            if (work == wanted)
            {
                return true;
            }

            if (work.Kind == BackgroundKind.Patient && ++before == MostPatient)
            {
                return false;
            }
        }

        return false;
    }

    private sealed class Work(Slices owner, string name, Func<bool> step, BackgroundKind kind) : IBackgroundWork
    {
        private bool _isRunning;
        private ExceptionDispatchInfo? _problem;
        private Func<bool>? _step = step;

        public BackgroundKind Kind => kind;

        public bool HasEnded => _step == null;

        public void Step()
        {
            if (_isRunning)
            {
                throw new InvalidOperationException($"\"{name}\" waits for itself.");
            }

            _isRunning = true;
            var goesOn = false;
            try
            {
                goesOn = _step!();
            }
            catch (Exception exception)
            {
                _problem = ExceptionDispatchInfo.Capture(exception);
            }
            finally
            {
                _isRunning = false;
            }

            if (!goesOn)
            {
                _step = null;
                owner.Remove(this);
            }
        }

        // Nobody else does it meanwhile, so whoever waits does it. In a slice only as long as that lasts, unless they cannot go on without it.
        public bool Wait(TimeSpan patience)
        {
            var began = owner._time.GetTimestamp();
            while (!HasEnded)
            {
                if (patience <= TimeSpan.Zero)
                {
                    return false;
                }

                Step();
                if (!HasEnded && patience != TimeSpan.MaxValue && (owner.IsOver || owner._time.GetElapsedTime(began) >= patience))
                {
                    return false;
                }
            }

            _problem?.Throw();
            return true;
        }
    }
}
