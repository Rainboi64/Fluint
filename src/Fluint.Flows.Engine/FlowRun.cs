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
using Fluint.Layer.Scripts;

namespace Fluint.Flows.Engine;

/// <summary>One run of a flow or a script on a level: its pace, and what can be asked of it. Its <see cref="LevelStage" /> lets it go on, together with the others.</summary>
/// <remarks>
///     Whoever wants something from it only leaves a note under the lock of the stage, and the thread of that looks at the notes between two moments.
///     That is why a change of the flow can never hit the middle of one.
/// </remarks>
internal sealed class FlowRun
{
    // Whoever looks at the grid asks again on every frame.
    private static readonly TimeSpan WishesLast = TimeSpan.FromSeconds(1);

    // How long a box may take to notice that it should stop. After that the run ends without it.
    private static readonly TimeSpan StopPatience = TimeSpan.FromMilliseconds(400);

    // It may be the main thread that waits, so less than a frame.
    private static readonly TimeSpan PausePatience = TimeSpan.FromMilliseconds(10);

    private readonly CancellationTokenSource _cancel = new();
    private readonly object _gate;
    private readonly IFlowGridFactory _grids;
    private readonly FlowLimits _limits;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly IFlowSimulation _simulation;
    private readonly List<ScriptSignal> _news = [];
    private readonly List<string> _notes = [];
    private readonly LevelStage _stage;
    private readonly FlowStart _start;
    private readonly List<Wish> _wishes = [];

    private int _changed;
    private int _changes;
    private Ending? _ending;
    private FlowState _endState;
    private string? _fingerprint;
    private long _fingerprintAt = -1;
    private bool _isAbandoned;
    private bool _isOff;
    private bool _isStepping;
    private bool _isStopping;
    private bool _keep = true;
    private double _lastTick;
    private int _made;
    private IFlowProgram? _next;
    private (long At, long Time) _origin;
    private long _pausedAt;
    private bool _playing;
    private FlowProblem? _problem;
    private IReadOnlyList<FlowProblem> _rejected = [];
    private int _removed;
    private byte[][]? _savedGrid;
    private FlowGridInfo? _savedInfo;
    private double _speed;
    private TimeSpan _spent;
    private FlowState _state = FlowState.Playing;
    private TimeSpan? _tickStarted;
    private long _ticks;
    private long? _ticksLeft;
    private long _time;
    private long _waiting;
    private bool _wasTooSlow;

    /// <param name="stage">Where it plays. Nothing may be calculated there now.</param>
    /// <param name="number">Its number there.</param>
    /// <param name="starter">Who starts it.</param>
    /// <param name="start">How. It has a name.</param>
    /// <param name="source">What to play.</param>
    /// <param name="program">The same, prepared.</param>
    /// <param name="grids">Makes its grid.</param>
    /// <param name="limits">What it may use.</param>
    public FlowRun(LevelStage stage, int number, LevelSession starter, FlowStart start, IFlowSource source, IFlowProgram program, IFlowGridFactory grids, FlowLimits limits)
    {
        _stage = stage;
        _gate = stage.Gate;
        _start = start;
        _limits = limits;
        _speed = start.Speed;
        _ticksLeft = start.Ticks;
        _playing = true;
        _grids = grids;
        Number = number;
        Starter = starter;
        Source = source;
        _simulation = source.Simulate(new FlowSimulationStart(stage.World.For(number), source.Grid is { } info ? grids.Create(info) : null, FlowDice.Mix(0x464C4F57, (ulong)start.Seed), start.Settings, limits,
            limits.CoresFor(start.Cores), _cancel.Token));
        _next = program;
        _origin = (stage.TimeFor(IsFree), 0);
    }

    /// <summary>The rules that count, or will from the next moment on.</summary>
    public IFlowSource Source
    {
        get;
        private set;
    }

    public int Number
    {
        get;
    }

    /// <summary>Its place among the others. One that is started again keeps it.</summary>
    public int Order
    {
        get;
        set;
    }

    public string Name => _start.Name!;

    public LevelSession Starter
    {
        get;
    }

    public LevelStage Stage => _stage;

    public FlowLimits Limits => _limits;

    public FlowStart StartedWith => _start;

    /// <summary>What it left in the level, once it has ended and that is done.</summary>
    public Ending? Result => _state == FlowState.Ending ? null : _ending;

    public bool IsRunning => _state == FlowState.Playing;

    public bool IsPaused => IsRunning && !IsInMoment && !_isStopping && _next == null && (!_playing || !_simulation.IsReady);

    /// <summary>Whether it wants to end between two moments.</summary>
    public bool IsStopping => _isStopping;

    /// <summary>Whether it does not look at the clock.</summary>
    public bool IsFree => _speed <= 0 || _isStepping;

    /// <summary>When it wants to go on, on the clock of the stage or on that of the free ones. Null while it does not.</summary>
    public long? Due
    {
        get;
        private set;
    }

    /// <summary>Whether it is part of the moment that is being calculated.</summary>
    public bool IsInMoment
    {
        get;
        set;
    }

    /// <summary>Why it cannot go on, found while a moment was calculated.</summary>
    public (FlowState State, FlowProblem? Problem)? Failure
    {
        get;
        private set;
    }

    public bool HasMore => _simulation.HasMore;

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
            var time = TimeNow();
            (_ticksLeft, _isStepping, _playing) = (ticks, true, true);
            _origin = (_stage.TimeFor(true), time);
            _stage.Wake();
        }
    }

    public void Pause()
    {
        lock (_gate)
        {
            CheckRunning();
            _pausedAt = TimeNow();
            (_playing, _isStepping, _ticksLeft) = (false, false, null);
            _stage.Wake();

            // Most moments are over quickly, and then the answer can already say that it is paused.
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
            var time = TimeNow();
            (_speed, _playing, _isStepping, _ticksLeft) = (speed ?? _speed, true, false, null);
            _origin = (_stage.TimeFor(IsFree), time);
            _stage.Wake();
        }
    }

    /// <summary>Goes on by these rules from the next moment on.</summary>
    public void Accept(IFlowSource source, IFlowProgram program)
    {
        lock (_gate)
        {
            CheckRunning();
            _next = program;
            _rejected = [];
            Source = source;
            _changes++;
            _stage.Wake();
        }
    }

    /// <summary>Tells it that something has happened, as soon as the moment is over.</summary>
    /// <returns>Whether it listens to anything, or may do so.</returns>
    public bool Tell(ScriptSignal signal)
    {
        lock (_gate)
        {
            if (!IsRunning || _isStopping)
            {
                return false;
            }

            _news.Add(signal);
            _stage.Wake();
            return !_simulation.IsReady || _simulation.IsListening; // One that was just started does not know its rules yet.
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

    /// <summary>Ends the run. The level is brought up to date with <see cref="LevelStage.Settle" />.</summary>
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
            _stage.Wake();
            var patience = _clock.Elapsed + StopPatience;
            while (IsRunning)
            {
                if (!_stage.IsInMoment)
                {
                    _stage.End(this, FlowState.Stopped, null);
                }
                else if (_clock.Elapsed > patience && _tickStarted != null)
                {
                    _stage.Abandon(this, FlowState.Stopped, null);
                    patience = _clock.Elapsed + StopPatience; // The others still finish the moment.
                }
                else if (_clock.Elapsed > patience && _stage.IsCalculating)
                {
                    return; // Another one takes long. This one ends as soon as that has finished.
                }
                else
                {
                    Monitor.Wait(_gate, 20);
                }
            }
        }
    }

    /// <summary>Waits until nothing moves any more.</summary>
    /// <param name="patience">How long at most.</param>
    /// <param name="settles">Whether somebody else brings the level up to date, so that it is worth waiting for that too.</param>
    public void Wait(TimeSpan patience, bool settles)
    {
        var until = _clock.Elapsed + patience;
        lock (_gate)
        {
            while (!(IsStill || (_state == FlowState.Ending && !settles)))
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

    public FlowStatus Status()
    {
        lock (_gate)
        {
            var isStill = IsStill;
            if (IsPaused && _savedGrid == null)
            {
                Print();
            }

            var isShown = isStill && (!IsRunning || _fingerprintAt == _stage.Moments);
            return new FlowStatus
            {
                Flow = _start.Path, Name = Name, State = IsPaused ? FlowState.Paused : IsRunning && _isStopping ? FlowState.Ending : _state, StartedBy = Starter.User, Time = FlowTime.ToSeconds(_time),
                Ticks = _ticks, Seed = _start.Seed, Speed = _speed, LastTick = Math.Round(_lastTick, 3), Waiting = _waiting, Made = _made, Changed = _changed,
                Removed = _removed, Problem = _problem, Changes = _changes, Rejected = _rejected, Notes = isStill ? [.. _notes] : [],
                Fingerprint = isShown ? _fingerprint : null, Wires = _simulation.Wires(), Boxes = _simulation.Boxes(), Variables = _simulation.Variables(isStill && _savedGrid == null)
            };
        }
    }

    /// <summary>Calculates the fingerprint. The objects are part of it, so there is none while others move them.</summary>
    private void Print()
    {
        if (_fingerprintAt != _stage.Moments && _stage.IsStillBut(this))
        {
            (_fingerprintAt, _fingerprint) = (_stage.Moments, _simulation.Fingerprint());
        }
    }

    public double[] ReadGrid(string layer)
    {
        lock (_gate)
        {
            if (!IsStill || _simulation.Grid == null && _savedGrid != null)
            {
                throw new LevelEditException("flow_playing", $"The grid can only be read while the {Source.Kind} is paused.", $"Use {Source.Kind}-pause first.");
            }

            if (_simulation.Grid is not { } grid)
            {
                throw new LevelEditException("no_grid", $"The {Source.Kind} has no grid.");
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
            if (!IsInMoment && !_isAbandoned)
            {
                Paint(wish);
            }

            return wish.Picture;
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
        } = -LevelStage.ShowEvery;

        public FlowPicture? Picture
        {
            get;
            set;
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Module swaps. Nothing is calculated meanwhile, and the caller has the lock.
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Lets go of everything that comes from a module.</summary>
    public void LetGo()
    {
        _next = null;
        _simulation.Use(null);
        if (_simulation.Grid is { } grid)
        {
            _savedGrid = [.. Enumerable.Range(0, grid.Info.Layers.Length).Select(grid.Save)];
            _savedInfo = grid.Info;
            _simulation.Grid = null;
        }
    }

    /// <summary>Goes on after a swap.</summary>
    /// <param name="program">The rules with the new boxes, or null when they do not fit them.</param>
    /// <param name="problems">What does not fit. The run then waits, paused, until the flow or the module is changed.</param>
    public void GoOn(IFlowProgram? program, IReadOnlyList<FlowProblem> problems)
    {
        if (_savedGrid is { } saved)
        {
            _simulation.Grid = Restore(_savedInfo!, _savedInfo!, saved);
            _savedGrid = null;
        }

        if (program == null && !_isOff)
        {
            (_isOff, _pausedAt) = (true, _playing ? TimeNow() : _pausedAt);
        }

        _next = program;
        _rejected = program == null ? problems : [];
    }

    // ---------------------------------------------------------------------------------------------------------
    // For the stage. The caller has the lock, except where it says so.
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Does what was asked for, and finds out when it wants to go on.</summary>
    public void Prepare()
    {
        Due = null;
        TakeNext();
        TakeNews();
        if (!_simulation.IsReady || !_playing)
        {
            return;
        }

        if (_ticksLeft <= 0)
        {
            (_playing, _ticksLeft, _isStepping, _pausedAt) = (false, null, false, _time);
            return;
        }

        if (_simulation.Next == null && _simulation.IsListening && _start.Until == null)
        {
            return; // Until somebody tells it something.
        }

        if (_simulation.Next is not { } next || FlowTime.ToSeconds(next) > _start.Until)
        {
            _stage.End(this, FlowState.Finished, null);
            return;
        }

        Due = _origin.At + (long)Math.Round((next - _origin.Time) / Pace);
    }

    /// <summary>Calculates the next moment. Without the lock.</summary>
    /// <returns>False when the run went on without this thread, because a box took too long.</returns>
    public bool Calculate()
    {
        lock (_gate)
        {
            _tickStarted = _clock.Elapsed;
        }

        var failure = Guard(_simulation.Calculate);
        lock (_gate)
        {
            if (_isAbandoned)
            {
                return false;
            }

            _spent += _clock.Elapsed - _tickStarted!.Value;
            _tickStarted = null;
            Failure = failure;
            return true;
        }
    }

    /// <summary>Carries it out. Without the lock.</summary>
    public void Finish()
    {
        var started = _clock.Elapsed;
        Failure = Guard(_simulation.Finish);
        _spent += _clock.Elapsed - started;
    }

    /// <summary>Notes what the moment has done.</summary>
    public void Note()
    {
        (_lastTick, _spent) = (_spent.TotalMilliseconds, TimeSpan.Zero);
        Count();
        _pausedAt = Math.Max(_pausedAt, _time);
        _ticksLeft -= 1;

        // When moments follow each other without a pause, nobody else gets to see the grid.
        _wishes.RemoveAll(wish => _clock.Elapsed - wish.AskedAt > WishesLast);
        foreach (var wish in _wishes.Where(wish => _clock.Elapsed - wish.PaintedAt > LevelStage.ShowEvery))
        {
            Paint(wish);
        }
    }

    /// <summary>Whether a box is taking too long. After some time it is asked to stop, and after some more the run ends without it.</summary>
    public void Watch()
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
        else if (_wasTooSlow && spent > _limits.SecondsPerTick + 1)
        {
            _stage.Abandon(this, FlowState.Failed, _problem);
        }
    }

    /// <summary>The run ends although a box is still running. Nothing of what that does can reach the run any more.</summary>
    public void Abandon(FlowState state, FlowProblem? problem)
    {
        if (_simulation.Running is { } box)
        {
            _notes.Add($"\"{box}\" did not stop when it was asked to and may still be using a core until Fluint is closed.");
        }

        _tickStarted = null;
        _isAbandoned = true;
        Failure = (state, problem);
    }

    /// <summary>It is over. The objects are as they were after its last whole moment.</summary>
    /// <returns>What is to be done in the level now.</returns>
    public Ending End(FlowState state, FlowProblem? problem)
    {
        if (_wasTooSlow && !_isStopping)
        {
            (state, problem) = (FlowState.Failed, _problem);
        }

        Count();
        if (!_isAbandoned && _savedGrid == null)
        {
            _fingerprintAt = -1;
            _fingerprint = null;
            Print();
        }

        _keep = state == FlowState.Failed ? _start.KeepOnError : _keep;
        (_problem, _endState, _state, Due) = (problem, state, FlowState.Ending, null);
        return _ending = new Ending(Name, Source.Label, Starter, _stage.World.End(Number, _keep), _keep, _notes);
    }

    /// <summary>The level is up to date.</summary>
    public void SetSettled()
    {
        _state = _endState;
    }

    private double Pace => _speed > 0 ? _speed : 1;

    /// <summary>Where it is between two moments, so that those that are paused and go on together stay together.</summary>
    private long TimeNow()
    {
        if (!_playing || _isOff)
        {
            return _pausedAt;
        }

        var time = _origin.Time + (long)Math.Round((_stage.TimeFor(IsFree) - _origin.At) * Pace);
        var next = !IsInMoment && _simulation.IsReady && _simulation.Next is { } coming ? coming : _time;
        return Math.Clamp(time, _time, Math.Max(_time, next));
    }

    /// <summary>Goes over to the changed flow, if there is one.</summary>
    // On its own, because the caller may wait for a long time, and what it has in its variables would stay in memory with it.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void TakeNext()
    {
        if (_next == null)
        {
            return;
        }

        FitGrid(Source.Grid);
        _simulation.Use(_next);
        _next = null;
        _fingerprintAt = -1;
        if (_isOff)
        {
            _origin = (_stage.TimeFor(IsFree), _pausedAt);
            _isOff = false;
        }
    }

    private void TakeNews()
    {
        if (_news.Count == 0)
        {
            return;
        }

        // It may have waited for a long time, and what it is told happens now and not when it last did something.
        var isIdle = _simulation.Next == null;
        foreach (var signal in _news)
        {
            _simulation.Tell(signal);
        }

        _news.Clear();
        if (isIdle && _simulation.Next is { } next)
        {
            _origin = (_stage.TimeFor(IsFree), next);
        }
    }

    private (FlowState State, FlowProblem? Problem)? Guard(Action action)
    {
        try
        {
            action();
            return null;
        }
        catch (OperationCanceledException) when (_cancel.IsCancellationRequested)
        {
            return (FlowState.Stopped, null);
        }
        catch (FlowException exception)
        {
            return (FlowState.Failed, new FlowProblem(exception.Box, exception.Message, exception.Hint));
        }
        catch (Exception exception)
        {
            return (FlowState.Failed, new FlowProblem("", $"{exception.GetType().Name}: {exception.Message}", "This is a fault in the engine."));
        }
    }

    private void Count()
    {
        _ticks = _simulation.Ticks;
        _time = _ticks == 0 ? 0 : _simulation.Now;
        _waiting = _simulation.WaitingThings;
        var tally = _stage.World.TallyOf(Number);
        (_made, _removed, _changed) = (tally.Made, tally.Removed, tally.Touched.Count - tally.Removed);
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
            ? _grids.Create(wanted)
            : Restore(wanted, old.Info, [.. Enumerable.Range(0, old.Info.Layers.Length).Select(old.Save)]);
    }

    private IFlowGridStore Restore(FlowGridInfo wanted, FlowGridInfo old, byte[][] layers)
    {
        var grid = _grids.Create(wanted);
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
                source = _grids.Create(old);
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

    private void CheckRunning()
    {
        if (_isStopping || !IsRunning)
        {
            throw new LevelEditException("flow_ended", $"The {Source.Kind} \"{_start.Path}\" has ended.", $"Start it again with {Source.Kind}-start or {Source.Kind}-restart.");
        }
    }
}
