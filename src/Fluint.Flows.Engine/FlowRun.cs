//
// FlowRun.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Flows;
using Fluint.Layer.Levels;
using Fluint.Layer.Threading;

namespace Fluint.Flows.Engine;

/// <summary>One run of a flow on a level: its thread, its pace, and what can be asked of it.</summary>
/// <remarks>
///     The thread of the run calculates one tick after the other. Whoever wants something from it only leaves a note under the
///     lock, and the thread looks at the notes between two ticks. That is why a change of the flow can never hit the middle of
///     one.
/// </remarks>
internal sealed class FlowRun
{
    private static readonly TimeSpan ShowEvery = TimeSpan.FromMilliseconds(80);

    // Whoever looks at the grid asks again on every frame.
    private static readonly TimeSpan WishesLast = TimeSpan.FromSeconds(1);

    // How long a box may take to notice that it should stop. After that the run ends without it.
    private static readonly TimeSpan StopPatience = TimeSpan.FromMilliseconds(400);

    // It may be the main thread that waits, so less than a frame.
    private static readonly TimeSpan PausePatience = TimeSpan.FromMilliseconds(10);

    private readonly CancellationTokenSource _cancel = new();
    private readonly IMainThreadDispatcher? _dispatcher;
    private readonly HashSet<int> _ever = [];
    private readonly object _gate = new();
    private readonly LevelLink _link;
    private readonly FlowLimits _limits;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Simulation _simulation;
    private readonly FlowStart _start;
    private readonly Timer _watch;
    private readonly List<Wish> _wishes = [];

    private int _changed;
    private int _changes;
    private FlowState _endState;
    private string? _fingerprint;
    private long _fingerprintAt = -1;
    private int _holds;
    private bool _isAbandoned;
    private bool _isIdle;
    private bool _isPosted;
    private bool _isSettling;
    private bool _isStepping;
    private bool _isStopping;
    private bool _keep = true;
    private TimeSpan _lastShown = -ShowEvery;
    private double _lastTick;
    private int _made;
    private FlowPlan? _next;
    private (TimeSpan At, long Time) _pace;
    private bool _playing;
    private FlowProblem? _problem;
    private IReadOnlyList<FlowProblem> _rejected = [];
    private int _removed;
    private byte[][]? _savedGrid;
    private FlowGridInfo? _savedInfo;
    private double _speed;
    private FlowState _state = FlowState.Playing;
    private TimeSpan? _tickStarted;
    private long _ticks;
    private long? _ticksLeft;
    private long _time;
    private long _waiting;
    private bool _wasTooSlow;

    public FlowRun(FlowStart start, FlowPlan plan, IReadOnlyDictionary<string, FlowDocument> inside, LevelLink link, IFlowGridFactory grids,
        IFlowScheduler scheduler, IMainThreadDispatcher? dispatcher, FlowLimits limits, int cores)
    {
        _start = start;
        _link = link;
        _dispatcher = dispatcher;
        _limits = limits;
        _speed = start.Speed;
        _ticksLeft = start.Ticks;
        _playing = true;
        Flow = plan.Flow;
        Inside = inside;
        Grids = grids;
        var grid = plan.Flow.Grid is { } info ? grids.Create(info) : null;
        _simulation = new Simulation(link.CreateWorld(), grid, Dice.Mix(0x464C4F57, (ulong)start.Seed), limits, scheduler, cores, _cancel.Token);
        _next = plan;
        _watch = new Timer(_ => Watch(), null, 100, 100);
        new Thread(Loop, FlowScheduler.StackSize) { IsBackground = true, Name = "Flow" }.Start();
    }

    /// <summary>The rules that count, or will from the next tick on.</summary>
    public FlowDocument Flow
    {
        get;
        private set;
    }

    /// <summary>The flows inside of it, as they were read.</summary>
    public IReadOnlyDictionary<string, FlowDocument> Inside
    {
        get;
        private set;
    }

    /// <summary>Whether <see cref="Flow" /> came from somewhere else than its file.</summary>
    public bool IsUnsaved
    {
        get;
        private set;
    }

    public LevelLink Link => _link;

    public FlowStart StartedWith => _start;

    private IFlowGridFactory Grids
    {
        get;
    }

    private bool IsRunning => _state == FlowState.Playing;

    private bool IsPaused => IsRunning && _isIdle && (!_playing || _simulation.Plan == null);

    /// <summary>Whether nothing moves and the level shows all of it.</summary>
    private bool IsStill => IsPaused || _state is FlowState.Finished or FlowState.Stopped or FlowState.Failed;

    // ---------------------------------------------------------------------------------------------------------
    // From outside
    // ---------------------------------------------------------------------------------------------------------

    public void Step(int ticks)
    {
        lock (_gate)
        {
            CheckRunning();
            _ticksLeft = ticks;
            _isStepping = true;
            _playing = true;
            Wake();
        }
    }

    public void Pause()
    {
        lock (_gate)
        {
            CheckRunning();
            _playing = false;
            _isStepping = false;
            _ticksLeft = null;
            Wake();

            // Most ticks are over in a moment, and then the answer can already say that it is paused.
            var until = _clock.Elapsed + PausePatience;
            while (!IsPaused && IsRunning && _clock.Elapsed < until)
            {
                Monitor.Wait(_gate, 2);
            }
        }
    }

    public void Play(double? speed)
    {
        lock (_gate)
        {
            CheckRunning();
            _speed = speed ?? _speed;
            _playing = true;
            _isStepping = false;
            _ticksLeft = null;
            _pace = (_clock.Elapsed, _time);
            Wake();
        }
    }

    /// <summary>Goes on by these rules from the next tick on.</summary>
    /// <param name="plan">What to run.</param>
    /// <param name="inside">The flows inside of it.</param>
    /// <param name="isUnsaved">See <see cref="IsUnsaved" />.</param>
    /// <param name="counts">Whether somebody changed the flow, and not only a module.</param>
    public void Accept(FlowPlan plan, IReadOnlyDictionary<string, FlowDocument> inside, bool isUnsaved, bool counts = true)
    {
        lock (_gate)
        {
            CheckRunning();
            _next = plan;
            _rejected = [];
            Flow = plan.Flow;
            Inside = inside;
            IsUnsaved = isUnsaved;
            _changes += counts ? 1 : 0;
            Wake();
        }
    }

    public void Reject(IReadOnlyList<FlowProblem> problems)
    {
        lock (_gate)
        {
            CheckRunning();
            _rejected = problems;
        }
    }

    /// <summary>Ends the run. The level is brought up to date with <see cref="Settle" />.</summary>
    public void Stop(bool keep)
    {
        lock (_gate)
        {
            if (!IsRunning)
            {
                return;
            }

            _isStopping = true;
            _keep = keep;
            _cancel.Cancel();
            Wake();
            var patience = _clock.Elapsed + StopPatience;
            while (IsRunning)
            {
                if (_clock.Elapsed > patience && !_simulation.IsFinishing)
                {
                    Abandon(FlowState.Stopped, null);
                }
                else
                {
                    Monitor.Wait(_gate, 20);
                }
            }
        }
    }

    /// <summary>Waits until nothing moves any more.</summary>
    public void Wait(TimeSpan patience)
    {
        var until = _clock.Elapsed + patience;
        lock (_gate)
        {
            while (!(IsStill || (_state == FlowState.Ending && _dispatcher is not { IsBound: true })))
            {
                var left = until - _clock.Elapsed;
                if (left <= TimeSpan.Zero)
                {
                    return;
                }

                Monitor.Wait(_gate, left < TimeSpan.FromMilliseconds(100) ? left : TimeSpan.FromMilliseconds(100));
            }
        }
    }

    /// <summary>Brings the level up to date after the run has ended. On the main thread, or on any when there is none.</summary>
    public void Settle()
    {
        lock (_gate)
        {
            if (_state != FlowState.Ending || _isSettling)
            {
                return;
            }

            _isSettling = true; // Nobody else does it. The state changes when it is done.
        }

        try
        {
            _link.Finish(_simulation.World, _keep);
        }
        catch (Exception exception)
        {
            _link.Notes.Add($"The result could not be put into the level: {exception.Message}");
        }

        lock (_gate)
        {
            _state = _endState;
            Monitor.PulseAll(_gate);
        }
    }

    public FlowStatus Status()
    {
        lock (_gate)
        {
            var isStill = IsStill;
            if (isStill && _savedGrid == null && _fingerprintAt != _ticks)
            {
                (_fingerprintAt, _fingerprint) = (_ticks, _simulation.Fingerprint());
            }

            return new FlowStatus
            {
                Flow = _start.Path, State = IsPaused ? FlowState.Paused : _state, StartedBy = _link.Starter.User, Time = FlowTime.ToSeconds(_time),
                Ticks = _ticks, Seed = _start.Seed, Speed = _speed, LastTick = Math.Round(_lastTick, 3), Waiting = _waiting, Made = _made, Changed = _changed,
                Removed = _removed, Problem = _problem, Changes = _changes, Rejected = _rejected, Notes = isStill ? [.. _link.Notes] : [],
                Fingerprint = isStill ? _fingerprint : null, Wires = _simulation.Wires(), Boxes = _simulation.Boxes()
            };
        }
    }

    public double[] ReadGrid(string layer)
    {
        lock (_gate)
        {
            if (!IsStill || _simulation.Grid == null && _savedGrid != null)
            {
                throw new LevelEditException("flow_playing", "The grid can only be read while the flow is paused.", "Use flow-pause first.");
            }

            if (_simulation.Grid is not { } grid)
            {
                throw new LevelEditException("no_grid", "The flow has no grid.");
            }

            try
            {
                var values = new double[grid.Info.CellCount];
                grid.Read(grid.LayerOf(layer), new FlowBatch(FlowKind.Cell, 0, values.Length), values);
                return values;
            }
            catch (FlowException exception)
            {
                throw new LevelEditException("no_layer", exception.Message, exception.Hint);
            }
        }
    }

    /// <inheritdoc cref="IFlowRunner.Look" />
    public FlowPicture? Look(string layer, int most)
    {
        lock (_gate)
        {
            var wish = _wishes.Find(wish => wish.Layer == layer && wish.Most == most);
            if (wish == null)
            {
                _wishes.Add(wish = new Wish(layer, most));
            }

            wish.AskedAt = _clock.Elapsed;
            if (_tickStarted == null && !_isAbandoned)
            {
                Paint(wish);
            }

            return wish.Picture;
        }
    }

    /// <summary>Between two ticks, for whoever has looked lately. When ticks follow each other without a pause, nobody else gets to see the grid.</summary>
    private void PaintAll()
    {
        _wishes.RemoveAll(wish => _clock.Elapsed - wish.AskedAt > WishesLast);
        foreach (var wish in _wishes.Where(wish => _clock.Elapsed - wish.PaintedAt > ShowEvery))
        {
            Paint(wish);
        }
    }

    private void Paint(Wish wish)
    {
        if (_simulation.Grid is not { } grid || wish.Picture?.Ticks == _ticks || grid.Info.Layers.All(layer => layer.Name != wish.Layer))
        {
            return;
        }

        wish.PaintedAt = _clock.Elapsed;
        wish.Picture = GridPictures.Of(grid, grid.LayerOf(wish.Layer), wish.Most, _ticks);
    }

    private sealed class Wish(string layer, int most)
    {
        public string Layer => layer;

        public int Most => most;

        public TimeSpan AskedAt
        {
            get;
            set;
        }

        public TimeSpan PaintedAt
        {
            get;
            set;
        } = -ShowEvery;

        public FlowPicture? Picture
        {
            get;
            set;
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Module swaps
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Pauses and lets go of everything that comes from a module.</summary>
    /// <returns>False when a box did not come back in time.</returns>
    public bool LetGo(TimeSpan patience)
    {
        var until = _clock.Elapsed + patience;
        lock (_gate)
        {
            _holds++;
            Wake();
            while (!_isIdle && IsRunning)
            {
                if (_clock.Elapsed > until)
                {
                    _holds--;
                    return false;
                }

                Monitor.Wait(_gate, 20);
            }

            _next = null;
            _simulation.Use(null);
            if (_simulation.Grid is { } grid)
            {
                _savedGrid = [.. Enumerable.Range(0, grid.Info.Layers.Length).Select(grid.Save)];
                _savedInfo = grid.Info;
                _simulation.Grid = null;
            }

            return true;
        }
    }

    /// <summary>Goes on after a swap.</summary>
    /// <param name="plan">The flow with the new boxes, or null when it does not fit them.</param>
    /// <param name="problems">What does not fit. The run then waits, paused, until the flow or the module is changed.</param>
    public void GoOn(FlowPlan? plan, IReadOnlyList<FlowProblem> problems)
    {
        lock (_gate)
        {
            if (_savedGrid is { } saved)
            {
                _simulation.Grid = Restore(_savedInfo!, _savedInfo!, saved);
                _savedGrid = null;
            }

            _holds--;
            _next = plan;
            _rejected = plan == null ? problems : [];
            Wake();
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // The thread of the run
    // ---------------------------------------------------------------------------------------------------------

    private void Loop()
    {
        try
        {
            while (WaitForTick())
            {
                _simulation.Tick();
                if (!Note())
                {
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (_cancel.IsCancellationRequested)
        {
            End(FlowState.Stopped, null);
        }
        catch (FlowException exception)
        {
            End(FlowState.Failed, new FlowProblem(exception.Box, exception.Message, exception.Hint));
        }
        catch (Exception exception)
        {
            End(FlowState.Failed, new FlowProblem("", $"{exception.GetType().Name}: {exception.Message}", "This is a fault in the engine."));
        }
    }

    /// <summary>Does what was asked for and waits for the time of the next tick.</summary>
    /// <returns>False when the run is over.</returns>
    private bool WaitForTick()
    {
        lock (_gate)
        {
            while (true)
            {
                if (_isAbandoned || _isStopping)
                {
                    End(FlowState.Stopped, null);
                    return false;
                }

                TakeNext();

                if (_holds > 0 || _simulation.Plan == null || !_playing)
                {
                    Rest(null);
                    continue;
                }

                if (_ticksLeft <= 0)
                {
                    (_playing, _ticksLeft, _isStepping) = (false, null, false);
                    continue;
                }

                if (_simulation.Next is not { } next || FlowTime.ToSeconds(next) > _start.Until)
                {
                    End(FlowState.Finished, null);
                    return false;
                }

                if (_speed > 0 && !_isStepping)
                {
                    var due = _pace.At + TimeSpan.FromSeconds(FlowTime.ToSeconds(next - _pace.Time) / _speed);
                    var early = due - _clock.Elapsed;
                    if (early > TimeSpan.FromMilliseconds(0.5))
                    {
                        Rest(early);
                        continue;
                    }

                    // Too slow for the clock: go on from here. Catching up would be a burst that nobody asked for.
                    _pace = early < TimeSpan.FromMilliseconds(-50) ? (_clock.Elapsed, next) : _pace;
                }

                _isIdle = false;
                _tickStarted = _clock.Elapsed;
                return true;
            }
        }
    }

    /// <summary>Goes over to the changed flow, if there is one.</summary>
    // On its own, because the caller may wait for a long time, and what it has in its variables would stay in memory with it.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void TakeNext()
    {
        if (_holds == 0 && _next != null)
        {
            FitGrid(_next.Flow.Grid);
            _simulation.Use(_next);
            _next = null;
            _fingerprintAt = -1;
        }
    }

    private void Rest(TimeSpan? time)
    {
        var show = Post();
        _isIdle = true;
        Monitor.PulseAll(_gate);
        var most = TimeSpan.FromSeconds(1);
        most = time < most ? time.Value : most;
        most = show < most ? show.Value : most;
        Monitor.Wait(_gate, most > TimeSpan.FromMilliseconds(1) ? most : TimeSpan.FromMilliseconds(1));
        _isIdle = false;
    }

    /// <summary>Notes what the tick has done.</summary>
    /// <returns>False when the run went on without this thread, because a box took too long.</returns>
    private bool Note()
    {
        lock (_gate)
        {
            if (_isAbandoned)
            {
                return false;
            }

            _lastTick = (_clock.Elapsed - _tickStarted!.Value).TotalMilliseconds;
            _tickStarted = null;
            Count();
            PaintAll();
            _ticksLeft -= 1;
            Post();
            return true;
        }
    }

    private void Count()
    {
        var world = _simulation.World;
        _ticks = _simulation.Ticks;
        _time = _ticks == 0 ? 0 : _simulation.Now;
        _waiting = _simulation.WaitingThings;
        foreach (var number in world.Dirty)
        {
            if (number < world.AtStart)
            {
                _ever.Add(number);
            }
        }

        _made = world.Made;
        _removed = world.Removed;
        _changed = _ever.Count - world.Removed;
        _link.Collect(world);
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
        lock (_gate)
        {
            if (!IsRunning)
            {
                return;
            }
        }

        var isDone = _link.Show();
        lock (_gate)
        {
            _isPosted = false;
            _lastShown = isDone ? _clock.Elapsed : _clock.Elapsed - ShowEvery;
            Post();
        }
    }

    /// <summary>Changes the layers of the grid. The cells of those that stay keep what is in them.</summary>
    private void FitGrid(FlowGridInfo? wanted)
    {
        var old = _simulation.Grid;
        if (wanted == null || (old != null && old.Info.Equals(wanted)))
        {
            return;
        }

        _simulation.Grid = old == null
            ? Grids.Create(wanted)
            : Restore(wanted, old.Info, [.. Enumerable.Range(0, old.Info.Layers.Length).Select(old.Save)]);
    }

    private IFlowGridStore Restore(FlowGridInfo wanted, FlowGridInfo old, byte[][] layers)
    {
        var grid = Grids.Create(wanted);
        IFlowGridStore? source = null;
        for (var i = 0; i < wanted.Layers.Length; i++)
        {
            var from = Array.FindIndex([.. old.Layers], layer => layer.Name == wanted.Layers[i].Name);
            if (from < 0)
            {
                continue;
            }

            if (old.Layers[from].Type == wanted.Layers[i].Type)
            {
                grid.Load(i, layers[from]);
                continue;
            }

            if (source == null)
            {
                source = Grids.Create(old);
                for (var layer = 0; layer < layers.Length; layer++)
                {
                    source.Load(layer, layers[layer]);
                }
            }

            var all = new FlowBatch(FlowKind.Cell, 0, (int)old.CellCount);
            var output = new FlowOutput("", FlowKind.Cell, int.MaxValue);
            source.Read(from, all, output.SendAll(all));
            grid.Write(i, [output.Look()], 0, (parts, work) =>
            {
                for (var part = 0; part < parts; part++)
                {
                    work(part, 0);
                }
            });
        }

        return grid;
    }

    /// <summary>Every tenth of a second: does a tick take too long?</summary>
    private void Watch()
    {
        lock (_gate)
        {
            if (_tickStarted is not { } started || _isAbandoned || !IsRunning)
            {
                return;
            }

            var spent = (_clock.Elapsed - started).TotalSeconds;
            if (spent > _limits.SecondsPerTick && !_wasTooSlow)
            {
                _wasTooSlow = true;
                _problem = new FlowProblem(_simulation.Running ?? "", string.Create(CultureInfo.InvariantCulture, $"One tick took longer than {_limits.SecondsPerTick} seconds."),
                    "The limit is in the settings of flows.");
                _cancel.Cancel();
            }
            else if (_wasTooSlow && spent > _limits.SecondsPerTick + 1 && !_simulation.IsFinishing)
            {
                Abandon(FlowState.Failed, _problem);
            }
        }
    }

    /// <summary>Ends the run although a box is still running. Nothing of what it does can reach the run any more.</summary>
    private void Abandon(FlowState state, FlowProblem? problem)
    {
        if (_simulation.Running is { } box)
        {
            _link.Notes.Add($"\"{box}\" did not stop when it was asked to and may still be using a core until Fluint is closed.");
        }

        End(state, problem);
        _isAbandoned = true;
    }

    private void End(FlowState state, FlowProblem? problem)
    {
        lock (_gate)
        {
            if (_isAbandoned || !IsRunning)
            {
                return;
            }

            if (_wasTooSlow && !_isStopping)
            {
                (state, problem) = (FlowState.Failed, _problem);
            }

            _keep = state == FlowState.Failed ? _start.KeepOnError : _keep;
            _problem = problem;
            _endState = state;
            _state = FlowState.Ending;
            _isIdle = true;
            _tickStarted = null;
            _watch.Dispose();
            Monitor.PulseAll(_gate);
            if (_dispatcher is { IsBound: true })
            {
                _dispatcher.Post(Settle);
            }
        }
    }

    private void CheckRunning()
    {
        if (_isStopping || !IsRunning)
        {
            throw new LevelEditException("flow_ended", $"The flow \"{_start.Path}\" has ended.", "Start it again with flow-start or flow-restart.");
        }
    }

    private void Wake()
    {
        _isIdle = false; // It has something to look at first.
        Monitor.PulseAll(_gate);
    }
}
