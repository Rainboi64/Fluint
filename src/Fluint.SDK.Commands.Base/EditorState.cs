//
// EditorState.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Linq;
using System.Reflection;
using Fluint.Layer.Commands;
using Fluint.Layer.Editor;
using Fluint.Layer.Editor.Geometry;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Editor.Viewport;

namespace Fluint.SDK.Commands.Base;

[Command("editor-state", "Reports how the editor is set up right now: object or edit mode, the active tool and " +
                         "the tools there are, what a click selects, and what is being drawn.",
    Access = CommandAccess.Read)]
public class EditorState : Command<NoArguments>
{
    private readonly IEditorModeManager _modes;
    private readonly IGeometrySystem _system;
    private readonly IViewportRegistry _viewports;

    // All optional: this command reports what there is, and in a host without a window there is less.
    public EditorState(IGeometrySystem system = null, IEditorModeManager modes = null,
        IViewportRegistry viewports = null)
    {
        _system = system;
        _modes = modes;
        _viewports = viewports;
    }

    public override CommandResult Run(NoArguments arguments)
    {
        if (_system is null)
        {
            return SceneIds.NoScene;
        }

        var system = _system;
        var mode = _modes is null ? null : CommandNaming.ToSnakeCase(_modes.Mode.ToString());

        // Tools belong to a viewport. Without a window there is none, and so no active tool.
        var viewport = _viewports?.Current ?? _viewports?.Viewports.FirstOrDefault();

        var tools = viewport?.Tools;
        var activeTool = tools?.ActiveTool is null ? null : NameOf(tools.ActiveTool);

        return CommandResult.Ok(new
        {
            mode,
            active_tool = activeTool,
            tools = tools?.Tools.Select(NameOf).ToList() ?? [],
            modal_operation_running = tools?.Modal is not null,
            selection_mode = CommandNaming.ToSnakeCase(system.SelectionMode.ToString()),
            render_surfaces = system.RenderSurfaces,
            render_wireframe = system.RenderWireframe
        }, $"Mode: {mode ?? "unknown"}. Active tool: {activeTool ?? "none"}. Selection mode: {system.SelectionMode}.");
    }

    // The name shown on the tool's button, or the class name for a tool without one.
    private static string NameOf(ITool tool)
    {
        return tool.GetType().GetCustomAttribute<ToolAttribute>()?.DisplayName ?? tool.GetType().Name;
    }
}
