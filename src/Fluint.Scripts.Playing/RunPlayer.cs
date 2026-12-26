//
// RunPlayer.cs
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
using Fluint.Layer.Ecs;
using Fluint.Layer.Playing;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Localization;
using Fluint.Layer.Modularity;
using Fluint.Layer.Scripts;
using Fluint.Layer.Threading;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Scripts.Playing;

/// <summary>Keeps the runs of every level.</summary>
/// <remarks>
///     <b>Module swaps.</b> Everything is paused between two moments and lets go of all boxes. After the swap what is played is
///     prepared again with the boxes there are then, and the runs go on where they were. If one does not fit any more, for example
///     because a port is gone, it stays paused and says so. When this module is replaced, or the one that knows what is
///     played, the runs end and keep what they have made.
/// </remarks>
public sealed class RunPlayer(ICellGridFactory grids, ILevelEditor? editor = null, IMainThreadDispatcher? dispatcher = null, IConfigurationManager? configuration = null,
    IPrefabs? prefabs = null, IBackground? background = null)
    : IRunPlayer, IModuleUser, IDisposable
{
    // How long the others may take to come to the end of their moment before one more joins them.
    private static readonly TimeSpan Patience = TimeSpan.FromMilliseconds(400);

    private const string FilesOfPrefabs = LevelFiles.PrefabExtension;

    // The runs belong to the level: when nobody has the level any more, all of it goes.
    private readonly ConditionalWeakTable<LevelDocument, LevelRuns> _levels = [];

    private ILevelEditor Editor => editor ?? throw new LevelEditException("not_loaded", $"This needs {nameof(ILevelEditor)}, which no loaded module provides.");

    public RunStatus Start(LevelSession session, RunStart start, IPlaySource source)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(source);
        var level = _levels.GetOrCreateValue(session.Document);
        Settle(level);
        start = start with { Name = NameFor(level, start) };
        var limits = RunLimits.For(start.Limits, configuration);
        return Begin(level, session, start, source, source.Prepare(limits, out var problems) ?? throw ScriptProblem.ToException(source.Kind, source.Path, problems), limits, null).Status();
    }

    public IPlaySource? SourceOf(RunTarget run)
    {
        return Find(run)?.Source;
    }

    public RunStatus Step(RunTarget run, int ticks)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(ticks, 1);
        return Do(run, found => found.Step(ticks));
    }

    public RunStatus Pause(RunTarget run)
    {
        return Do(run, found => found.Pause());
    }

    public RunStatus Play(RunTarget run, double? speed = null)
    {
        return speed is null or (>= 0 and <= 1e6)
            ? Do(run, found => found.Play(speed))
            : throw new LevelEditException("invalid_speed", "The speed is a number of at least 0.", "1 is the speed of the clock, 0 is as fast as possible.");
    }

    public RunStatus Stop(RunTarget run, bool keep = true)
    {
        return Do(run, found => Stop(found, keep));
    }

    public int Tell(RunTarget runs, ScriptSignal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        return Those(runs).Count(run => run.Tell(signal));
    }

    public RunStatus Change(RunTarget run, Func<IPlaySource> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        return Do(run, found => Change(found, read));
    }

    public RunStatus Restart(RunTarget target, long? seed = null)
    {
        var run = Need(target);
        var before = Settled(run);
        if (!before.HasEnded)
        {
            Stop(run, false);
        }
        else if (run.Result is { Step: { } step } result)
        {
            TakeBack(target.Level, run, step, result.Changed);
        }

        var limits = RunLimits.For(run.StartedWith.Limits, configuration);
        var source = run.Source;
        IPlayProgram? program = null;
        IReadOnlyList<ScriptProblem> rejected = [];
        try
        {
            source = source.Reload();
            program = source.Prepare(limits, out var problems);
            rejected = program == null ? [.. problems.Where(problem => problem.IsError)] : [];
        }
        catch (LevelEditException exception)
        {
            rejected = [new ScriptProblem("", exception.Message, exception.Hint)];
        }

        if (program == null)
        {
            // Its file is wrong now. What it ran with was right once, and is still here.
            source = run.Source;
            program = source.Prepare(limits, out var problems) ?? throw ScriptProblem.ToException(source.Kind, source.Path, problems);
        }

        var start = run.StartedWith with { Seed = seed ?? run.StartedWith.Seed, Speed = before.Speed, Ticks = before.State == RunState.Paused ? 0 : run.StartedWith.Ticks };
        var next = Begin(_levels.GetOrCreateValue(target.Level), run.Starter, start, source, program, limits, run);
        if (rejected.Count > 0)
        {
            next.Reject(rejected);
        }

        return next.Status();
    }

    public RunStatus? GetStatus(RunTarget run)
    {
        return Find(run) is { } found ? Settled(found) : null;
    }

    public IReadOnlyList<RunStatus> GetAll(RunTarget runs)
    {
        return [.. Those(runs).Select(Settled)];
    }

    public IReadOnlyList<RunStatus> All(RunTarget runs, Func<RunTarget, RunStatus> action, bool withEnded = false)
    {
        ArgumentNullException.ThrowIfNull(action);
        var those = Those(runs).Where(run => withEnded || run.IsRunning).ToList();

        // Without waiting for ever: when a box hangs, stopping still has to work.
        var held = those.Select(run => run.Stage).Distinct().Select(stage => stage.Hold(Patience)).ToList();
        try
        {
            return [.. those.Select(run => action(runs with { Name = run.Name }))];
        }
        finally
        {
            held.ForEach(hold => hold?.Dispose());
        }
    }

    public RunStatus Wait(RunTarget run, TimeSpan patience)
    {
        if (dispatcher is { IsBound: true, IsMainThread: true })
        {
            throw new InvalidOperationException("The main thread shows what the run does. It cannot wait for it.");
        }

        return Do(run, found => found.Wait(patience, dispatcher is { IsBound: true }));
    }

    public double[] ReadGrid(RunTarget run, string layer)
    {
        ArgumentNullException.ThrowIfNull(layer);
        return Need(run).ReadGrid(layer);
    }

    public void End(IModule owner)
    {
        foreach (var (_, level) in _levels.ToList())
        {
            foreach (var run in level.All.Where(run => run.Source.Owner == owner))
            {
                Stop(run, true);
                level.Remove(run);
            }
        }
    }

    /// <inheritdoc />
    public IDisposable StopUsing(IReadOnlyCollection<IModule> leaving, TimeSpan patience)
    {
        var pause = new SwapPause();
        foreach (var (_, level) in _levels)
        {
            if (level.Stage is not { } stage)
            {
                continue;
            }

            if (stage.Hold(patience) is not { } hold)
            {
                var busy = stage.Busy ?? level.All.First();
                pause.Dispose();
                throw new ModuleException($"The {busy.Source.Kind} \"{busy.Name}\" is in the middle of a tick that takes long. Pause or stop it first.");
            }

            stage.LetGo();
            pause.Add(stage, hold);
        }

        return pause;
    }

    public void Dispose()
    {
        foreach (var (_, level) in _levels)
        {
            foreach (var run in level.All)
            {
                Stop(run, true);
            }

            level.Stage?.Dispose();
        }

        _levels.Clear();
    }

    private PacedRun Begin(LevelRuns level, LevelSession session, RunStart start, IPlaySource source, IPlayProgram program, RunLimits limits, PacedRun? before)
    {
        if (background is { HasThreads: false })
        {
            throw new LevelEditException("no_threads", $"A {source.Kind} cannot run on its own in a browser yet.", "Put it on an object, and it runs when the level plays.");
        }

        session.Document.Sharing?.RequireBuild(session); // Said now and not when the run has ended.
        Settle(level);
        if (level.Stage is not { IsInUse: true } stage)
        {
            level.Stage?.Dispose();
            level.Stage = stage = new LevelStage(session.Document, Editor, dispatcher);
            if (before == null)
            {
                level.Clear(); // They were kept to look at, until something new begins.
            }
        }

        Know(stage, session.Document, source, start.Settings);
        if (stage.Hold(Patience) is not { } hold)
        {
            var busy = stage.Busy ?? level.All.First();
            throw new LevelEditException("run_busy", $"The {busy.Source.Kind} \"{busy.Name}\" is in the middle of a moment that takes long.", $"Try again, or pause it first with {busy.Source.Kind}-pause.");
        }

        using (hold)
        {
            var run = stage.Add(number => new PacedRun(stage, number, session, start, source, program, grids, limits), before);
            level.Add(run, before);
            return run;
        }
    }

    /// <summary>Reads the prefabs that it may make copies of, because its own thread never opens a file.</summary>
    private void Know(LevelStage stage, LevelDocument level, IPlaySource source, PropertyMap settings)
    {
        var paths = source.Prefabs.Concat(settings.Select(setting => ScriptTypes.Read(ScriptTypes.Text, setting.Value) as string ?? "").Where(text => text.EndsWith(FilesOfPrefabs, StringComparison.OrdinalIgnoreCase)));
        foreach (var path in paths.Distinct(StringComparer.Ordinal))
        {
            var content = (prefabs ?? throw new LevelEditException("not_loaded", $"This needs {nameof(IPrefabs)}, which no loaded module provides.")).Require(level, path);
            stage.World.Know(path, content);
        }
    }

    /// <summary>The name that was asked for, or that of the file with a number when others have it.</summary>
    private static string NameFor(LevelRuns level, RunStart start)
    {
        bool IsTaken(string name)
        {
            return level.All.Any(run => run.IsRunning && string.Equals(run.Name, name, StringComparison.OrdinalIgnoreCase));
        }

        if (start.Name?.Trim() is { Length: > 0 } wanted)
        {
            return !IsTaken(wanted) ? wanted : throw new LevelEditException("name_taken", $"\"{wanted}\" is running on this level.", "Give the new one another name, or stop that one first.");
        }

        var name = ScriptFiles.TitleOf(start.Path);
        return !IsTaken(name) ? name : Enumerable.Range(2, int.MaxValue - 2).Select(number => $"{name} {number}").First(other => !IsTaken(other));
    }

    /// <summary>Undoes what a run has left in the level. What others are doing to the same objects stays.</summary>
    private void TakeBack(LevelDocument level, PacedRun run, LevelUndoStep step, IReadOnlySet<StableId> changed)
    {
        var starter = run.Starter;
        if (starter.History.Undo.LastOrDefault() == step)
        {
            var undo = () => { Editor.Undo(starter); };
            if (_levels.GetOrCreateValue(level).Stage is not { IsInUse: true } stage)
            {
                undo();
                return;
            }

            using (stage.Hold(Patience) ?? throw new LevelEditException("run_busy", "Another one is in the middle of a moment that takes long.", "Try again, or pause it first."))
            {
                stage.Without(changed, undo);
            }
        }
        else if (!starter.History.Redo.Any(undone => undone.Label == step.Label))
        {
            throw new LevelEditException("changed_since", $"Something else was changed after the {run.Source.Kind} had ended.",
                $"Undo that first, or start the {run.Source.Kind} again as it is with {run.Source.Kind}-start.");
        }
    }

    private void Change(PacedRun run, Func<IPlaySource> read)
    {
        IPlaySource source;
        IPlayProgram? program;
        IReadOnlyList<ScriptProblem> problems;
        try
        {
            source = read();
            program = source.Prepare(run.Limits, out problems);
            if (program != null)
            {
                Know(run.Stage, run.Starter.Document, source, run.StartedWith.Settings);
            }
        }
        catch (LevelEditException exception)
        {
            run.Reject([new ScriptProblem("", exception.Message, exception.Hint)]);
            return;
        }

        if (program == null)
        {
            run.Reject([.. problems.Where(problem => problem.IsError)]);
        }
        else if (run.Source.Grid is { } old && !(source.Grid is { } wanted && (old with { Layers = wanted.Layers }).Equals(wanted)))
        {
            run.Reject([new ScriptProblem("", $"The size, the place and the edge of the grid cannot change while the {source.Kind} runs, because its cells would lose their places.",
                $"Use {source.Kind}-restart. What the cells hold can be changed.")]);
        }
        else
        {
            run.Accept(source, program);
        }
    }

    private void Stop(PacedRun run, bool keep)
    {
        run.Stop(keep);
        OnMainThread(run.Stage.Settle);
    }

    private IReadOnlyList<PacedRun> Those(RunTarget target)
    {
        ArgumentNullException.ThrowIfNull(target.Level);
        return _levels.TryGetValue(target.Level, out var level)
            ? [.. level.All.Where(run => (target.Kind == null || run.Source.Kind == target.Kind) && (target.Name == null || string.Equals(run.Name, target.Name, StringComparison.OrdinalIgnoreCase)))]
            : [];
    }

    /// <summary>The one that is meant, or null when there is none.</summary>
    private PacedRun? Find(RunTarget target)
    {
        var all = Those(target);
        var active = all.Where(run => run.IsRunning).ToList();
        if (active.Count > 1)
        {
            throw new LevelEditException("several", $"{active.Count} are running on this level: {string.Join(", ", active.Select(run => $"\"{run.Name}\""))}.", "Say which one by its name.");
        }

        // The one that was started last is what somebody means who does not say it.
        return active.FirstOrDefault() ?? all.MaxBy(run => run.Number);
    }

    private PacedRun Need(RunTarget target)
    {
        if (Find(target) is { } run)
        {
            return run;
        }

        var others = Those(target.Level);
        if (target.Name is { } name && others.FirstOrDefault(other => string.Equals(other.Name, name, StringComparison.OrdinalIgnoreCase)) is not { } named)
        {
            var known = others.Where(other => target.Kind == null || other.Source.Kind == target.Kind).Select(other => $"\"{other.Name}\"").ToList();
            throw new LevelEditException("no_run", $"Nothing called \"{name}\" was started on this level.", known.Count == 0 ? "Nothing was started." : $"There is {string.Join(", ", known)}.");
        }

        var other = others.FirstOrDefault(other => target.Name == null || string.Equals(other.Name, target.Name, StringComparison.OrdinalIgnoreCase));
        throw (target.Kind, other) switch
        {
            (null, _) => new LevelEditException("not_started", "Nothing was started on this level.", "Use script-start."),
            (var kind, null) => new LevelEditException($"no_{kind}", $"No {kind} was started on this level.", $"Use {kind}-start."),
            var (kind, _) => new LevelEditException($"no_{kind}", $"What runs on this level is the {other.Source.Kind} \"{other.Name}\".", $"Use {other.Source.Kind}-change and the other commands that begin with {other.Source.Kind}-.")
        };
    }

    private RunStatus Do(RunTarget target, Action<PacedRun> action)
    {
        var run = Need(target);
        action(run);
        return Settled(run);
    }

    /// <summary>With no main loop there is nobody else who could bring the level up to date.</summary>
    private RunStatus Settled(PacedRun run)
    {
        if (dispatcher is not { IsBound: true })
        {
            run.Stage.Settle();
        }

        return run.Status();
    }

    private void Settle(LevelRuns level)
    {
        if (level.Stage is { } stage)
        {
            OnMainThread(stage.Settle);
        }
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

    /// <summary>What was started on a level, those that have ended too, in the order in which it counts.</summary>
    private sealed class LevelRuns
    {
        private readonly Lock _gate = new();
        private PacedRun[] _runs = [];

        public IReadOnlyList<PacedRun> All => _runs;

        /// <summary>Where they play. Those that have ended may belong to another one.</summary>
        public LevelStage? Stage
        {
            get;
            set;
        }

        public void Add(PacedRun run, PacedRun? before)
        {
            lock (_gate)
            {
                // One that has ended gives its name to the new one.
                _runs = [.. _runs.Where(other => other != before && !string.Equals(other.Name, run.Name, StringComparison.OrdinalIgnoreCase)).Append(run).OrderBy(other => other.Order)];
            }
        }

        public void Remove(PacedRun run)
        {
            lock (_gate)
            {
                _runs = [.. _runs.Where(other => other != run)];
            }
        }

        public void Clear()
        {
            _runs = [];
        }
    }

    private sealed class SwapPause : IDisposable
    {
        private readonly List<(LevelStage Stage, IDisposable Hold)> _held = [];

        public void Add(LevelStage stage, IDisposable hold)
        {
            _held.Add((stage, hold));
        }

        public void Dispose()
        {
            foreach (var (stage, hold) in _held)
            {
                stage.GoOn();
                hold.Dispose();
            }

            _held.Clear();
        }
    }
}
