//
// Opening.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Linq;
using System.Text.Json;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Scripts;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Scripts.Panel;

/// <summary>Shows a script in the panel, beside the 3D view, so that one sees the material in the level.</summary>
internal static class Opening
{
    /// <param name="workspace">Has what is open.</param>
    /// <param name="editor">Reads it.</param>
    /// <param name="layout">Where the panels are.</param>
    /// <param name="path">The script, or null for the list of all.</param>
    /// <param name="function">One of its functions, or empty.</param>
    /// <param name="by">Who opens it.</param>
    public static void Open(LevelWorkspace workspace, IScriptEditor editor, IPanelLayout? layout, string? path, string function, string by)
    {
        var view = workspace.Scripts.View;
        if (path == null)
        {
            view.Trail.Clear();
            view.Opened++;
        }
        else
        {
            var drawing = editor.Look(path); // Says what is wrong before anything has changed.
            if (function.Length > 0 && !drawing.Script.Functions.Any(one => one.Name == function))
            {
                throw new LevelEditException("unknown_function", $"\"{path}\" has no function \"{function}\".");
            }

            view.Open(path, function);
        }

        workspace.Selection.Show(Board.Source);
        try
        {
            layout?.OpenBeside(ScriptPanel.PanelId, MapViews.PanelOf(LevelView.Perspective), by);
        }
        catch (PanelException exception)
        {
            throw new LevelEditException("no_panel", exception.Message);
        }
    }
}

/// <summary>A double click on a script in the Files panel.</summary>
public sealed class ScriptOpener(LevelWorkspace workspace, IScriptEditor editor, IPanelLayout? layout = null) : IFileOpener
{
    public bool CanOpen(string path)
    {
        return ScriptFiles.IsScript(path);
    }

    public void Open(string path, string by)
    {
        Opening.Open(workspace, editor, layout, path, "", by);
    }
}

[Command("script-open", "Shows a script to the person in the script panel, beside the 3D view. script-show says what is open there. " +
                        "The screen belongs to the person: use it when they asked to see the script. Every other command for scripts works without it.", Access = CommandAccess.Write)]
public sealed class ScriptOpenCommand(LevelWorkspace workspace, IScriptEditor? editor = null, IPanelLayout? layout = null) : Command<ScriptOpenCommand.Arguments>
{
    public override CommandResult Run(Arguments arguments)
    {
        try
        {
            var path = string.IsNullOrWhiteSpace(arguments.Script) ? null : ScriptFiles.PathFor(arguments.Script);
            Opening.Open(workspace, editor ?? throw new LevelEditException("not_loaded", $"This needs {nameof(IScriptEditor)}, which no loaded module provides."), layout, path, arguments.Function ?? "", Context.Caller.Name);
            return CommandResult.Text(path == null ? "The script panel shows the list of all scripts." : $"The script panel shows {path}.");
        }
        catch (LevelEditException exception)
        {
            var error = LevelError.From(exception);
            return new CommandResult(CommandStatus.Failure, JsonDocument.Parse(LevelJson.Serialize(new { error })).RootElement, $"{error.Message} {error.Hint}".TrimEnd());
        }
    }

    public sealed class Arguments
    {
        [Parameter("The script: \"wood\" is materials/wood.script. Left out, the panel shows the list of all.")]
        public string? Script { get; init; }

        [Parameter("A function of it to look into.")]
        public string? Function { get; init; }
    }
}
