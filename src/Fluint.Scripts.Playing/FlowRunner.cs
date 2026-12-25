//
// FlowRunner.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Fluint.Layer;
using Fluint.Layer.Configuration;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Playing;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Localization;
using Fluint.Layer.Modularity;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Scripts.Playing;

/// <summary>Finds the boxes and prepares flows. <see cref="IRunPlayer" /> plays them.</summary>
public sealed class FlowRunner : IFlowRunner, IDisposable
{
    private readonly IGrowthCalculator? _calculator;
    private readonly FlowFinder _flows;
    private readonly ILocalizationManager? _language;
    private readonly IRunPlayer _player;
    private readonly ICoreScheduler _scheduler;

    public FlowRunner(ModulePacket packet, IFlowFormat format, IRunPlayer player, ICoreScheduler scheduler, IVirtualFileSystem? project = null, ILocalizationManager? language = null,
        IConfigurationManager? configuration = null, IGrowthCalculator? calculator = null)
    {
        _flows = new FlowFinder(packet, format, project, configuration);
        _calculator = calculator;
        _player = player;
        _scheduler = scheduler;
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

    public IReadOnlyList<ScriptProblem> Check(string path)
    {
        return Check(path, _flows.Load(path));
    }

    public IReadOnlyList<ScriptProblem> Check(FlowDocument flow, string? path = null, bool grow = true)
    {
        ArgumentNullException.ThrowIfNull(flow);
        return Check(path, flow, grow);
    }

    public RunStatus Start(LevelSession session, RunStart start)
    {
        ArgumentNullException.ThrowIfNull(start);
        return _player.Start(session, start, SourceOf(start.Path, start.Flow));
    }

    public RunStatus Step(RunTarget run, int ticks)
    {
        return _player.Step(run, ticks);
    }

    public RunStatus Pause(RunTarget run)
    {
        return _player.Pause(run);
    }

    public RunStatus Play(RunTarget run, double? speed = null)
    {
        return _player.Play(run, speed);
    }

    public RunStatus Stop(RunTarget run, bool keep = true)
    {
        return _player.Stop(run, keep);
    }

    public RunStatus Change(RunTarget run, FlowDocument? flow = null)
    {
        run = run with { Kind = FlowSource.KindName };
        return _player.Change(run, () => SourceOf(_player.SourceOf(run)!.Path, flow));
    }

    public RunStatus Restart(RunTarget run, long? seed = null)
    {
        return _player.Restart(run, seed);
    }

    public RunStatus? GetStatus(RunTarget run)
    {
        return _player.GetStatus(run);
    }

    public IReadOnlyList<RunStatus> GetAll(RunTarget runs)
    {
        return _player.GetAll(runs);
    }

    public IReadOnlyList<RunStatus> All(RunTarget runs, Func<RunTarget, RunStatus> action, bool withEnded = false)
    {
        return _player.All(runs, action, withEnded);
    }

    public RunStatus Wait(RunTarget run, TimeSpan patience)
    {
        return _player.Wait(run, patience);
    }

    public double[] ReadGrid(RunTarget run, string layer)
    {
        return _player.ReadGrid(run, layer);
    }

    public FlowPicture? Look(RunTarget run, string layer, int most = 48)
    {
        return _player.Look(run, layer, most);
    }

    public void Dispose()
    {
        _player.End(this);
    }

    private FlowSource SourceOf(string path, FlowDocument? flow)
    {
        var label = string.Format(CultureInfo.CurrentCulture, _language?.Fetch("flows.step", "Flow {0}") ?? "Flow {0}", FlowFiles.NameOf(path));
        return new FlowSource(this, _flows, _scheduler, path, label, flow ?? _flows.Load(path), flow != null);
    }

    /// <summary>What can be seen without running it. Whether pieces have names shows only when they grow, so that is tried.</summary>
    private IReadOnlyList<ScriptProblem> Check(string? path, FlowDocument flow, bool grow = true)
    {
        var limits = _flows.LimitsOf(null);
        var plan = _flows.Compile(path, flow, limits, [], out var problems);
        if (!grow || plan?.Grows == null || _calculator == null)
        {
            return problems;
        }

        limits.SecondsToGrow = Math.Min(limits.SecondsToGrow, limits.SecondsToTry);

        try
        {
            // From everything it says it takes. One that does not say gets a volume, which has all that a flow can ask for.
            return [.. problems, .. (flow.Takes.Length > 0 ? flow.Takes : [StrokeKind.Volume]).SelectMany(kind =>
                _calculator.Grow(new GrowthStart(path ?? "", 1, PropertyMap.Empty, Example(kind)) { Flow = flow, Limits = limits }, null, CancellationToken.None).Warnings).Distinct()];
        }
        catch (ScriptException exception)
        {
            return [new ScriptProblem(exception.Box, exception.Message, exception.Hint), .. problems];
        }
        catch (LevelEditException exception)
        {
            return [new ScriptProblem("", exception.Message, exception.Hint), .. problems];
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
}
