//
// MaterialScripts.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Configuration;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Modularity;
using Fluint.Layer.Scripts;
using Fluint.Layer.Threading;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Scripts.Materials;

/// <summary>Compiles the scripts of materials beside the window, and keeps the last version of each that worked.</summary>
public sealed class MaterialScripts : IMaterialScripts, IDisposable
{
    // Materials that are compiled at the same time for a view. Who waits for one does not queue.
    private const int Workers = 2;

    private readonly IBackground _background;
    private readonly MaterialCompiler? _compiler;
    private readonly Dictionary<string, Work> _known = new(StringComparer.Ordinal);
    private readonly IMaterials? _materials;
    private readonly ModulePacket _packet;
    private readonly IVirtualFileSystem? _project;
    private readonly LevelWorkspace _workspace;
    private (long Files, long Materials)? _seen;

    /// <param name="packet">Says when a module was replaced.</param>
    /// <param name="workspace">Keeps what was made, so that this module can be replaced.</param>
    /// <param name="background">Where they are compiled.</param>
    /// <param name="materials">Says which material has which script and settings.</param>
    /// <param name="project">Where the scripts are.</param>
    /// <param name="format">Reads them.</param>
    /// <param name="checker">Checks them.</param>
    /// <param name="shaders">Makes shaders of them.</param>
    /// <param name="surfaces">Calculates them in .NET.</param>
    /// <param name="images">The pictures they look into.</param>
    public MaterialScripts(ModulePacket packet, LevelWorkspace workspace, IBackground background, IMaterials? materials = null, IVirtualFileSystem? project = null, IScriptFormat? format = null, IScriptChecker? checker = null,
        IScriptShaders? shaders = null, IScriptSurfaces? surfaces = null, IMaterialImages? images = null)
    {
        (_packet, _workspace, _background, _materials, _project) = (packet, workspace, background, materials, project);
        if (project != null && format != null && checker != null && shaders != null && surfaces != null)
        {
            _compiler = new MaterialCompiler(project, format, checker, shaders, surfaces, images);
        }

        _packet.ModulesChanged += CompileAgain;
    }

    private MaterialScriptLibrary Library => _workspace.MaterialScripts;

    public long Version
    {
        get
        {
            lock (Library.Gate)
            {
                Follow();
                return Library.Version;
            }
        }
    }

    public MaterialScript? Find(string material)
    {
        ArgumentNullException.ThrowIfNull(material);
        if (material.Length == 0)
        {
            return null;
        }

        lock (Library.Gate)
        {
            Look(material, false);
            return Library.Entries.GetValueOrDefault(material)?.Script;
        }
    }

    public MaterialScript? Load(string material)
    {
        Wait(material);
        lock (Library.Gate)
        {
            return Library.Entries.GetValueOrDefault(material)?.Script;
        }
    }

    public IReadOnlyList<ScriptProblem> ProblemsOf(string material)
    {
        Wait(material);
        lock (Library.Gate)
        {
            return Library.Entries.GetValueOrDefault(material)?.Problems ?? [];
        }
    }

    public IReadOnlyList<string> ProblemsIn(LevelDocument document, bool waits = false)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (_materials?.All.Any(material => material.Script != null) != true)
        {
            return [];
        }

        var found = new List<string>();
        foreach (var material in MaterialFiles.NamesIn(document).Select(_materials.Find).OfType<Material>().Where(material => material.Script != null))
        {
            if (waits)
            {
                Wait(material.Name);
            }
            else
            {
                Find(material.Name);
            }

            lock (Library.Gate)
            {
                if (Library.Entries.GetValueOrDefault(material.Name) is { } known && known.Problems.FirstOrDefault(problem => problem.IsError) is { } first)
                {
                    found.Add($"\"{material.Script}\"{(first.Box.Length > 0 ? $", box \"{first.Box}\"" : "")}: {first.Message} {(known.Script != null ? "The last version that worked is shown." : "The colour is shown instead.")}");
                }
            }
        }

        return found.Distinct().ToArray();
    }

    public bool Calculate(string material, ReadOnlySpan<ScriptPoint> points, Span<ScriptLook> looks)
    {
        Wait(material);
        ScriptLooks? code;
        lock (Library.Gate)
        {
            code = _known.GetValueOrDefault(material)?.Looks;
        }

        if (code == null)
        {
            return false;
        }

        code(points, looks);
        return true;
    }

    public void Dispose()
    {
        _packet.ModulesChanged -= CompileAgain;

        // Compiling runs code of this module, which can only be unloaded once it has ended.
        WhenNothingRuns(_known.Clear);
    }

    // What calculates a material is code that a compiler made. It would keep a replaced compiler in memory, and the new one
    // may make something else of the same script.
    private void CompileAgain(object? sender, ModulesChangedEventArgs change)
    {
        WhenNothingRuns(() =>
        {
            _compiler?.Forget();
            foreach (var work in _known.Values)
            {
                (work.Looks, work.Seen) = (null, null);
            }

            _seen = null;
        });
    }

    /// <param name="act">Called with the lock held.</param>
    private void WhenNothingRuns(Action act)
    {
        while (true)
        {
            IBackgroundWork[] working;
            lock (Library.Gate)
            {
                working = [.. _known.Values.Select(work => work.Task).OfType<IBackgroundWork>()];
                if (working.Length == 0)
                {
                    act();
                    return;
                }
            }

            foreach (var work in working)
            {
                work.Wait(TimeSpan.MaxValue);
            }
        }
    }

    private void Wait(string material)
    {
        ArgumentNullException.ThrowIfNull(material);
        while (true)
        {
            IBackgroundWork? task;
            lock (Library.Gate)
            {
                task = Look(material, true);
            }

            if (task == null)
            {
                return;
            }

            task.Wait(TimeSpan.MaxValue);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Following the files. Everything below is called with the lock held, except Compile.
    // ---------------------------------------------------------------------------------------------------------

    // Costs next to nothing when nothing happened: two numbers are compared.
    private void Follow()
    {
        if (_known.Count == 0 || _seen == Now())
        {
            return;
        }

        var now = Now();
        foreach (var material in _known.Keys.ToList())
        {
            Look(material, false);
        }

        // When some have to wait for others, it is asked again the next time.
        _seen = _known.Values.All(work => work.Seen == now) ? now : null;
    }

    private (long Files, long Materials) Now()
    {
        return (_project?.Revision ?? 0, _materials?.Version ?? 0);
    }

    /// <returns>The work that has to end before the newest version is known, or null when it is.</returns>
    private IBackgroundWork? Look(string material, bool isUrgent)
    {
        var now = Now();
        if (_known.TryGetValue(material, out var work))
        {
            if (work.Task != null)
            {
                return work.Task;
            }

            if (work.Seen == now)
            {
                return null;
            }
        }

        if (_materials?.Find(material) is not { Script: { } script } found || _compiler == null)
        {
            _known.Remove(material);
            if (Library.Entries.Remove(material, out var before) && before.Script != null)
            {
                Library.Version++;
            }

            return null;
        }

        if (work == null)
        {
            _known.Add(material, work = new Work());
        }

        if (!isUrgent && _known.Values.Count(other => other.Task != null) >= Workers)
        {
            return null; // Its turn comes: it still counts as not looked at.
        }

        var settings = found.TryGet<MaterialSettings>(out var part) ? part.Values : PropertyMap.Empty;
        var key = work.Looks == null ? "" : Library.Entries.GetValueOrDefault(material)?.Key ?? "";
        work.Seen = now; // Asked for before the files are read: what changes meanwhile is seen the next time.
        var attempt = new MaterialCompiler.Attempt();
        var steps = new Steps<MaterialCompiler.Attempt>(_compiler.Make(attempt, script, settings, key));
        work.Task = _background.Start("Material script", () => Compile(material, work, steps, attempt, key));
        return work.Task;
    }

    /// <returns>Whether there is more to do.</returns>
    private bool Compile(string material, Work work, Steps<MaterialCompiler.Attempt> steps, MaterialCompiler.Attempt attempt, string known)
    {
        try
        {
            if (steps.Next())
            {
                return true;
            }
        }
        catch (LevelEditException exception)
        {
            attempt.Problems = [new ScriptProblem("", exception.Message, exception.Hint)];
        }
        catch (Exception exception)
        {
            // Whatever it is, on this thread nobody else would hear of it.
            attempt.Problems = [new ScriptProblem("", $"It cannot be compiled: {exception.Message}")];
        }

        var (key, result, problems) = (attempt.Key, attempt.Result, attempt.Problems);
        lock (Library.Gate)
        {
            work.Task = null;
            if (key.Length > 0 && key == known)
            {
                return false;
            }

            var before = Library.Entries.GetValueOrDefault(material);
            work.Looks = result?.Looks ?? work.Looks;
            var next = result?.Script ?? before?.Script;
            Library.Entries[material] = new KnownScript(key, before?.Script != null && before.Script.Equals(next) ? before.Script : next, problems.ToArray());
            if (before == null || !Equals(before.Script, next) || !before.Problems.SequenceEqual(problems))
            {
                Library.Version++;
            }
        }

        return false;
    }

    private sealed class Work
    {
        /// <summary>Calculates the last version that worked.</summary>
        public ScriptLooks? Looks;

        /// <summary>What was there when it was last looked at.</summary>
        public (long, long)? Seen;

        public IBackgroundWork? Task;
    }
}
