//
// DrawCommands.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;
// There is a command with this name here.
using Change = Fluint.Layer.Scripts.ScriptChange;

namespace Fluint.Scripts.Commands;

/// <summary>What the commands that draw scripts share: the same steps, and the same history, as a person in the panel.</summary>
public abstract class DrawCommand<TArguments>(LevelWorkspace? workspace, IScriptEditor? editor) : ScriptCommand<TArguments>(workspace, null, null) where TArguments : class
{
    protected const string WhichScript = "The script: \"fire\" is scripts/fire.script. Left out, it is the one that the script panel shows.";

    protected IScriptEditor Editor => editor ?? throw new LevelEditException("not_loaded", $"This needs {nameof(IScriptEditor)}, which no loaded module provides.");

    protected ScriptView? View => Workspace?.Scripts.View;

    protected string By => Context.Caller.ToString();

    protected string PathOf(string? script)
    {
        return !string.IsNullOrWhiteSpace(script) ? ScriptFiles.PathFor(script)
            : View?.Place?.Path ?? throw new LevelEditException("no_script", "It was not said which script, and none is open in the script panel.", "Give its name, for example \"fire\".");
    }

    /// <summary>What an agent has to know after a change. It knows what it has just asked for.</summary>
    protected static CommandResult Brief(ScriptDrawing drawing, string done)
    {
        return Answer(new
            {
                Script = drawing.Path, drawing.Version, Boxes = drawing.Script.Boxes.Length, CanRun = !drawing.Problems.Any(problem => problem.IsError),
                Problems = drawing.Problems.Count > 0 ? drawing.Problems : null, Step = drawing.Undo.LastOrDefault()
            },
            string.Join('\n', [done, .. drawing.Problems.Select(problem => $"  {TextOf(problem)}")]));
    }
}

[Command("script-show", "Shows a script line by line, as it is in its file, what is wrong with it, and what can be undone. " +
                        "Without a name, the one that the person has open in the script panel, and which boxes they have selected.", Access = CommandAccess.Read)]
public sealed class ScriptShow(LevelWorkspace? workspace = null, IScriptEditor? editor = null, IScriptFormat? format = null) : DrawCommand<ScriptShow.Arguments>(workspace, editor)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var drawing = Editor.Look(PathOf(arguments.Script));
        var lines = (format ?? throw new LevelEditException("not_loaded", $"This needs {nameof(IScriptFormat)}, which no loaded module provides.")).Write(drawing.Script);
        var text = Encoding.UTF8.GetString(lines).TrimEnd().Split('\n');
        var place = View?.Place;
        var selected = place != null && string.Equals(place.Path, drawing.Path, StringComparison.OrdinalIgnoreCase) ? View!.Of(place).Selected.Order(StringComparer.Ordinal).ToList() : [];
        List<string> message = [$"{drawing.Path}:", .. text, .. drawing.Problems.Select(TextOf)];
        if (drawing.Damage != null)
        {
            message.Add($"The file cannot be read now, and this is the last script that could be: {drawing.Damage}");
        }

        return Answer(new
        {
            Script = drawing.Path, drawing.Version, Lines = text, drawing.Problems, drawing.Damage, Undo = drawing.Undo.TakeLast(10), Redo = drawing.Redo.TakeLast(10),
            Panel = place == null ? null : new { Shows = place.Path, In = place.Function, Selected = selected }
        }, string.Join('\n', message));
    }

    public sealed class Arguments
    {
        [Parameter(WhichScript)]
        public string? Script { get; init; }
    }
}

[Command("script-edit", "Changes a script box by box and wire by wire, and writes the file at once. All changes are one step that script-undo takes back; if one of them is not possible, none is made. " +
                        "What runs goes on with the new rules, and living things grow again. A script with mistakes is saved too, and the answer lists them. \"in\" is the function that a box is in; without it, it is outside of functions. " +
                        """{"op":"add_box","box":"set:Fire","name":"light","at":[200,0],"set":{"to":true},"in":"Branch"} {"op":"remove_box","name":"x"} {"op":"move_box","name":"x","at":[0,0]} {"op":"rename_box","name":"x","to":"y"} """ +
                        """{"op":"set","name":"x","set":{"count":3},"unset":["within"]} {"op":"connect","from":"x.number","to":"y.a"} a white wire: {"op":"connect","from":"check.yes","to":"y"} {"op":"cut","from":"x.number","to":"y.a"} """ +
                        """{"op":"add_variable","name":"Fire","type":"truth","per":"cell","default":false,"setting":false,"min":0,"max":1,"about":"…"} {"op":"set_variable","name":"Fire","type":"number","unset":["min"]} """ +
                        """{"op":"rename_variable","name":"Fire","to":"Flame"} {"op":"remove_variable","name":"Fire"} {"op":"add_function","name":"Branch","takes":[{"name":"Length","type":"number","default":2}],"gives":[]} """ +
                        """{"op":"set_function","name":"Branch","takes":[]} {"op":"rename_function","name":"Branch","to":"Twig"} {"op":"rename_pin","function":"Branch","name":"Length","to":"Long"} {"op":"remove_function","name":"Branch"} """ +
                        """{"op":"make_function","boxes":["x","y"],"into":"Spread"} {"op":"add_comment","text":"…","at":[0,0],"size":[300,200]} {"op":"set_comment","name":"comment","text":"…"} {"op":"remove_comment","name":"comment"} """ +
                        """{"op":"set_script","about":"…","beat":0.2,"grid":{"size":[32,1,32],"cell":1}} {"op":"tidy"}. "grid":false removes the grid. "shared":true in add_variable and set_variable makes it one of the level, which all scripts of the level with that name share, and "grid":{"name":"ground"} takes a grid of the level; with a size too, the script brings it when it is missing. script-boxes has the boxes and their pins.""", Access = CommandAccess.Write)]
public sealed class ScriptEdit(LevelWorkspace? workspace = null, IScriptEditor? editor = null) : DrawCommand<ScriptEdit.Arguments>(workspace, editor)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var path = PathOf(arguments.Script);
        var before = Editor.Look(path);
        var after = Editor.Change(path, Read(arguments.Changes), By, arguments.Label);
        return Brief(after, after.Version == before.Version ? "Nothing changed." : $"{after.Undo[^1].Label} in {path}.");
    }

    private static List<Change> Read(string json)
    {
        // The types are from Fluint.Layer, so nothing of this module stays in the options.
        var options = new JsonSerializerOptions(LevelJson.OptionsFor(typeof(Change))) { AllowOutOfOrderMetadataProperties = true, RespectRequiredConstructorParameters = true };
        try
        {
            return json.TrimStart().StartsWith('[') ? JsonSerializer.Deserialize<List<Change>>(json, options)! : [JsonSerializer.Deserialize<Change>(json, options)!];
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException)
        {
            throw new LevelEditException("invalid_json", $"The changes cannot be read: {exception.Message}",
                "Each one is an object with an \"op\", such as {\"op\":\"connect\",\"from\":\"x.number\",\"to\":\"y.a\"}. The description of script-edit has all of them.");
        }
    }

    public sealed class Arguments
    {
        [Parameter("One change as an object, or a list of them.", Rest = true, Json = true)]
        public required string Changes { get; init; }

        [Parameter(WhichScript)]
        public string? Script { get; init; }

        [Parameter("What to call the step in the history.")]
        public string? Label { get; init; }
    }
}

[Command("script-undo", "Takes back the last change of a script, whoever made it. Every script has a history of its own.", Access = CommandAccess.Write)]
public sealed class ScriptUndo(LevelWorkspace? workspace = null, IScriptEditor? editor = null) : DrawCommand<ScriptShow.Arguments>(workspace, editor)
{
    protected override CommandResult Execute(ScriptShow.Arguments arguments)
    {
        var drawing = Editor.Undo(PathOf(arguments.Script), By);
        return Brief(drawing, $"Took back: {drawing.Redo[^1].Label}, by {drawing.Redo[^1].By}.");
    }
}

[Command("script-redo", "Does the change again that script-undo took back.", Access = CommandAccess.Write)]
public sealed class ScriptRedo(LevelWorkspace? workspace = null, IScriptEditor? editor = null) : DrawCommand<ScriptShow.Arguments>(workspace, editor)
{
    protected override CommandResult Execute(ScriptShow.Arguments arguments)
    {
        var drawing = Editor.Redo(PathOf(arguments.Script), By);
        return Brief(drawing, $"Did again: {drawing.Undo[^1].Label}.");
    }
}

[Command("script-new", "Makes a new script without boxes. script-edit fills it.", Access = CommandAccess.Write)]
public sealed class ScriptNew(LevelWorkspace? workspace = null, IScriptEditor? editor = null) : DrawCommand<ScriptNew.Arguments>(workspace, editor)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var drawing = Editor.Make(ScriptFiles.PathFor(arguments.Script), By);
        return Brief(drawing, $"Made {drawing.Path}.");
    }

    public sealed class Arguments
    {
        [Parameter("Its name: \"fire\" becomes scripts/fire.script.")]
        public required string Script { get; init; }
    }
}
