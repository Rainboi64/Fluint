//
// FlowSource.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer;
using Fluint.Layer.Flows;
using Fluint.Layer.Levels;

namespace Fluint.Flows.Engine;

/// <summary>A flow to be played, with the flows inside of it as they were read.</summary>
internal sealed class FlowSource(FlowRunner owner, FlowFinder flows, IFlowScheduler scheduler, string path, string label, FlowDocument flow, bool isUnsaved) : IFlowSource
{
    private readonly Dictionary<string, FlowDocument> _inside = new(StringComparer.Ordinal);

    public const string KindName = "flow";

    public string Kind => KindName;

    public string Path => path;

    public string Label => label;

    public bool IsUnsaved => isUnsaved;

    public FlowGridInfo? Grid => flow.Grid;

    public IModule Owner => owner;

    public IFlowProgram? Prepare(FlowLimits limits, out IReadOnlyList<FlowProblem> problems)
    {
        var plan = flows.Compile(path, flow, limits, _inside, out problems);
        return plan?.Grows == null
            ? plan
            : throw new LevelEditException("flow_grows", $"\"{path}\" grows a living object, because it has the box \"{plan.Grows.Name}\". It does not run on a level.",
                "Put one into the level with the operation grow of level-edit.");
    }

    public IFlowSource Reload()
    {
        return new FlowSource(owner, flows, scheduler, path, label, isUnsaved ? flow : flows.Load(path), isUnsaved);
    }

    public IFlowSimulation Simulate(FlowSimulationStart start)
    {
        return new Simulation(start.World, start.Grid, start.Seed, start.Limits, scheduler, start.Cores, start.Stopping);
    }
}
