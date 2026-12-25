//
// FlowFinder.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Configuration;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Levels;
using Fluint.Layer.Playing;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Scripts.Playing;

/// <summary>The flows of the project and the boxes there are, for everybody who prepares a flow.</summary>
internal sealed class FlowFinder(ModulePacket packet, IFlowFormat format, IVirtualFileSystem? project, IConfigurationManager? configuration)
{
    private readonly InstancedView<Dictionary<string, NodeType>> _types = packet.ViewInstances(NodeType.Find);

    /// <summary>The boxes by name. Do not keep it: a module swap replaces them.</summary>
    public Dictionary<string, NodeType> Types => _types.Value;

    public IEnumerable<FileEntry> Files()
    {
        return project == null ? [] : FlowFiles.In(project);
    }

    /// <param name="path">Where it is, or null.</param>
    /// <param name="flow">The flow.</param>
    /// <param name="limits">What it may use.</param>
    /// <param name="read">The flows inside of it that were read already. Those that are read now are added.</param>
    /// <param name="problems">What is wrong with it.</param>
    public FlowPlan? Compile(string? path, FlowDocument flow, RunLimits limits, Dictionary<string, FlowDocument> read, out IReadOnlyList<ScriptProblem> problems)
    {
        return new FlowCompiler(Types, LoadOnce, limits).Compile(path, flow, out problems);

        FlowDocument LoadOnce(string other)
        {
            if (!read.TryGetValue(other, out var document))
            {
                read.Add(other, document = Load(other));
            }

            return document;
        }
    }

    public FlowDocument Load(string path)
    {
        var files = project ?? throw new LevelEditException("not_loaded", $"This needs {nameof(IVirtualFileSystem)}, which no loaded module provides.");
        if (!FlowFiles.IsFlow(path))
        {
            throw new LevelEditException("invalid_path", $"\"{path}\" does not end in {FlowFiles.Extension}.", "A flow is a file like \"flows/life.flow\".");
        }

        if (files.Find(path) is not { IsFolder: false })
        {
            var known = FlowFiles.In(files).Select(file => file.Path).ToList();
            throw new LevelEditException("no_file", $"There is no flow \"{path}\".", known.Count == 0 ? "The project has no flows yet. Write one with file-write." : $"There are {string.Join(", ", known)}.");
        }

        return format.Read(path, files.Read(path));
    }

    public RunLimits LimitsOf(RunLimits? own)
    {
        return RunLimits.For(own, configuration);
    }
}
