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
using Fluint.Layer.Levels;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Scripts.Engine;

/// <summary>Finds and prepares scripts. <see cref="IRunPlayer" /> plays them.</summary>
public sealed class ScriptRunner : IScriptRunner, IDisposable
{
    private readonly IGrowthCalculator? _calculator;
    private readonly IScriptChecker _checker;
    private readonly ILocalizationManager? _language;
    private readonly IRunPlayer _player;
    private readonly ICoreScheduler _scheduler;
    private readonly ScriptFinder _scripts;
    private readonly IScriptShaders? _shaders;

    public ScriptRunner(IScriptChecker checker, IScriptFormat format, IRunPlayer player, ICoreScheduler scheduler, IVirtualFileSystem? project = null, ILocalizationManager? language = null,
        IConfigurationManager? configuration = null, IGrowthCalculator? calculator = null, IScriptShaders? shaders = null)
    {
        _scripts = new ScriptFinder(checker, format, project, configuration);
        _calculator = calculator;
        _checker = checker;
        _language = language;
        _player = player;
        _scheduler = scheduler;
        _shaders = shaders;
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

    public IReadOnlyList<ScriptProblem> Check(string path)
    {
        return Check(path, _scripts.Load(path));
    }

    public IReadOnlyList<ScriptProblem> Check(string path, ScriptDocument script)
    {
        ArgumentNullException.ThrowIfNull(script);
        var limits = _scripts.LimitsOf(null);
        var program = _scripts.Compile(path, script, limits, [], out var problems);
        if (program?.Script.Surface >= 0 && _shaders != null)
        {
            _shaders.Compile(program.Script, out var others);
            return [.. others, .. problems];
        }

        var takes = program?.Events.SelectMany(one => one.Event.Grows).Distinct().Order().ToList() ?? [];
        if (takes.Count == 0 || _calculator == null)
        {
            return problems;
        }

        // Whether pieces have names shows only when they grow, so that is tried.
        limits.SecondsToGrow = Math.Min(limits.SecondsToGrow, limits.SecondsToTry);
        try
        {
            return
            [
                .. problems, .. takes.SelectMany(kind => _calculator.Grow(new GrowthStart(path, 1, PropertyMap.Empty, Example(kind)) { Script = script, Limits = limits }, null, CancellationToken.None).Warnings).Distinct()
            ];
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

    public ScriptReading Read(string path, ScriptDocument script)
    {
        ArgumentNullException.ThrowIfNull(script);
        return _scripts.Read(path, script, _scripts.LimitsOf(null));
    }

    public RunStatus Start(LevelSession session, RunStart start, ScriptDocument? script = null)
    {
        ArgumentNullException.ThrowIfNull(start);
        var found = script ?? _scripts.Load(start.Path);
        GivenSettings.Check(start.Path, start.Settings, found);
        return _player.Start(session, start, SourceOf(start.Path, found, script != null));
    }

    public RunStatus Change(RunTarget run, ScriptDocument? script = null)
    {
        run = run with { Kind = ScriptSource.KindName };
        return _player.Change(run, () =>
        {
            var source = (ScriptSource)_player.SourceOf(run)!;
            var path = source.Path;
            return SourceOf(path, script ?? _scripts.Load(path), script != null, source.Tracer);
        });
    }

    public ScriptTrace? Watch(RunTarget run, ScriptWatch watch)
    {
        ArgumentNullException.ThrowIfNull(watch);
        return (_player.SourceOf(run with { Kind = ScriptSource.KindName }) as ScriptSource)?.Tracer.Look(watch);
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
