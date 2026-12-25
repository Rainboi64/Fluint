//
// LevelStage.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Playing;
using Fluint.Layer.Threading;

namespace Fluint.Scripts.Playing;

/// <summary>Everything that plays on one level: one world, one clock and one thread, so that any number of runs get along.</summary>
/// <remarks>
///     <para>
///         <b>Order.</b> A moment is a point on the clock, and all runs that want to do something at exactly that point are part of it. First each of them calculates, from
///         how everything was before. Then what they want is carried out, in the order in which they were started. The number of cores has no part in
///         any of this, and neither has how fast the computer is: when it is too slow, the clock waits for all of them alike.
///     </para>
///     <para>
///         <b>Runs that are as fast as possible</b> or are stepped through do not look at the clock. They have one of their own, that jumps from moment to moment.
///     </para>
///     <para>
///         <b>A box that hangs</b> would hold up all others, because they share the thread. So after a time its run ends without it, and another thread goes on
///         with the rest of the moment.
///     </para>
/// </remarks>
internal sealed class LevelStage : IDisposable
{
    public static readonly TimeSpan ShowEvery = TimeSpan.FromMilliseconds(80);

    // Later than this, and the clock is put back. Catching up would be a burst that nobody asked for.
    private const long MostLate = 50_000;

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly IMainThreadDispatcher? _dispatcher;
    private readonly Queue<(PacedRun Run, Ending Ending)> _endings = [];
    private readonly LevelLink _link;
    private readonly List<PacedRun> _runs = [];
    private readonly Timer _watch;

    // The moment that is calculated: who is part of it, and who of them is at work.
    private List<PacedRun> _round = [];
    private int _at;

    private long _free;
    private int _generation;
    private bool _hasThread;
    private int _holds;
    private bool _isPosted;
    private bool _isSettling;
    private TimeSpan _lastShown = -ShowEvery;
    private int _numbers;
    private long _setBack;
    private long _stoodAt;
    private bool _wasFree;

    public LevelStage(LevelDocument level, ILevelEditor editor, IMainThreadDispatcher? dispatcher)
    {
        _dispatcher = dispatcher;
        _link = new LevelLink(level, editor);
        World = _link.CreateWorld();
        _watch = new Timer(_ => Watch(), null, 100, 100);
    }

    /// <summary>For everything in here and in the runs. Whoever has it while <see cref="IsInMoment" /> is false has the world for itself.</summary>
    public object Gate
    {
        get;
    } = new();

    public World World
    {
        get;
    }

    /// <summary>How often something has happened.</summary>
    public long Moments
    {
        get;
        private set;
    }

    public bool IsInMoment
    {
        get;
        private set;
    }

    /// <summary>Whether boxes are at work, which can take long, and not only what they want is carried out.</summary>
    public bool IsCalculating
    {
        get;
        private set;
    }

    /// <summary>Whether something goes on here.</summary>
    public bool IsInUse
    {
        get
        {
            lock (Gate)
            {
                return _runs.Count > 0 || _endings.Count > 0;
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // From outside
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>The time now, in microseconds. It stands still while somebody holds everything.</summary>
    /// <param name="isFree">For those that do not look at the clock.</param>
    public long TimeFor(bool isFree)
    {
        return isFree ? _free : (_holds > 0 ? _stoodAt : (long)_clock.Elapsed.TotalMicroseconds) - _setBack;
    }

    /// <summary>Adds a run. On the main thread, while the stage is held.</summary>
    /// <param name="make">Makes it, with this number.</param>
    /// <param name="before">In place of which one, or null to come last.</param>
    /// <returns>It is going on already.</returns>
    public PacedRun Add(Func<int, PacedRun> make, PacedRun? before = null)
    {
        Settle();
        lock (Gate)
        {
            if (_numbers > 0)
            {
                _link.Sync(World);
            }

            Moments++; // Others may have changed the objects.
            var run = make(++_numbers);
            run.Order = before?.Order ?? _numbers;
            var place = _runs.FindIndex(other => other.Order > run.Order);
            _runs.Insert(place < 0 ? _runs.Count : place, run);
            SetStarters();
            if (!_hasThread)
            {
                _hasThread = true;
                StartThread();
            }

            Wake();
            return run;
        }
    }

    /// <summary>Changes objects of the level as if nothing was playing on it. On the main thread, while the stage is held.</summary>
    public void Without(IReadOnlySet<StableId> ids, Action change)
    {
        Settle();
        lock (Gate)
        {
            _link.Without(World, ids, change);
            Moments++;
            Collect();
        }
    }

    /// <summary>Nothing moves until the result is disposed, and the clock stands still.</summary>
    /// <returns>Null when a box did not come back in time.</returns>
    public IDisposable? Hold(TimeSpan patience)
    {
        var until = _clock.Elapsed + patience;
        lock (Gate)
        {
            if (_holds++ == 0)
            {
                _stoodAt = (long)_clock.Elapsed.TotalMicroseconds;
            }

            while (IsInMoment)
            {
                if (_clock.Elapsed > until)
                {
                    Release();
                    return null;
                }

                Monitor.Wait(Gate, 20);
            }

            return new Held(this);
        }
    }

    /// <summary>Lets go of everything that comes from modules. While the stage is held.</summary>
    public void LetGo()
    {
        lock (Gate)
        {
            foreach (var run in _runs)
            {
                run.LetGo();
            }
        }
    }

    /// <summary>Goes on after a swap, with what the modules have now.</summary>
    public void GoOn()
    {
        PacedRun[] runs;
        lock (Gate)
        {
            runs = [.. _runs];
        }

        foreach (var run in runs)
        {
            // From what was read before: whether a file was changed meanwhile has nothing to do with the module.
            var program = run.Source.Prepare(run.Limits, out var problems);
            lock (Gate)
            {
                run.GoOn(program, [.. problems.Where(problem => problem.IsError)]);
            }
        }
    }

    /// <summary>The run in whose boxes the time is spent right now, or null.</summary>
    public PacedRun? Busy
    {
        get
        {
            lock (Gate)
            {
                return IsCalculating && _at < _round.Count ? _round[_at] : null;
            }
        }
    }

    /// <summary>Whether nothing else moves the objects.</summary>
    public bool IsStillBut(PacedRun run)
    {
        return _runs.All(other => other == run || other.IsPaused);
    }

    /// <summary>Tells the thread that there is something to look at. With the lock.</summary>
    public void Wake()
    {
        Monitor.PulseAll(Gate);
    }

    /// <summary>Brings the level up to date after runs have ended. On the main thread, or on any when there is none.</summary>
    public void Settle()
    {
        while (true)
        {
            (PacedRun Run, Ending Ending) next;
            bool isLast;
            lock (Gate)
            {
                // In the order in which they ended, because a later one may go on from what an earlier one has left.
                if (_isSettling || !_endings.TryPeek(out next))
                {
                    return;
                }

                _isSettling = true; // Nobody else does it.
                isLast = _runs.Count == 0 && _endings.Count == 1;
            }

            try
            {
                _link.Settle(next.Ending, isLast);
            }
            catch (Exception exception)
            {
                next.Ending.Notes.Add($"The result could not be put into the level: {exception.Message}");
            }

            lock (Gate)
            {
                _isSettling = false;
                _endings.Dequeue();
                next.Run.SetSettled();
                SetStarters();
                Wake();
            }
        }
    }

    public void Dispose()
    {
        _watch.Dispose();
    }

    // ---------------------------------------------------------------------------------------------------------
    // The end of a run. With the lock.
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Ends a run between two moments, or where its changes would come in this one.</summary>
    public void End(PacedRun run, RunState state, ScriptProblem? problem)
    {
        run.IsInMoment = false;
        Collect();
        _endings.Enqueue((run, run.End(state, problem)));
        _runs.Remove(run);
        Moments++;
        Collect();
        Wake();
        if (_dispatcher is { IsBound: true })
        {
            _dispatcher.Post(Settle);
        }
    }

    /// <summary>Goes on without a run whose box does not come back.</summary>
    public void Abandon(PacedRun run, RunState state, ScriptProblem? problem)
    {
        run.Abandon(state, problem);
        _generation++;
        _at++;
        StartThread();
    }

    // ---------------------------------------------------------------------------------------------------------
    // The thread
    // ---------------------------------------------------------------------------------------------------------

    private void StartThread()
    {
        var generation = _generation;
        new Thread(() => Loop(generation), CoreScheduler.StackSize) { IsBackground = true, Name = "Script" }.Start();
    }

    private void Loop(int generation)
    {
        while (IsInMoment || WaitForMoment(generation))
        {
            // What was left by a thread that hangs is finished first.
            if (!Calculate(generation))
            {
                return;
            }

            Finish();
        }
    }

    /// <summary>Does what was asked for and waits for the next moment.</summary>
    /// <returns>False when nothing plays any more.</returns>
    private bool WaitForMoment(int generation)
    {
        lock (Gate)
        {
            while (true)
            {
                if (generation != _generation)
                {
                    return false;
                }

                foreach (var run in _runs.Where(run => run.IsStopping).ToArray())
                {
                    End(run, RunState.Stopped, null);
                }

                if (_runs.Count == 0)
                {
                    _hasThread = false;
                    Wake();
                    return false;
                }

                if (_holds > 0)
                {
                    Rest(null);
                    continue;
                }

                foreach (var run in _runs.ToArray())
                {
                    run.Prepare();
                }

                if (_runs.Count == 0)
                {
                    continue;
                }

                if (Choose() is { } wait)
                {
                    Rest(wait);
                    continue;
                }

                foreach (var run in _round)
                {
                    run.IsInMoment = true;
                }

                (_at, IsInMoment, IsCalculating) = (0, true, true);
                return true;
            }
        }
    }

    /// <summary>Finds out who is part of the next moment.</summary>
    /// <returns>How long to wait before that, or null when it is time.</returns>
    private TimeSpan? Choose()
    {
        var clocked = _runs.Where(run => run is { Due: not null, IsFree: false }).ToList();
        var free = _runs.Where(run => run is { Due: not null, IsFree: true }).ToList();
        var next = clocked.Count == 0 ? long.MaxValue : clocked.Min(run => run.Due!.Value);
        var late = clocked.Count == 0 ? long.MinValue : TimeFor(false) - next;

        // Half a millisecond early is as good as it gets with a thread that sleeps. They take turns, so that neither kind waits for ever.
        var isTime = late >= -500 && (free.Count == 0 || _wasFree);
        if (isTime)
        {
            _setBack += late > MostLate ? late : 0;
            _round = clocked.FindAll(run => run.Due == next);
            _wasFree = false;
            return null;
        }

        if (free.Count == 0)
        {
            return clocked.Count == 0 ? TimeSpan.MaxValue : TimeSpan.FromMicroseconds(-late);
        }

        _free = Math.Max(_free, free.Min(run => run.Due!.Value));
        _round = free.FindAll(run => run.Due <= _free);
        _wasFree = true;
        return null;
    }

    private void Rest(TimeSpan? time)
    {
        var show = Post();
        Monitor.PulseAll(Gate);
        var most = TimeSpan.FromSeconds(1);
        most = time < most ? time.Value : most;
        most = show < most ? show.Value : most;
        Monitor.Wait(Gate, most > TimeSpan.FromMilliseconds(1) ? most : TimeSpan.FromMilliseconds(1));
    }

    /// <summary>All of them calculate, and nobody sees anything of the others.</summary>
    /// <returns>False when another thread goes on, because a box took too long.</returns>
    private bool Calculate(int generation)
    {
        while (true)
        {
            PacedRun run;
            lock (Gate)
            {
                if (generation != _generation)
                {
                    return false;
                }

                if (_at >= _round.Count)
                {
                    IsCalculating = false;
                    return true;
                }

                run = _round[_at];
            }

            if (!run.Calculate())
            {
                return false;
            }

            lock (Gate)
            {
                _at++;
            }
        }
    }

    /// <summary>What they want is carried out, one after the other.</summary>
    private void Finish()
    {
        foreach (var run in _round)
        {
            if (run.Failure == null)
            {
                run.Finish();
            }

            if (run.Failure is var (state, problem))
            {
                lock (Gate)
                {
                    End(run, state, problem);
                }
            }
        }

        lock (Gate)
        {
            Moments++;
            var goesOn = _round.FindAll(run => run is { IsRunning: true, IsStopping: false, HasMore: true });
            foreach (var run in _round.Where(run => run.IsRunning && !goesOn.Contains(run)))
            {
                run.IsInMoment = false;
                run.Note();
            }

            Collect();
            (_round, _at, IsInMoment, IsCalculating) = (goesOn, 0, goesOn.Count > 0, goesOn.Count > 0);
            Post();
            Wake();
        }
    }

    private void Collect()
    {
        _link.Collect(World, number => _runs.Find(run => run.Number == number)?.Name ?? "");
    }

    /// <summary>Asks the main thread to show what is new, if there is one and it is time.</summary>
    /// <returns>How long until it is time, or null when there is nothing to show.</returns>
    private TimeSpan? Post()
    {
        if (_isPosted || _dispatcher is not { IsBound: true } || !_link.HasPending)
        {
            return null;
        }

        var early = _lastShown + ShowEvery - _clock.Elapsed;
        if (early > TimeSpan.Zero)
        {
            return early;
        }

        _isPosted = true;
        _dispatcher.Post(Show);
        return null;
    }

    private void Show()
    {
        bool isOver;
        lock (Gate)
        {
            isOver = _runs.Count == 0;
        }

        var isDone = isOver || _link.Show();
        lock (Gate)
        {
            _isPosted = false;
            _lastShown = isDone ? _clock.Elapsed : _clock.Elapsed - ShowEvery;
            Post();
        }
    }

    private void Watch()
    {
        lock (Gate)
        {
            if (IsCalculating && _at < _round.Count)
            {
                _round[_at].Watch();
            }
        }
    }

    private void SetStarters()
    {
        if (_endings.Count == 0)
        {
            _link.SetStarters([.. _runs.Select(run => run.Starter)], _runs.FirstOrDefault()?.Source.Label ?? "");
        }
    }

    private void Release()
    {
        if (--_holds == 0)
        {
            _setBack += (long)_clock.Elapsed.TotalMicroseconds - _stoodAt;
        }

        Wake();
    }

    private sealed class Held(LevelStage stage) : IDisposable
    {
        private bool _isOver;

        public void Dispose()
        {
            lock (stage.Gate)
            {
                if (!_isOver)
                {
                    _isOver = true;
                    stage.Release();
                }
            }
        }
    }
}
