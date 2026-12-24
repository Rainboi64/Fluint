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

/// <summary>Finds the boxes, prepares flows, and keeps the run of every level.</summary>
/// <remarks>
///     <b>Module swaps.</b> Every run is paused between two ticks and lets go of all boxes. After the swap the flow is prepared
///     again with the boxes there are then, and the run goes on where it was. If it does not fit any more, for example because a
///     port is gone, the run stays paused and says so. When this module itself is replaced, the runs end and keep what they
///     have made.
/// </remarks>
public sealed class FlowRunner : IFlowRunner, IModuleUser, IDisposable
{
    // For looking whether a living object would grow at all.
    private const double SecondsToTry = 3;

    private readonly IMainThreadDispatcher? _dispatcher;
    private readonly ILevelEditor? _editor;
    private readonly IFlowCalculator? _calculator;
    private readonly FlowFinder _flows;
    private readonly IFlowGridFactory _grids;
    private readonly ILocalizationManager? _language;
    // The run belongs to the level: when nobody has the level any more, both go.
    private readonly ConditionalWeakTable<LevelDocument, FlowRun> _runs = [];
    private readonly IFlowScheduler _scheduler;

    public FlowRunner(ModulePacket packet, IFlowFormat format, IFlowGridFactory grids, IFlowScheduler scheduler, ILevelEditor? editor = null,
        IVirtualFileSystem? project = null, IMainThreadDispatcher? dispatcher = null, ILocalizationManager? language = null,
        IConfigurationManager? configuration = null, IFlowCalculator? calculator = null)
    {
        _flows = new FlowFinder(packet, format, project, configuration);
        _calculator = calculator;
        _grids = grids;
        _scheduler = scheduler;
        _editor = editor;
        _dispatcher = dispatcher;
        _language = language;
    }

    public IReadOnlyList<FlowNodeInfo> GetNodes()
    {
        var types = _flows.Types;
        var nodes = types.Values.Select(type => type.Info).ToList();
        var inside = new Dictionary<string, FlowDocument>(StringComparer.Ordinal);
        foreach (var file in _flows.Files())
        {
            try
            {
                var flow = _flows.Load(file.Path);
                nodes.Add(FlowCompiler.Describe(file.Path, flow, types));
                inside.Add(file.Path, flow);
            }
            catch (LevelEditException exception)
            {
                nodes.Add(new FlowNodeInfo(file.Path, exception.Message, [], [], [], false, false, true));
            }
        }

        // Whoever holds a box that grows something does so too, however deep it is.
        var growing = types.Values.Where(type => type.Grows).Select(type => type.Info.Name).ToHashSet(StringComparer.Ordinal);
        while (inside.Where(flow => !growing.Contains(flow.Key) && flow.Value.Boxes.Any(box => growing.Contains(box.Node))).Select(flow => flow.Key).ToList() is { Count: > 0 } more)
        {
            growing.UnionWith(more);
        }

        // Arrays, because others keep this while the engine is replaced: the compiler gives [..] a type of the module it is in.
        return nodes.Select(node => node with
        {
            Inputs = node.Inputs.ToArray(), Outputs = node.Outputs.ToArray(), Settings = node.Settings.ToArray(), Grows = node.Grows || (node.IsFlow && growing.Contains(node.Name))
        }).OrderBy(node => node.IsFlow).ThenBy(node => node.Name, StringComparer.Ordinal).ToArray();
    }

    public IReadOnlyList<FlowProblem> Check(string path)
    {
        return Check(path, _flows.Load(path));
    }

    public IReadOnlyList<FlowProblem> Check(FlowDocument flow, string? path = null, bool grow = true)
    {
        ArgumentNullException.ThrowIfNull(flow);
        return Check(path, flow, grow);
    }

    public FlowStatus Start(LevelSession session, FlowStart start)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(start);
        if (Find(session.Document) is { } running && !Settled(running).HasEnded)
        {
            throw new LevelEditException("flow_running", $"The flow \"{running.StartedWith.Path}\" is running on this level.", "Stop it first with flow-stop.");
        }

        var limits = _flows.LimitsOf(start.Limits);
        var plan = _flows.Compile(start.Path, start.Flow ?? _flows.Load(start.Path), limits, out var inside, out var problems) ?? throw FlowFinder.Invalid(start.Path, problems);
        return plan.Grows == null
            ? Begin(session, start, plan, inside, limits)
            : throw new LevelEditException("flow_grows", $"\"{start.Path}\" grows a living object, because it has the box \"{plan.Grows.Name}\". It does not run on a level.", "Put one into the level with the operation grow of level-edit.");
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

    public FlowStatus Restart(LevelDocument level, long? seed = null)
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

        var limits = _flows.LimitsOf(run.StartedWith.Limits);
        var rejected = run.Status().Rejected;
        var flow = run.Flow;
        if (before.HasEnded && !run.IsUnsaved && run.StartedWith.Flow == null)
        {
            try
            {
                flow = _flows.Load(run.StartedWith.Path);
            }
            catch (LevelEditException exception)
            {
                rejected = [new FlowProblem("", exception.Message, exception.Hint)];
            }
        }

        var plan = _flows.Compile(run.StartedWith.Path, flow, limits, out var inside, out var problems);
        if (plan == null)
        {
            // Its file is wrong now. What it ran with was right once, and is still here.
            rejected = problems;
            inside = run.Inside;
            plan = new FlowCompiler(_flows.Types, path => run.Inside.GetValueOrDefault(path) ?? _flows.Load(path), limits).Compile(run.StartedWith.Path, run.Flow, out problems)
                   ?? throw FlowFinder.Invalid(run.StartedWith.Path, problems);
        }

        var start = run.StartedWith with { Seed = seed ?? run.StartedWith.Seed, Speed = before.Speed, Ticks = before.State == FlowState.Paused ? 0 : run.StartedWith.Ticks };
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

    public FlowPicture? Look(LevelDocument level, string layer, int most = 48)
    {
        ArgumentNullException.ThrowIfNull(layer);
        return Find(level)?.Look(layer, Math.Clamp(most, 1, 512));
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

    /// <summary>What can be seen without running it. Whether pieces have names shows only when they grow, so that is tried.</summary>
    private IReadOnlyList<FlowProblem> Check(string? path, FlowDocument flow, bool grow = true)
    {
        var limits = _flows.LimitsOf(null);
        var plan = _flows.Compile(path, flow, limits, out _, out var problems);
        if (!grow || plan?.Grows == null || _calculator == null)
        {
            return problems;
        }

        limits.SecondsToGrow = Math.Min(limits.SecondsToGrow, SecondsToTry);

        try
        {
            // From everything it says it takes. One that does not say gets a volume, which has all that a flow can ask for.
            return [.. problems, .. (flow.Takes.Length > 0 ? flow.Takes : [StrokeKind.Volume]).SelectMany(kind =>
                _calculator.Grow(new FlowGrowth(path ?? "", 1, PropertyMap.Empty, Example(kind)) { Flow = flow, Limits = limits }, null, CancellationToken.None).Warnings).Distinct()];
        }
        catch (FlowException exception)
        {
            return [new FlowProblem(exception.Box, exception.Message, exception.Hint), .. problems];
        }
        catch (LevelEditException exception)
        {
            return [new FlowProblem("", exception.Message, exception.Hint), .. problems];
        }
        catch (OperationCanceledException)
        {
            return problems;
        }
    }

    private static GrownFrom Example(StrokeKind kind)
    {
        return kind switch
        {
            StrokeKind.Point => GrownFrom.Point,
            StrokeKind.Line => new GrownFrom([new Vector3(-5, 0, 0), new Vector3(2, 0, 0), new Vector3(5, 0, 5)], 0, true),
            _ => new GrownFrom([new Vector3(-5, 0, -5), new Vector3(5, 0, -5), new Vector3(5, 0, 5), new Vector3(-5, 0, 5)], kind == StrokeKind.Volume ? 10 : 0)
        };
    }

    private ILevelEditor Editor => _editor ?? throw new LevelEditException("not_loaded", $"This needs {nameof(ILevelEditor)}, which no loaded module provides.");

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
            plan = _flows.Compile(run.StartedWith.Path, flow ?? _flows.Load(run.StartedWith.Path), _flows.LimitsOf(run.StartedWith.Limits), out inside, out problems);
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
            var plan = new FlowCompiler(_flows.Types, path => run.Inside.GetValueOrDefault(path) ?? _flows.Load(path), _flows.LimitsOf(run.StartedWith.Limits))
                .Compile(run.StartedWith.Path, run.Flow, out var problems);
            run.GoOn(plan, [.. problems.Where(problem => problem.IsError)]);
        }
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
