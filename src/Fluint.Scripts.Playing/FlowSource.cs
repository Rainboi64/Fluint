//
// FlowSource.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer;
using Fluint.Layer.Levels;
using Fluint.Layer.Playing;

namespace Fluint.Scripts.Playing;

/// <summary>A flow to be played, with the flows inside of it as they were read.</summary>
internal sealed class FlowSource(FlowRunner owner, FlowFinder flows, ICoreScheduler scheduler, string path, string label, FlowDocument flow, bool isUnsaved) : IPlaySource
{
    private readonly Dictionary<string, FlowDocument> _inside = new(StringComparer.Ordinal);

    public const string KindName = "flow";

    public string Kind => KindName;

    public string Path => path;

    public string Label => label;

    public bool IsUnsaved => isUnsaved;

    public CellGridInfo? Grid => flow.Grid;

    public IModule Owner => owner;

    public IPlayProgram? Prepare(RunLimits limits, out IReadOnlyList<ScriptProblem> problems)
    {
        var plan = flows.Compile(path, flow, limits, _inside, out problems);
        return plan?.Grows == null
            ? plan
            : throw new LevelEditException("flow_grows", $"\"{path}\" grows a living object, because it has the box \"{plan.Grows.Name}\". It does not run on a level.",
                "Put one into the level with the operation grow of level-edit.");
    }

    public IPlaySource Reload()
    {
        return new FlowSource(owner, flows, scheduler, path, label, isUnsaved ? flow : flows.Load(path), isUnsaved);
    }

    public IPlaySimulation Simulate(SimulationStart start)
    {
        return new Simulation(start.World, start.Grid, start.Seed, start.Limits, scheduler, start.Cores, start.Stopping);
    }
}
