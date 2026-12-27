//
// ProjectScripts.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Scripts;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Scripts.Engine;

public sealed class ProjectScripts(IScriptChecker checker, IScriptFormat format, IVirtualFileSystem? project = null, IScriptShaders? shaders = null) : IProjectScripts
{
    public IReadOnlyList<ScriptBoxInfo> GetBoxes()
    {
        var boxes = ScriptBoxInfo.All.ToList();
        foreach (var file in Files())
        {
            try
            {
                boxes.AddRange(DescribeFunctions(file.Path, Load(file.Path)));
            }
            catch (LevelEditException)
            {
                // Whoever uses it is told what is wrong with it.
            }
        }

        return boxes.ToArray();
    }

    public ScriptDocument Load(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var files = project ?? throw new LevelEditException("not_loaded", $"This needs {nameof(IVirtualFileSystem)}, which no loaded module provides.");
        if (!ScriptFiles.IsScript(path))
        {
            throw new LevelEditException("invalid_path", $"\"{path}\" does not end in {ScriptFiles.Extension}.", "A script is a file like \"materials/wood.script\".");
        }

        if (files.Find(path) is not { IsFolder: false })
        {
            var known = Files().Select(file => file.Path).ToList();
            throw new LevelEditException("no_file", $"There is no script \"{path}\".", known.Count == 0 ? "The project has no scripts yet. Write one with file-write." : $"There are {string.Join(", ", known)}.");
        }

        return format.Read(path, files.Read(path));
    }

    public IReadOnlyList<ScriptProblem> Check(string path, ScriptDocument? script = null)
    {
        if (checker.Check(path, script ?? Load(path), LoadOnce(), out var problems) is not { Surface: >= 0 } found || shaders == null)
        {
            return problems;
        }

        shaders.Compile(found, out var others);
        return [.. others, .. problems];
    }

    public ScriptReading Read(string path, ScriptDocument script)
    {
        return checker.Read(path, script, LoadOnce());
    }

    private IEnumerable<FileEntry> Files()
    {
        return project == null ? [] : ScriptFiles.In(project, "");
    }

    /// <summary>Reads every other script once.</summary>
    private Func<string, ScriptDocument> LoadOnce()
    {
        var read = new Dictionary<string, ScriptDocument>(StringComparer.OrdinalIgnoreCase);
        return path => read.TryGetValue(path, out var known) ? known : read[path] = Load(path);
    }

    private static IEnumerable<ScriptBoxInfo> DescribeFunctions(string path, ScriptDocument script)
    {
        return script.Functions.Select(function =>
        {
            var acts = script.Boxes.Any(box => box.In == function.Name && box.Kind == ScriptKinds.Function && box.Then.Length > 0);
            return new ScriptBoxInfo($"{path}:{function.Name}", function.About, function.Takes.Select(pin => new ScriptInput(pin.Name, pin.Type, pin.About) { Default = pin.Default, IsNeeded = pin.Default == null }).ToArray(),
                function.Gives.ToArray(), acts ? [""] : [], !acts);
        });
    }
}
