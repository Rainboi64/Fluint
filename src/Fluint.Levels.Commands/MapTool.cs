//
// MapTool.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Linq;
using Fluint.Layer.Commands;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;

namespace Fluint.Levels.Commands;

[Command("map-tool", "Chooses the tool of the person at the screen, for example select or block, and what the block tool builds.", Access = CommandAccess.Write)]
public sealed class MapTool(ModulePacket packet, LevelWorkspace? workspace = null, ILevelEditor? editor = null) : MapCommand<MapTool.Arguments>(workspace)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        // Asked for now and not in the constructor: tools come and go with their modules.
        var known = packet.GetInstances().OfType<IMapTool>().OrderBy(tool => tool.Order).ToList();
        var tools = known.Where(tool => !tool.IsForElements).Select(tool => tool.Id).ToList();
        var editTools = known.Where(tool => tool.IsForElements).Select(tool => tool.Id).ToList();
        if (arguments.Tool is { } tool)
        {
            if (editTools.Contains(tool))
            {
                Map.ElementTool = tool;
            }
            else
            {
                Map.Tool = tools.Contains(tool)
                    ? tool
                    : throw new LevelEditException("unknown_tool", $"There is no tool \"{tool}\".", $"There are {string.Join(", ", tools.Concat(editTools))}.");
            }
        }

        if (arguments.Shape is { } shape)
        {
            var operations = Need(editor).GetOperations().Select(operation => operation.Name).Where(name => name.StartsWith("create_", StringComparison.Ordinal)).ToList();
            var name = shape.StartsWith("create_", StringComparison.Ordinal) ? shape : "create_" + shape;
            Map.Shape = operations.Contains(name)
                ? name
                : throw new LevelEditException("unknown_shape", $"There is no operation \"{name}\".", $"There are {string.Join(", ", operations)}.");
        }

        Map.Gizmo = arguments.Gizmo ?? Map.Gizmo;
        return Answer(new { Map.Tool, Map.ElementTool, Map.Shape, Map.Gizmo, Tools = tools, EditModeTools = editTools },
            $"Tool {Map.Tool}, shape {Map.Shape}, gizmo {Map.Gizmo}. Tools: {string.Join(", ", tools)}. In Edit mode: {string.Join(", ", editTools)}.");
    }

    public sealed class Arguments
    {
        [Parameter("The tool. When left out, only the list is given.")]
        public string? Tool
        {
            get;
            init;
        }

        [Parameter("What the block tool builds, such as box, stairs or create_arch.")]
        public string? Shape
        {
            get;
            init;
        }

        [Parameter("What the handles in the 3D view do.")]
        public MapGizmo? Gizmo
        {
            get;
            init;
        }
    }
}
