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
using Fluint.Layer.Flows;
using Fluint.Layer.Levels;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Flows.Engine;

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

    public static LevelEditException Invalid(string path, IReadOnlyList<FlowProblem> problems)
    {
        var errors = problems.Where(problem => problem.IsError).ToList();
        var first = errors[0];
        return new LevelEditException("invalid_flow", $"\"{path}\" cannot run. {(first.Box.Length > 0 ? $"{first.Box}: " : "")}{first.Message}{(errors.Count > 1 ? $" There are {errors.Count - 1} more errors; flow-check shows them." : "")}",
            first.Hint);
    }

    public FlowPlan? Compile(string? path, FlowDocument flow, FlowLimits limits, out IReadOnlyDictionary<string, FlowDocument> inside, out IReadOnlyList<FlowProblem> problems)
    {
        var read = new Dictionary<string, FlowDocument>(StringComparer.Ordinal);
        inside = read;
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

    public FlowLimits LimitsOf(FlowLimits? own)
    {
        var limits = own ?? configuration?.Get<FlowLimits>() ?? new FlowLimits();

        // A person can write anything into the file. With 0 or less no flow would run at all.
        return new FlowLimits
        {
            Cores = limits.Cores, Boxes = Math.Max(1, limits.Boxes), Cells = Math.Max(1, limits.Cells), Depth = Math.Max(1, limits.Depth),
            MadeObjects = Math.Max(0, limits.MadeObjects), SecondsPerTick = limits.SecondsPerTick > 0 ? limits.SecondsPerTick : 10,
            ThingsPerWire = Math.Max(1, limits.ThingsPerWire), WaitingThings = Math.Max(1, limits.WaitingThings),
            Pieces = Math.Max(1, limits.Pieces), SecondsToGrow = limits.SecondsToGrow > 0 ? limits.SecondsToGrow : 30, StepsToGrow = Math.Max(1, limits.StepsToGrow)
        };
    }
}
