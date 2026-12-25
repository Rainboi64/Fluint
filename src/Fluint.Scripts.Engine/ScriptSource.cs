//
// ScriptSource.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer;
using Fluint.Layer.Flows;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Engine;

/// <summary>A script to be played on a level, with the others that it uses as they were read.</summary>
internal sealed class ScriptSource(ScriptRunner owner, ScriptFinder scripts, IFlowScheduler scheduler, string path, string label, ScriptDocument script, bool isUnsaved, ScriptTracer? tracer = null) : IFlowSource
{
    private readonly Dictionary<string, ScriptDocument> _inside = new(StringComparer.Ordinal);

    public const string KindName = "script";

    public string Kind => KindName;

    public string Path => path;

    public string Label => label;

    public bool IsUnsaved => isUnsaved;

    /// <summary>For whoever looks at the run. New rules for the same run have the same one.</summary>
    public ScriptTracer Tracer { get; } = tracer ?? new ScriptTracer();

    public FlowGridInfo? Grid { get; } = script.Grid is { } grid ? grid with { Layers = Checking.LayersOf(script) } : null;

    public IModule Owner => owner;

    public IFlowProgram? Prepare(FlowLimits limits, out IReadOnlyList<FlowProblem> problems)
    {
        var program = scripts.Compile(path, script, limits, _inside, out problems);
        if (program == null)
        {
            return null;
        }

        if (program.Script.Surface >= 0)
        {
            throw new LevelEditException("script_is_material", $"\"{path}\" is a material, because it has a surface. It does not run on a level.",
                $"Put it into the folder {MaterialFiles.Folder} and use its name on faces, or name it in a material: surface.script.");
        }

        if (program.Events.Count == 0)
        {
            problems = [new FlowProblem("", "Nothing starts it.", "It needs an event, such as \"start\", \"beat\" or \"every-cell\"."), .. problems.Where(problem => problem.Box.Length > 0)];
            return null;
        }

        return program.Events.FirstOrDefault(one => one.Event.Grows.Length > 0) is { } grows
            ? throw new LevelEditException("script_grows", $"\"{path}\" grows a living thing, because it has the event \"{grows.Event.Name}\". It does not run on a level.",
                "Put one into the level with the operation grow of level-edit.")
            : program;
    }

    public IFlowSource Reload()
    {
        return new ScriptSource(owner, scripts, scheduler, path, label, isUnsaved ? script : scripts.Load(path), isUnsaved);
    }

    public IFlowSimulation Simulate(FlowSimulationStart start)
    {
        return new ScriptSimulation(start.World, start.Grid, start.Seed, start.Settings, start.Limits, scheduler, start.Cores, start.Stopping) { Tracer = Tracer };
    }
}
