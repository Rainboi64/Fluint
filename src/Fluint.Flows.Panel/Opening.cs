//
// Opening.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Playing;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Flows.Panel;

/// <summary>Shows a flow in the panel, beside the 3D view, so that one sees what it does in the level.</summary>
internal static class Opening
{
    /// <param name="path">The flow, or null for the list of all.</param>
    public static void Open(LevelWorkspace workspace, IFlowEditor editor, IPanelLayout? layout, string? path, string by)
    {
        var view = workspace.Flows.View;
        if (path != null)
        {
            editor.Look(path); // Says what is wrong before anything has changed.
        }

        if (path == null || view.Trail is not [{ } only] || only.Path != path)
        {
            view.Trail.Clear();
            view.Selected.Clear();
            view.Trail.AddRange(path == null ? [] : [new FlowPlace(path)]);
        }

        view.Opened++;
        try
        {
            layout?.OpenBeside(FlowPanel.PanelId, MapViews.PanelOf(LevelView.Perspective), by);
        }
        catch (PanelException exception)
        {
            throw new LevelEditException("no_panel", exception.Message);
        }
    }
}

/// <summary>A double click on a flow in the Files panel.</summary>
public sealed class FlowOpener(LevelWorkspace workspace, IFlowEditor editor, IPanelLayout? layout = null) : IFileOpener
{
    public bool CanOpen(string path)
    {
        return FlowFiles.IsFlow(path);
    }

    public void Open(string path, string by)
    {
        Opening.Open(workspace, editor, layout, path, by);
    }
}

[Command("flow-open", "Shows a flow to the person in the flow panel, beside the 3D view. flow-show says what is open there. " +
                      "The screen belongs to the person: use it when they asked to see the flow. Every other command for flows works without it.", Access = CommandAccess.Write)]
public sealed class FlowOpenCommand(LevelWorkspace workspace, IFlowEditor? editor = null, IPanelLayout? layout = null) : Command<FlowOpenCommand.Arguments>
{
    public override CommandResult Run(Arguments arguments)
    {
        try
        {
            var path = string.IsNullOrWhiteSpace(arguments.Flow) ? null : FlowFiles.PathFor(arguments.Flow);
            Opening.Open(workspace, editor ?? throw new LevelEditException("not_loaded", $"This needs {nameof(IFlowEditor)}, which no loaded module provides."), layout, path, Context.Caller.Name);
            return CommandResult.Text(path == null ? "The flow panel shows the list of all flows." : $"The flow panel shows {path}.");
        }
        catch (LevelEditException exception)
        {
            var error = LevelError.From(exception);
            return new CommandResult(CommandStatus.Failure, JsonDocument.Parse(LevelJson.Serialize(new { error })).RootElement, $"{error.Message} {error.Hint}".TrimEnd());
        }
    }

    public sealed class Arguments
    {
        [Parameter("The flow: \"life\" is flows/life.flow. Left out, the panel shows the list of all.")]
        public string? Flow { get; init; }
    }
}
