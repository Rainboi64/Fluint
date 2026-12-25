//
// FlowPlayer.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using Fluint.Layer;
using Fluint.Layer.Configuration;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Flows;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Localization;
using Fluint.Layer.Modularity;
using Fluint.Layer.Threading;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Flows.Engine;

/// <summary>Keeps the run of every level.</summary>
/// <remarks>
///     <b>Module swaps.</b> Every run is paused between two ticks and lets go of all boxes. After the swap what it plays is
///     prepared again with the boxes there are then, and the run goes on where it was. If it does not fit any more, for example
///     because a port is gone, the run stays paused and says so. When this module is replaced, or the one that knows what is
///     played, the runs end and keep what they have made.
/// </remarks>
public sealed class FlowPlayer(IFlowGridFactory grids, ILevelEditor? editor = null, IMainThreadDispatcher? dispatcher = null, IConfigurationManager? configuration = null)
    : IFlowPlayer, IModuleUser, IDisposable
{
    // The run belongs to the level: when nobody has the level any more, both go.
    private readonly ConditionalWeakTable<LevelDocument, FlowRun> _runs = [];

    private ILevelEditor Editor => editor ?? throw new LevelEditException("not_loaded", $"This needs {nameof(ILevelEditor)}, which no loaded module provides.");

    public FlowStatus Start(LevelSession session, FlowStart start, IFlowSource source)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(source);
        if (Find(session.Document) is { } running && !Settled(running).HasEnded)
        {
            throw new LevelEditException("flow_running", $"The {running.Source.Kind} \"{running.StartedWith.Path}\" is running on this level.", $"Stop it first with {running.Source.Kind}-stop.");
        }

        var limits = FlowLimits.For(start.Limits, configuration);
        return Begin(session, start, source, source.Prepare(limits, out var problems) ?? throw FlowProblem.ToException(source.Kind, source.Path, problems), limits);
    }

    public IFlowSource? SourceOf(LevelDocument level)
    {
        return Find(level)?.Source;
    }

    public FlowStatus Step(LevelDocument level, int ticks)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(ticks, 1);
        return Do(level, run => run.Step(ticks));
    }

    public FlowStatus Pause(LevelDocument level)
    {
        return Do(level, run => run.Pause());
    }

    public FlowStatus Play(LevelDocument level, double? speed = null)
    {
        return speed is null or (>= 0 and <= 1e6)
            ? Do(level, run => run.Play(speed))
            : throw new LevelEditException("invalid_speed", "The speed is a number of at least 0.", "1 is the speed of the clock, 0 is as fast as possible.");
    }

    public FlowStatus Stop(LevelDocument level, bool keep = true)
    {
        return Do(level, run =>
        {
            run.Stop(keep);
            OnMainThread(run.Settle);
        });
    }

    public FlowStatus Change(LevelDocument level, Func<IFlowSource> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        return Do(level, run => Change(run, read));
    }

    public FlowStatus Restart(LevelDocument level, long? seed = null)
    {
        var run = Need(level);
        var before = Settled(run);
        if (!before.HasEnded)
        {
            run.Stop(false);
            OnMainThread(run.Settle);
        }
        else if (run.Link.Step is { } step)
        {
            var starter = run.Link.Starter;
            if (starter.History.Undo.LastOrDefault() == step)
            {
                Editor.Undo(starter);
            }
            else if (!starter.History.Redo.Any(undone => undone.Label == step.Label))
            {
                throw new LevelEditException("changed_since", $"Something else was changed after the {run.Source.Kind} had ended.",
                    $"Undo that first, or start the {run.Source.Kind} again as it is with {run.Source.Kind}-start.");
            }
        }

        var limits = FlowLimits.For(run.StartedWith.Limits, configuration);
        var source = run.Source;
        IFlowProgram? program = null;
        IReadOnlyList<FlowProblem> rejected = [];
        try
        {
            source = source.Reload();
            program = source.Prepare(limits, out var problems);
            rejected = program == null ? [.. problems.Where(problem => problem.IsError)] : [];
        }
        catch (LevelEditException exception)
        {
            rejected = [new FlowProblem("", exception.Message, exception.Hint)];
        }

        if (program == null)
        {
            // Its file is wrong now. What it ran with was right once, and is still here.
            source = run.Source;
            program = source.Prepare(limits, out var problems) ?? throw FlowProblem.ToException(source.Kind, source.Path, problems);
        }

        var start = run.StartedWith with { Seed = seed ?? run.StartedWith.Seed, Speed = before.Speed, Ticks = before.State == FlowState.Paused ? 0 : run.StartedWith.Ticks };
        Begin(run.Link.Starter, start, source, program, limits);
        var next = Need(level);
        if (rejected.Count > 0)
        {
            next.Reject(rejected);
        }

        return next.Status();
    }

    public FlowStatus? GetStatus(LevelDocument level)
    {
        return Find(level) is { } run ? Settled(run) : null;
    }

    public FlowStatus Wait(LevelDocument level, TimeSpan patience)
    {
        if (dispatcher is { IsBound: true, IsMainThread: true })
        {
            throw new InvalidOperationException("The main thread shows what the flow does. It cannot wait for it.");
        }

        return Do(level, run => run.Wait(patience));
    }

    public double[] ReadGrid(LevelDocument level, string layer)
    {
        ArgumentNullException.ThrowIfNull(layer);
        return Need(level).ReadGrid(layer);
    }

    public FlowPicture? Look(LevelDocument level, string layer, int most = 48)
    {
        ArgumentNullException.ThrowIfNull(layer);
        return Find(level)?.Look(layer, Math.Clamp(most, 1, 512));
    }

    public void End(IModule owner)
    {
        foreach (var (level, run) in _runs.ToList())
        {
            if (run.Source.Owner == owner)
            {
                run.Stop(true);
                OnMainThread(run.Settle);
                _runs.Remove(level);
            }
        }
    }

    /// <inheritdoc />
    public IDisposable StopUsing(IReadOnlyCollection<IModule> leaving, TimeSpan patience)
    {
        var paused = new List<FlowRun>();
        foreach (var (_, run) in _runs)
        {
            if (run.LetGo(patience))
            {
                paused.Add(run);
                continue;
            }

            GoOn(paused);
            throw new ModuleException($"The {run.Source.Kind} \"{run.StartedWith.Path}\" is in the middle of a tick that takes long. Pause or stop it first.");
        }

        return new SwapPause(paused);
    }

    public void Dispose()
    {
        foreach (var (_, run) in _runs)
        {
            run.Stop(true);
            OnMainThread(run.Settle);
        }

        _runs.Clear();
    }

    private FlowStatus Begin(LevelSession session, FlowStart start, IFlowSource source, IFlowProgram program, FlowLimits limits)
    {
        var run = new FlowRun(start, source, program, new LevelLink(session, Editor, FlowFiles.NameOf(start.Path), source.Label), grids, dispatcher, limits);
        _runs.AddOrUpdate(session.Document, run);
        return run.Status();
    }

    private static void Change(FlowRun run, Func<IFlowSource> read)
    {
        IFlowSource source;
        IFlowProgram? program;
        IReadOnlyList<FlowProblem> problems;
        try
        {
            source = read();
            program = source.Prepare(run.Limits, out problems);
        }
        catch (LevelEditException exception)
        {
            run.Reject([new FlowProblem("", exception.Message, exception.Hint)]);
            return;
        }

        if (program == null)
        {
            run.Reject([.. problems.Where(problem => problem.IsError)]);
        }
        else if (run.Source.Grid is { } old && !(source.Grid is { } wanted && (old with { Layers = wanted.Layers }).Equals(wanted)))
        {
            run.Reject([new FlowProblem("", $"The size, the place and the edge of the grid cannot change while the {source.Kind} runs, because its cells would lose their places.",
                $"Use {source.Kind}-restart. What the cells hold can be changed.")]);
        }
        else
        {
            run.Accept(source, program);
        }
    }

    private static void GoOn(IEnumerable<FlowRun> runs)
    {
        // One that has ended belonged to the module that is gone.
        foreach (var run in runs.Where(run => run.IsRunning))
        {
            // From what was read before: whether a file was changed meanwhile has nothing to do with the module.
            var program = run.Source.Prepare(run.Limits, out var problems);
            run.GoOn(program, [.. problems.Where(problem => problem.IsError)]);
        }
    }

    private FlowRun? Find(LevelDocument level)
    {
        ArgumentNullException.ThrowIfNull(level);
        return _runs.TryGetValue(level, out var run) ? run : null;
    }

    private FlowRun Need(LevelDocument level)
    {
        return Find(level) ?? throw new LevelEditException("no_flow", "Nothing was started on this level.", "Use script-start or flow-start.");
    }

    private FlowStatus Do(LevelDocument level, Action<FlowRun> action)
    {
        var run = Need(level);
        action(run);
        return Settled(run);
    }

    /// <summary>With no main loop there is nobody else who could bring the level up to date.</summary>
    private FlowStatus Settled(FlowRun run)
    {
        if (dispatcher is not { IsBound: true })
        {
            run.Settle();
        }

        return run.Status();
    }

    private void OnMainThread(Action action)
    {
        if (dispatcher == null)
        {
            action();
        }
        else
        {
            dispatcher.Invoke(action);
        }
    }

    private sealed class SwapPause(List<FlowRun> paused) : IDisposable
    {
        public void Dispose()
        {
            GoOn(paused);
            paused.Clear();
        }
    }
}
