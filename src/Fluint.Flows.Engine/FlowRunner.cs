//
// FlowRunner.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using Fluint.Layer;
using Fluint.Layer.Configuration;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Flows;
using Fluint.Layer.Levels;
using Fluint.Layer.Localization;
using Fluint.Layer.Modularity;
using Fluint.Layer.Threading;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Flows.Engine;

/// <summary>Finds the boxes, prepares flows, and keeps the run of every level.</summary>
/// <remarks>
///     <b>Module swaps.</b> Every run is paused between two ticks and lets go of all boxes. After the swap the flow is prepared
///     again with the boxes there are then, and the run goes on where it was. If it does not fit any more, for example because a
///     port is gone, the run stays paused and says so. When this module itself is replaced, the runs end and keep what they
///     have made.
/// </remarks>
public sealed class FlowRunner : IFlowRunner, IModuleUser, IDisposable
{
    private readonly IConfigurationManager? _configuration;
    private readonly IMainThreadDispatcher? _dispatcher;
    private readonly ILevelEditor? _editor;
    private readonly IFlowFormat _format;
    private readonly IFlowGridFactory _grids;
    private readonly ILocalizationManager? _language;
    private readonly IVirtualFileSystem? _project;

    // The run belongs to the level: when nobody has the level any more, both go.
    private readonly ConditionalWeakTable<LevelDocument, FlowRun> _runs = [];
    private readonly IFlowScheduler _scheduler;
    private readonly InstancedView<Dictionary<string, NodeType>> _types;

    public FlowRunner(ModulePacket packet, IFlowFormat format, IFlowGridFactory grids, IFlowScheduler scheduler, ILevelEditor? editor = null,
        IVirtualFileSystem? project = null, IMainThreadDispatcher? dispatcher = null, ILocalizationManager? language = null,
        IConfigurationManager? configuration = null)
    {
        _types = packet.ViewInstances(NodeType.Find);
        _format = format;
        _grids = grids;
        _scheduler = scheduler;
        _editor = editor;
        _project = project;
        _dispatcher = dispatcher;
        _language = language;
        _configuration = configuration;
    }

    public IReadOnlyList<FlowNodeInfo> GetNodes()
    {
        var types = _types.Value;
        var nodes = types.Values.Select(type => type.Info).ToList();
        foreach (var file in _project == null ? [] : FlowFiles.In(_project))
        {
            try
            {
                nodes.Add(FlowCompiler.Describe(file.Path, Load(file.Path), types));
            }
            catch (LevelEditException exception)
            {
                nodes.Add(new FlowNodeInfo(file.Path, exception.Message, [], [], [], false, false, true));
            }
        }

        return [.. nodes.OrderBy(node => node.IsFlow).ThenBy(node => node.Name, StringComparer.Ordinal)];
    }

    public IReadOnlyList<FlowProblem> Check(string path)
    {
        Compile(path, Load(path), LimitsOf(null), out _, out var problems);
        return problems;
    }

    public IReadOnlyList<FlowProblem> Check(FlowDocument flow)
    {
        ArgumentNullException.ThrowIfNull(flow);
        Compile(null, flow, LimitsOf(null), out _, out var problems);
        return problems;
    }

    public FlowStatus Start(LevelSession session, FlowStart start)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(start);
        if (Find(session.Document) is { } running && !Settled(running).HasEnded)
        {
            throw new LevelEditException("flow_running", $"The flow \"{running.StartedWith.Path}\" is running on this level.", "Stop it first with flow-stop.");
        }

        var limits = LimitsOf(start.Limits);
        var plan = Compile(start.Path, start.Flow ?? Load(start.Path), limits, out var inside, out var problems) ?? throw Invalid(start.Path, problems);
        return Begin(session, start, plan, inside, limits);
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

    public FlowStatus Change(LevelDocument level, FlowDocument? flow = null)
    {
        return Do(level, run => Change(run, flow));
    }

    public FlowStatus Restart(LevelDocument level)
    {
        var run = Need(level);
        var before = Settled(run);
        if (!before.HasEnded)
        {
            // An edit that is not finished yet must not get in the way: then the last one that worked counts.
            if (!run.IsUnsaved && run.StartedWith.Flow == null)
            {
                Change(run, null);
            }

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
                throw new LevelEditException("changed_since", "Something else was changed after the flow had ended.", "Undo that first, or start the flow again as it is with flow-start.");
            }
        }

        var limits = LimitsOf(run.StartedWith.Limits);
        var rejected = run.Status().Rejected;
        var flow = run.Flow;
        if (before.HasEnded && !run.IsUnsaved && run.StartedWith.Flow == null)
        {
            try
            {
                flow = Load(run.StartedWith.Path);
            }
            catch (LevelEditException exception)
            {
                rejected = [new FlowProblem("", exception.Message, exception.Hint)];
            }
        }

        var plan = Compile(run.StartedWith.Path, flow, limits, out var inside, out var problems);
        if (plan == null)
        {
            // Its file is wrong now. What it ran with was right once, and is still here.
            rejected = problems;
            inside = run.Inside;
            plan = new FlowCompiler(_types.Value, path => run.Inside.GetValueOrDefault(path) ?? Load(path), limits).Compile(run.StartedWith.Path, run.Flow, out problems)
                   ?? throw Invalid(run.StartedWith.Path, problems);
        }

        var start = run.StartedWith with { Speed = before.Speed, Ticks = before.State == FlowState.Paused ? 0 : run.StartedWith.Ticks };
        Begin(run.Link.Starter, start, plan, inside, limits);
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
        if (_dispatcher is { IsBound: true, IsMainThread: true })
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
            throw new ModuleException($"The flow \"{run.StartedWith.Path}\" is in the middle of a tick that takes long. Pause or stop it first.");
        }

        return new SwapPause(this, paused);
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

    private ILevelEditor Editor => _editor ?? throw new LevelEditException("not_loaded", $"This needs {nameof(ILevelEditor)}, which no loaded module provides.");

    private static LevelEditException Invalid(string path, IReadOnlyList<FlowProblem> problems)
    {
        var errors = problems.Where(problem => problem.IsError).ToList();
        var first = errors[0];
        return new LevelEditException("invalid_flow", $"\"{path}\" cannot run. {(first.Box.Length > 0 ? $"{first.Box}: " : "")}{first.Message}{(errors.Count > 1 ? $" There are {errors.Count - 1} more errors; flow-check shows them." : "")}",
            first.Hint);
    }

    private FlowStatus Begin(LevelSession session, FlowStart start, FlowPlan plan, IReadOnlyDictionary<string, FlowDocument> inside, FlowLimits limits)
    {
        var name = FlowFiles.NameOf(start.Path);
        var label = string.Format(CultureInfo.CurrentCulture, _language?.Fetch("flows.step", "Flow {0}") ?? "Flow {0}", name);
        var wanted = start.Cores ?? limits.Cores;
        var cores = Math.Clamp(wanted <= 0 ? Environment.ProcessorCount : wanted, 1, 256);
        var run = new FlowRun(start, plan, inside, new LevelLink(session, Editor, name, label), _grids, _scheduler, _dispatcher, limits, cores);
        _runs.AddOrUpdate(session.Document, run);
        return run.Status();
    }

    private void Change(FlowRun run, FlowDocument? flow)
    {
        FlowPlan? plan;
        IReadOnlyDictionary<string, FlowDocument> inside;
        IReadOnlyList<FlowProblem> problems;
        try
        {
            plan = Compile(run.StartedWith.Path, flow ?? Load(run.StartedWith.Path), LimitsOf(run.StartedWith.Limits), out inside, out problems);
        }
        catch (LevelEditException exception)
        {
            run.Reject([new FlowProblem("", exception.Message, exception.Hint)]);
            return;
        }

        if (plan == null)
        {
            run.Reject([.. problems.Where(problem => problem.IsError)]);
        }
        else if (run.Flow.Grid is { } old && !(plan.Flow.Grid is { } wanted && (old with { Layers = wanted.Layers }).Equals(wanted)))
        {
            run.Reject([new FlowProblem("", "The size, the place and the edge of the grid cannot change while the flow runs, because its cells would lose their places.", "Use flow-restart. Layers can be added and removed.")]);
        }
        else
        {
            run.Accept(plan, inside, flow != null);
        }
    }

    private void GoOn(IEnumerable<FlowRun> runs)
    {
        foreach (var run in runs)
        {
            // From what was read before: whether a file was changed meanwhile has nothing to do with the module.
            var plan = new FlowCompiler(_types.Value, path => run.Inside.GetValueOrDefault(path) ?? Load(path), LimitsOf(run.StartedWith.Limits))
                .Compile(run.StartedWith.Path, run.Flow, out var problems);
            run.GoOn(plan, [.. problems.Where(problem => problem.IsError)]);
        }
    }

    private FlowPlan? Compile(string? path, FlowDocument flow, FlowLimits limits, out IReadOnlyDictionary<string, FlowDocument> inside, out IReadOnlyList<FlowProblem> problems)
    {
        var read = new Dictionary<string, FlowDocument>(StringComparer.Ordinal);
        inside = read;
        return new FlowCompiler(_types.Value, LoadOnce, limits).Compile(path, flow, out problems);

        FlowDocument LoadOnce(string other)
        {
            if (!read.TryGetValue(other, out var document))
            {
                read.Add(other, document = Load(other));
            }

            return document;
        }
    }

    private FlowDocument Load(string path)
    {
        var project = _project ?? throw new LevelEditException("not_loaded", $"This needs {nameof(IVirtualFileSystem)}, which no loaded module provides.");
        if (!FlowFiles.IsFlow(path))
        {
            throw new LevelEditException("invalid_path", $"\"{path}\" does not end in {FlowFiles.Extension}.", "A flow is a file like \"flows/life.flow\".");
        }

        if (project.Find(path) is not { IsFolder: false })
        {
            var known = FlowFiles.In(project).Select(file => file.Path).ToList();
            throw new LevelEditException("no_file", $"There is no flow \"{path}\".", known.Count == 0 ? "The project has no flows yet. Write one with file-write." : $"There are {string.Join(", ", known)}.");
        }

        return _format.Read(path, project.Read(path));
    }

    private FlowLimits LimitsOf(FlowLimits? own)
    {
        var limits = own ?? _configuration?.Get<FlowLimits>() ?? new FlowLimits();

        // A person can write anything into the file. With 0 or less no flow would run at all.
        return new FlowLimits
        {
            Cores = limits.Cores, Boxes = Math.Max(1, limits.Boxes), Cells = Math.Max(1, limits.Cells), Depth = Math.Max(1, limits.Depth),
            MadeObjects = Math.Max(0, limits.MadeObjects), SecondsPerTick = limits.SecondsPerTick > 0 ? limits.SecondsPerTick : 10,
            ThingsPerWire = Math.Max(1, limits.ThingsPerWire), WaitingThings = Math.Max(1, limits.WaitingThings)
        };
    }

    private FlowRun? Find(LevelDocument level)
    {
        ArgumentNullException.ThrowIfNull(level);
        return _runs.TryGetValue(level, out var run) ? run : null;
    }

    private FlowRun Need(LevelDocument level)
    {
        return Find(level) ?? throw new LevelEditException("no_flow", "No flow was started on this level.", "Use flow-start.");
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
        if (_dispatcher is not { IsBound: true })
        {
            run.Settle();
        }

        return run.Status();
    }

    private void OnMainThread(Action action)
    {
        if (_dispatcher == null)
        {
            action();
        }
        else
        {
            _dispatcher.Invoke(action);
        }
    }

    private sealed class SwapPause(FlowRunner runner, List<FlowRun> paused) : IDisposable
    {
        public void Dispose()
        {
            runner.GoOn(paused);
        }
    }
}
