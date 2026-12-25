//
// ScriptSource.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Engine;

/// <summary>A script to be played on a level, with the others that it uses as they were read.</summary>
internal sealed class ScriptSource(ScriptRunner owner, ScriptFinder scripts, ICoreScheduler scheduler, string path, string label, ScriptDocument script, bool isUnsaved, ScriptTracer? tracer = null) : IPlaySource
{
    private readonly Dictionary<string, ScriptDocument> _inside = new(StringComparer.Ordinal);

    public const string KindName = "script";

    public string Kind => KindName;

    public string Path => path;

    public string Label => label;

    public bool IsUnsaved => isUnsaved;

    /// <summary>For whoever looks at the run. New rules for the same run have the same one.</summary>
    public ScriptTracer Tracer { get; } = tracer ?? new ScriptTracer();

    public CellGridInfo? Grid { get; } = script.Grid is { } grid ? grid with { Layers = Checking.LayersOf(script) } : null;

    public IModule Owner => owner;

    /// <summary>Every path of one that is written in it, in a box or as the first value of a variable.</summary>
    public IReadOnlyList<string> Prefabs => PrefabsIn(_inside.Values.Prepend(script));

    /// <summary>The same for the values of settings.</summary>
    public static IEnumerable<string> PrefabsAmong(PropertyMap settings)
    {
        return settings.Select(setting => ScriptTypes.Read(ScriptTypes.Text, setting.Value) as string ?? "").Where(text => text.EndsWith(LevelFiles.PrefabExtension, StringComparison.OrdinalIgnoreCase));
    }

    public static IReadOnlyList<string> PrefabsIn(IEnumerable<ScriptDocument> scripts)
    {
        return
        [
            .. scripts.SelectMany(one => one.Boxes.SelectMany(box => box.Set.Select(set => set.Value)).Concat(one.Variables.Select(variable => variable.Default ?? "")))
                .Where(json => json.Length > 2 && json[0] == '"' && json[^1] == '"').Select(json => ScriptTypes.Read(ScriptTypes.Text, json) as string ?? "")
                .Where(text => text.EndsWith(LevelFiles.PrefabExtension, StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.Ordinal)
        ];
    }

    public IPlayProgram? Prepare(RunLimits limits, out IReadOnlyList<ScriptProblem> problems)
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
            problems = [new ScriptProblem("", "Nothing starts it.", "It needs an event, such as \"start\", \"beat\" or \"every-cell\"."), .. problems.Where(problem => problem.Box.Length > 0)];
            return null;
        }

        if (program.Script.GridName.Length > 0 || program.Script.Variables.Any(variable => variable.IsShared))
        {
            var shared = program.Script.Variables.FirstOrDefault(variable => variable.IsShared)?.Name;
            problems = [new ScriptProblem(shared ?? "", $"{(shared == null ? $"The grid \"{program.Script.GridName}\"" : $"\"{shared}\"")} belongs to the level, and scripts share that while the level plays.",
                "Put the script on an object with the operation add_script of level-edit, and play the level."), .. problems];
            return null;
        }

        if (program.Script.NeedsObject is { } box)
        {
            problems = [new ScriptProblem(box, "It does not say which block, and this script runs on the level itself and not on an object.", "Lead a wire there, use an event for every block, or put the script on an object with the operation add_script of level-edit."), .. problems];
            return null;
        }

        return program.Events.FirstOrDefault(one => one.Event.Grows.Length > 0) is { } grows
            ? throw new LevelEditException("script_grows", $"\"{path}\" grows a living thing, because it has the event \"{grows.Event.Name}\". It does not run on a level.",
                "Put one into the level with the operation grow of level-edit.")
            : program;
    }

    public IPlaySource Reload()
    {
        return new ScriptSource(owner, scripts, scheduler, path, label, isUnsaved ? script : scripts.Load(path), isUnsaved);
    }

    public IPlaySimulation Simulate(SimulationStart start)
    {
        return new ScriptSimulation(start.World, start.Grid, start.Seed, start.Settings, start.Limits, scheduler, start.Cores, start.Stopping) { Tracer = Tracer };
    }
}
