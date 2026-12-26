//
// LevelScripts.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Fluint.Layer;
using Fluint.Layer.Configuration;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Ecs;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Machines;
using Fluint.Layer.Modularity;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Scripts.Engine;

/// <summary>Lets the scripts on objects run while a level plays.</summary>
/// <remarks>
///     <b>Module swaps.</b> When boxes are replaced, the scripts are compiled again with the new ones and go on where they were. When this module itself is replaced, or the one that makes the stage, the level goes back
///     to how it is at rest.
/// </remarks>
public sealed class LevelScripts : ILevelScripts, IModuleUser, IDisposable
{
    private readonly ICellGridFactory _grids;
    private readonly IMachines? _machines;
    private readonly IMaterials? _materials;
    private readonly IVirtualFileSystem? _project;
    private readonly ConditionalWeakTable<LevelDocument, ActorRun> _runs = [];
    private readonly ICoreScheduler _scheduler;
    private readonly ScriptFinder _scripts;
    private readonly IPlayStages _stages;
    private readonly ConditionalWeakTable<LevelDocument, Used> _used = [];
    private (long Revision, Dictionary<string, Known> Scripts) _known = (-1, []);

    public LevelScripts(IScriptChecker checker, IScriptFormat format, ICoreScheduler scheduler, ICellGridFactory grids, IPlayStages stages, IMachines? machines = null, IVirtualFileSystem? project = null,
        IConfigurationManager? configuration = null, IMaterials? materials = null)
    {
        _scripts = new ScriptFinder(checker, format, project, configuration);
        (_scheduler, _grids, _stages, _machines, _project, _materials) = (scheduler, grids, stages, machines, project, materials);
    }

    internal static bool IsActor(LevelDocument document, Entity entity)
    {
        return document.Registry.TryGet<ObjectScripts>(entity, out var scripts) && !scripts.Items.IsEmpty;
    }

    public ActorReport Inspect(LevelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (_runs.TryGetValue(document, out var playing))
        {
            return new ActorReport(playing.Describe(true));
        }

        using var run = Make(document);
        return new ActorReport(run.Describe(false));
    }

    public IReadOnlyList<ActorSetting> SettingsOf(LevelDocument document, Entity entity)
    {
        var found = new List<ActorSetting>();
        if (document.Registry.TryGet<ObjectScripts>(entity, out var scripts))
        {
            for (var i = 0; i < scripts.Items.Length; i++)
            {
                var (path, settings) = scripts.Items[i];
                found.AddRange(SettingsIn(path)
                    .Select(variable => new ActorSetting("", i, path, variable, settings[variable.Name], settings[variable.Name] != null)));
            }
        }

        if (!document.Registry.Has<PrefabLink>(entity) || document.ContentOf(entity)?.Source is not { } source)
        {
            return found;
        }

        document.Registry.TryGet<CopySettings>(entity, out var own);
        foreach (var part in source.Objects())
        {
            var name = source.NameOf(part);
            foreach (var setting in SettingsOf(source, part))
            {
                var full = setting.Object.Length == 0 ? name : $"{name}/{setting.Object}";
                var value = own.Values[$"{full}/{setting.Variable.Name}"] ?? own.Values[setting.Variable.Name];
                found.Add(setting with { Object = full, Value = value ?? setting.Value, IsOwn = value != null });
            }
        }

        return found;
    }

    public IReadOnlyList<ScriptVariable> SettingsIn(string path)
    {
        return [.. (Read(path)?.Variables ?? []).Where(variable => variable.IsSetting)];
    }

    public IReadOnlyList<ScriptProblem> Check(string path, PropertyMap settings)
    {
        GivenSettings.Check(path, settings, _scripts.Load(path));
        return Rules(path).Problems;
    }

    public IReadOnlyList<string> ThatHear(string signal)
    {
        return [.. _scripts.Files().Select(file => file.Path).Where(path => Rules(path).Hears.Contains(signal)).Order(StringComparer.Ordinal)];
    }

    public bool IsOn(LevelDocument document, string path)
    {
        ArgumentNullException.ThrowIfNull(document);
        return UsedIn(document).Contains(path);
    }

    public bool HasAny(LevelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return UsedIn(document).Count > 0;
    }

    public IReadOnlyList<KeyListener> ListenersIn(LevelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        // In nearly every level nothing listens, and hundreds of objects can have the same few scripts.
        return !UsedIn(document).Any(path => Rules(path).Keys.Listens) ? []
            : [.. document.Objects().SelectMany(entity => ScriptsOn(document, entity).Where(script => Rules(script.Path).Keys.Listens)
                .Select(script => new KeyListener(document.IdOf(entity), document.NameOf(entity), script.Path, KeyUses.Sorted(Rules(script.Path).Keys.With(script.Settings)))))];
    }

    public IReadOnlyList<Key>? KeysOf(LevelDocument document, MotionId what)
    {
        ArgumentNullException.ThrowIfNull(document);
        List<IEnumerable<Key>> found;
        if (_runs.TryGetValue(document, out var run))
        {
            found = [.. run.ThatHear(what).Where(script => Rules(script.Path).Keys.Listens).Select(script => Rules(script.Path).Keys.With(script.Settings))];
        }
        else if (document.Registry.TryGetEntity(what.Object, out var entity) && ListenersIn(document) is { Count: > 0 } listeners)
        {
            var all = MachineMembers.Of(document, entity).All(document).Select(document.IdOf).ToHashSet();
            found = [.. listeners.Where(listener => all.Contains(listener.Object)).Select(listener => listener.Keys)];
        }
        else
        {
            return null;
        }

        return found.Count == 0 ? null : KeyUses.Sorted(found.SelectMany(keys => keys));
    }

    /// <summary>The scripts of an object, and of a copy all that are in it, with the settings that count for them there.</summary>
    private IEnumerable<(string Path, string Object, PropertyMap Settings)> ScriptsOn(LevelDocument document, Entity entity)
    {
        if (document.Registry.TryGet<ObjectScripts>(entity, out var scripts))
        {
            foreach (var script in scripts.Items)
            {
                yield return (script.Path, "", script.Settings);
            }
        }

        if (!document.Registry.Has<PrefabLink>(entity) || document.ContentOf(entity)?.Source is not { } source)
        {
            yield break;
        }

        document.Registry.TryGet<CopySettings>(entity, out var own);
        foreach (var part in source.Objects())
        {
            foreach (var (path, inside, settings) in ScriptsOn(source, part))
            {
                var full = inside.Length == 0 ? source.NameOf(part) : $"{source.NameOf(part)}/{inside}";
                yield return (path, full, (Read(path)?.Variables ?? []).Where(variable => variable.IsSetting)
                    .Aggregate(settings, (all, variable) => (own.Values[$"{full}/{variable.Name}"] ?? own.Values[variable.Name]) is { } value ? all.With(variable.Name, value) : all));
            }
        }
    }

    public IReadOnlyList<StageChange> ChangesIn(LevelDocument document)
    {
        return _runs.TryGetValue(document, out var run) ? run.Changes : [];
    }

    /// <summary>The scripts on all objects of a level, and in its copies.</summary>
    private HashSet<string> UsedIn(LevelDocument document)
    {
        var used = _used.GetOrCreateValue(document);
        var at = (document.ContentRevision, document.Prefabs.Version);
        if (used.At != at)
        {
            used.At = at;
            used.Paths.Clear();
            Collect(document, used.Paths);
        }

        return used.Paths;
    }

    private static void Collect(LevelDocument document, HashSet<string> paths)
    {
        var seen = new HashSet<LevelDocument>();
        foreach (var entity in document.Objects())
        {
            if (document.Registry.TryGet<ObjectScripts>(entity, out var scripts))
            {
                paths.UnionWith(scripts.Items.Select(script => script.Path));
            }

            // Hundreds of copies have the same content.
            if (document.Registry.Has<PrefabLink>(entity) && document.ContentOf(entity)?.Source is { } source && seen.Add(source))
            {
                Collect(source, paths);
            }
        }
    }

    private sealed class Used
    {
        public (long, long)? At;

        public HashSet<string> Paths
        {
            get;
        } = new(StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyList<SharedValueReport> ValuesOf(LevelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return Ask(document, run => run.Values(SurfacesOf(document)));
    }

    public IReadOnlyList<SharedGrid> GridsOf(LevelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return Ask(document, run => run.Grids);
    }

    private T Ask<T>(LevelDocument document, Func<ActorRun, T> question)
    {
        if (_runs.TryGetValue(document, out var playing))
        {
            return question(playing);
        }

        using var run = Make(document);
        return question(run);
    }

    // A material reads values too, and nobody would guess that from the scripts on objects.
    private IEnumerable<(string Path, CheckedScript Script, StableId Object, string Name)> SurfacesOf(LevelDocument document)
    {
        foreach (var entity in document.Objects())
        {
            if (document.Registry.TryGet<HeightSurface>(entity, out var surface) && _materials?.Find(surface.Material)?.Script is { } path && Check(path) is { } script)
            {
                yield return (path, script, document.IdOf(entity), document.NameOf(entity));
            }
        }
    }

    private CheckedScript? Check(string path)
    {
        try
        {
            return _scripts.Check(path, _scripts.Load(path), out _);
        }
        catch (LevelEditException)
        {
            return null; // The material says it itself.
        }
    }

    public ScriptTrace? Watch(LevelDocument document, string path, StableId on, ScriptWatch watch)
    {
        ArgumentNullException.ThrowIfNull(watch);
        return _runs.TryGetValue(document, out var run) ? run.Watch(path, on, watch) : null;
    }

    // A panel asks for every picture.
    private ScriptDocument? Read(string path)
    {
        return Rules(path).Document;
    }

    private Known Rules(string path)
    {
        var revision = _project?.Revision ?? 0;
        if (_known.Revision != revision)
        {
            _known = (revision, new Dictionary<string, Known>(StringComparer.Ordinal));
        }

        if (!_known.Scripts.TryGetValue(path, out var known))
        {
            try
            {
                var document = _scripts.Load(path);
                var program = _scripts.Check(path, document, out var problems);
                known = new Known(document, problems, program == null ? [] : [.. program.Events.Select(one => one.On).Where(on => on.Length > 0)], program == null ? KeyUses.None : KeyUses.Of(program));
            }
            catch (LevelEditException exception)
            {
                known = new Known(null, [new ScriptProblem("", exception.Message, exception.Hint)], [], KeyUses.None);
            }

            _known.Scripts.Add(path, known);
        }

        return known;
    }

    private sealed record Known(ScriptDocument? Document, IReadOnlyList<ScriptProblem> Problems, HashSet<string> Hears, KeyUses Keys);

    public void Tell(LevelDocument document, ScriptSignal signal, StableId? to = null)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (_runs.TryGetValue(document, out var run))
        {
            run.Tell(signal, to);
        }
    }

    public void Hold(LevelDocument document, string path, PropertyMap settings, ScriptSignal signal)
    {
        if (_runs.TryGetValue(document, out var run))
        {
            run.Hold(path, settings, signal);
        }
    }

    public string? Update(LevelDocument document)
    {
        return document.Motion.State == MotionState.Stopped ? null
            : _runs.TryGetValue(document, out var run) ? run.Update(_project?.Revision ?? 0)
            : document.Objects().Any(entity => IsActor(document, entity)) ? "The module that runs scripts was replaced." : null;
    }

    public IReadOnlyList<MovingPart> Begin(LevelDocument document)
    {
        End(document);
        var run = Make(document);
        _runs.Add(document, run);
        return run.Begin();
    }

    public bool CanMove(LevelDocument document)
    {
        return _runs.TryGetValue(document, out var run) && run.CanMove();
    }

    public string? Step(LevelDocument document, long step)
    {
        return _runs.TryGetValue(document, out var run) ? run.Step(step) : null;
    }

    public void Show(LevelDocument document)
    {
        if (_runs.TryGetValue(document, out var run))
        {
            run.Show();
        }
    }

    public void End(LevelDocument document)
    {
        if (_runs.TryGetValue(document, out var run))
        {
            _runs.Remove(document);
            run.Dispose();
        }
    }

    /// <inheritdoc />
    public IDisposable StopUsing(IReadOnlyCollection<IModule> leaving, TimeSpan patience)
    {
        if (leaving.Any(module => module is IPlayStages or ICellGridFactory))
        {
            // Everything that plays stands on them. The level notices it in the next picture.
            Dispose();
        }

        var runs = _runs.Select(pair => pair.Value).ToList();
        foreach (var run in runs)
        {
            run.LetGo();
        }

        return new Held(runs);
    }

    public void Dispose()
    {
        foreach (var (_, run) in _runs)
        {
            run.Dispose();
        }

        _runs.Clear();
    }

    private ActorRun Make(LevelDocument document)
    {
        return new ActorRun(document, () => _stages.Create(document, IsActor), () => UsedIn(document).Count > 0, _scripts, _scheduler, _grids, _machines, _project?.Revision ?? 0);
    }

    private sealed class Held(List<ActorRun> runs) : IDisposable
    {
        public void Dispose()
        {
            runs.ForEach(run => run.GoOn());
        }
    }
}
