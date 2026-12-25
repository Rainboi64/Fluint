//
// ScriptFinder.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Configuration;
using Fluint.Layer.Levels;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Scripts.Engine;

/// <summary>Reads the scripts of the project and turns them into code.</summary>
internal sealed class ScriptFinder(IScriptChecker checker, IScriptFormat format, IVirtualFileSystem? project, IConfigurationManager? configuration)
{
    public IEnumerable<FileEntry> Files()
    {
        return project == null ? [] : ScriptFiles.In(project);
    }

    public ScriptDocument Load(string path)
    {
        var files = project ?? throw new LevelEditException("not_loaded", $"This needs {nameof(IVirtualFileSystem)}, which no loaded module provides.");
        if (!ScriptFiles.IsScript(path))
        {
            throw new LevelEditException("invalid_path", $"\"{path}\" does not end in {ScriptFiles.Extension}.", "A script is a file like \"scripts/life.script\".");
        }

        if (files.Find(path) is not { IsFolder: false })
        {
            var known = Files().Select(file => file.Path).ToList();
            throw new LevelEditException("no_file", $"There is no script \"{path}\".", known.Count == 0 ? "The project has no scripts yet. Write one with file-write." : $"There are {string.Join(", ", known)}.");
        }

        return format.Read(path, files.Read(path));
    }

    public RunLimits LimitsOf(RunLimits? own)
    {
        return RunLimits.For(own, configuration);
    }

    /// <summary>What a script consists of, without turning it into code.</summary>
    public CheckedScript? Check(string path, ScriptDocument script, out IReadOnlyList<ScriptProblem> problems)
    {
        var read = new Dictionary<string, ScriptDocument>(StringComparer.Ordinal);
        return checker.Check(path, script, other =>
        {
            if (!read.TryGetValue(other, out var document))
            {
                read.Add(other, document = Load(other));
            }

            return document;
        }, LimitsOf(null), out problems);
    }

    /// <param name="path">Where it is, or will be.</param>
    /// <param name="script">The script.</param>
    /// <param name="limits">What it may use.</param>
    /// <param name="read">The other scripts that were read already. Those that are read now are added.</param>
    /// <param name="problems">What is wrong with it.</param>
    /// <returns>Null when there is an error.</returns>
    public ScriptProgram? Compile(string path, ScriptDocument script, RunLimits limits, Dictionary<string, ScriptDocument> read, out IReadOnlyList<ScriptProblem> problems)
    {
        try
        {
            return checker.Check(path, script, LoadOnce, limits, out problems) is { } found ? ScriptCompiler.Compile(found) : null;
        }
        catch (ScriptException exception)
        {
            problems = [new ScriptProblem(exception.Box, exception.Message, exception.Hint)];
            return null;
        }
        catch (InsufficientExecutionStackException)
        {
            problems = [new ScriptProblem("", "Its boxes go too deep into each other.", "Put some of them into a function, or keep a value in a variable.")];
            return null;
        }

        ScriptDocument LoadOnce(string other)
        {
            if (!read.TryGetValue(other, out var document))
            {
                read.Add(other, document = Load(other));
            }

            return document;
        }
    }

    /// <summary>What is known about a script that is being drawn.</summary>
    public ScriptReading Read(string path, ScriptDocument script, RunLimits limits)
    {
        var read = new Dictionary<string, ScriptDocument>(StringComparer.OrdinalIgnoreCase);
        return checker.Read(path, script, other => read.TryGetValue(other, out var known) ? known : read[other] = Load(other), limits);
    }
}
