//
// ScriptRunner.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using Fluint.Layer.Configuration;
using Fluint.Layer.Flows;
using Fluint.Layer.Levels;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Scripts;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Scripts.Engine;

/// <summary>Finds and prepares scripts. <see cref="IFlowPlayer" /> plays them.</summary>
public sealed class ScriptRunner : IScriptRunner, IDisposable
{
    // For looking whether a living thing would grow at all.
    private const double SecondsToTry = 3;

    private readonly IFlowCalculator? _calculator;
    private readonly IScriptChecker _checker;
    private readonly ILocalizationManager? _language;
    private readonly IFlowPlayer _player;
    private readonly IFlowScheduler _scheduler;
    private readonly ScriptFinder _scripts;

    public ScriptRunner(IScriptChecker checker, IScriptFormat format, IFlowPlayer player, IFlowScheduler scheduler, IVirtualFileSystem? project = null, ILocalizationManager? language = null,
        IConfigurationManager? configuration = null, IFlowCalculator? calculator = null)
    {
        _scripts = new ScriptFinder(checker, format, project, configuration);
        _calculator = calculator;
        _checker = checker;
        _language = language;
        _player = player;
        _scheduler = scheduler;
    }

    public IReadOnlyList<ScriptBoxInfo> GetBoxes()
    {
        var boxes = _checker.GetBoxes().ToList();
        foreach (var file in _scripts.Files())
        {
            try
            {
                boxes.AddRange(DescribeFunctions(file.Path, _scripts.Load(file.Path)));
            }
            catch (LevelEditException exception)
            {
                boxes.Add(new ScriptBoxInfo(file.Path, exception.Message, [], [], [], true, false));
            }
        }

        return boxes.ToArray();
    }

    public IReadOnlyList<FlowProblem> Check(string path)
    {
        return Check(path, _scripts.Load(path));
    }

    public IReadOnlyList<FlowProblem> Check(string path, ScriptDocument script)
    {
        ArgumentNullException.ThrowIfNull(script);
        var limits = _scripts.LimitsOf(null);
        var program = _scripts.Compile(path, script, limits, [], out var problems);
        var takes = program?.Events.SelectMany(one => one.Event.Grows).Distinct().Order().ToList() ?? [];
        if (takes.Count == 0 || _calculator == null)
        {
            return problems;
        }

        // Whether pieces have names shows only when they grow, so that is tried.
        limits.SecondsToGrow = Math.Min(limits.SecondsToGrow, SecondsToTry);
        try
        {
            return
            [
                .. problems, .. takes.SelectMany(kind => _calculator.Grow(new FlowGrowth(path, 1, PropertyMap.Empty, Example(kind)) { Script = script, Limits = limits }, null, CancellationToken.None).Warnings).Distinct()
            ];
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

    public ScriptReading Read(string path, ScriptDocument script)
    {
        ArgumentNullException.ThrowIfNull(script);
        return _scripts.Read(path, script, _scripts.LimitsOf(null));
    }

    public FlowStatus Start(LevelSession session, FlowStart start, ScriptDocument? script = null)
    {
        ArgumentNullException.ThrowIfNull(start);
        var found = script ?? _scripts.Load(start.Path);
        CheckSettings(start, found);
        return _player.Start(session, start, SourceOf(start.Path, found, script != null));
    }

    public FlowStatus Change(LevelDocument level, ScriptDocument? script = null)
    {
        return _player.SourceOf(level) switch
        {
            null => throw new LevelEditException("no_script", "No script was started on this level.", "Start one with script-start."),
            ScriptSource source => _player.Change(level, () => SourceOf(source.Path, script ?? _scripts.Load(source.Path), script != null, source.Tracer)),
            var other => throw new LevelEditException("no_script", $"What runs on this level is the {other.Kind} \"{other.Path}\".", $"Use {other.Kind}-change.")
        };
    }

    public ScriptTrace? Watch(LevelDocument level, ScriptWatch watch)
    {
        ArgumentNullException.ThrowIfNull(watch);
        return (_player.SourceOf(level) as ScriptSource)?.Tracer.Look(watch);
    }

    public void Dispose()
    {
        _player.End(this);
    }

    private ScriptSource SourceOf(string path, ScriptDocument script, bool isUnsaved, ScriptTracer? tracer = null)
    {
        var label = string.Format(CultureInfo.CurrentCulture, _language?.Fetch("scripts.step", "Script {0}") ?? "Script {0}", Path.GetFileNameWithoutExtension(path));
        return new ScriptSource(this, _scripts, _scheduler, path, label, script, isUnsaved, tracer);
    }

    /// <summary>What was set from outside has to fit, before anything is started.</summary>
    private static void CheckSettings(FlowStart start, ScriptDocument script)
    {
        var known = script.Variables.Where(variable => variable.IsSetting).ToList();
        foreach (var (name, json) in start.Settings)
        {
            var hint = known.Count == 0 ? "It has none." : $"It has {string.Join(", ", known.Select(setting => setting.Name))}.";
            var variable = known.Find(setting => setting.Name == name) ?? throw new LevelEditException("no_setting", $"\"{start.Path}\" has no setting \"{name}\".", hint);
            if (ScriptTypes.Find(variable.Type) is not { } type)
            {
                continue; // The check of the script says that.
            }

            var value = ScriptTypes.Read(type, json);
            var number = value is double or int ? Convert.ToDouble(value, CultureInfo.InvariantCulture) : 0;
            if (value == null || number < variable.Min || number > variable.Max)
            {
                var range = (variable.Min, variable.Max) switch
                {
                    ({ } least, { } most) => string.Create(CultureInfo.InvariantCulture, $" from {least} to {most}"),
                    ({ } least, null) => string.Create(CultureInfo.InvariantCulture, $" of at least {least}"),
                    (null, { } most) => string.Create(CultureInfo.InvariantCulture, $" of at most {most}"),
                    _ => ""
                };
                throw new LevelEditException("invalid_setting", $"The setting \"{name}\" cannot be {json}.", $"It has to be {type.Expected}{range}.");
            }
        }
    }

    private static IEnumerable<ScriptBoxInfo> DescribeFunctions(string path, ScriptDocument script)
    {
        return script.Functions.Select(function =>
        {
            var acts = script.Boxes.Any(box => box.In == function.Name && box.Kind == ScriptKinds.Function && box.Then.Length > 0);
            return new ScriptBoxInfo($"{path}:{function.Name}", function.About, function.Takes.Select(pin => new ScriptInput(pin.Name, pin.Type, pin.About) { Default = pin.Default, IsNeeded = pin.Default == null }).ToArray(),
                function.Gives.ToArray(), acts ? [""] : [], !acts, false);
        });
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
