//
// DrawCommands.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using Fluint.Layer.Commands;
using Fluint.Layer.Levels;
using Fluint.Layer.Playing;

namespace Fluint.Flows.Commands;

/// <summary>What the commands that draw flows share: the same steps, and the same history, as a person in the panel.</summary>
public abstract class DrawCommand<TArguments>(LevelWorkspace? workspace, IFlowRunner? runner, IFlowEditor? editor) : FlowCommand<TArguments>(workspace, runner) where TArguments : class
{
    protected const string WhichFlow = "The flow: \"life\" is flows/life.flow. Left out, it is the one that the flow panel shows.";

    protected IFlowEditor Editor => editor ?? throw new LevelEditException("not_loaded", $"This needs {nameof(IFlowEditor)}, which no loaded module provides.");

    protected FlowView? View => workspace?.Flows.View;

    protected string By => Context.Caller.ToString();

    protected string PathOf(string? flow)
    {
        return !string.IsNullOrWhiteSpace(flow) ? FlowFiles.PathFor(flow)
            : View?.Path ?? throw new LevelEditException("no_flow", "It was not said which flow, and none is open in the flow panel.", "Give its name, for example \"life\".");
    }

    /// <summary>What an agent has to know after a change. It knows what it has just asked for.</summary>
    protected static CommandResult Brief(FlowDrawing drawing, string done)
    {
        var problems = drawing.Problems.Count > 0 ? drawing.Problems : null;
        return Answer(new { Flow = drawing.Path, drawing.Version, Boxes = drawing.Flow.Boxes.Length, CanRun = !drawing.Problems.Any(problem => problem.IsError), Problems = problems, Step = drawing.Undo.LastOrDefault() },
            string.Join('\n', [done, .. drawing.Problems.Select(problem => $"  {TextOf(problem)}")]));
    }
}

[Command("flow-show", "Shows a flow with all its boxes, wires and settings, where they are drawn, what is wrong with it, and what can be undone. " +
                      "Without a name, the one that the person has open in the flow panel, and which boxes they have selected.", Access = CommandAccess.Read)]
public sealed class FlowShow(LevelWorkspace? workspace = null, IFlowRunner? runner = null, IFlowEditor? editor = null) : DrawCommand<FlowShow.Arguments>(workspace, runner, editor)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var drawing = Editor.Look(PathOf(arguments.Flow));
        var flow = drawing.Flow;
        var isShown = string.Equals(View?.Path, drawing.Path, StringComparison.OrdinalIgnoreCase);
        var text = new StringBuilder($"{drawing.Path}: {flow.Boxes.Length} boxes. {flow.About}".TrimEnd());
        foreach (var box in flow.Boxes)
        {
            text.Append(CultureInfo.InvariantCulture, $"\n  {box.Name} ({box.Node}){(isShown && View!.Selected.Contains(box.Name) ? " selected" : "")}");
            text.Append(string.Concat(box.Settings.Select(setting => $" {setting.Key}={setting.Value}")));
            text.Append(string.Concat(box.Wires.Select(wire => $"\n    {wire.Port} → {wire.To}.{wire.ToPort}")));
        }

        text.Append(string.Concat(drawing.Problems.Select(problem => $"\n{TextOf(problem)}")));
        text.Append(drawing.Damage == null ? "" : $"\nThe file cannot be read now, and this is the last flow that could be: {drawing.Damage}");
        return Answer(new
        {
            Flow = drawing.Path, drawing.Version, flow.About, flow.Beat, flow.Grid, flow.Settings,
            Boxes = flow.Boxes.Select(box => new
            {
                box.Name, Box = box.Node, Settings = box.Settings.Count > 0 ? box.Settings : null, At = drawing.Places[box.Name],
                Wires = box.Wires.Length > 0 ? box.Wires.Select(wire => new { From = $"{box.Name}.{wire.Port}", To = $"{wire.To}.{wire.ToPort}" }) : null
            }),
            drawing.Problems, drawing.Damage, Undo = drawing.Undo.TakeLast(10), Redo = drawing.Redo.TakeLast(10),
            Panel = View is not { Trail.Count: > 0 } view ? null : new { Shows = view.Path, Way = view.Trail, Selected = isShown ? view.Selected.Order(StringComparer.Ordinal) : null }
        }, text.ToString());
    }

    public sealed class Arguments
    {
        [Parameter(WhichFlow)]
        public string? Flow { get; init; }
    }
}

[Command("flow-edit", "Changes a flow box by box and wire by wire, and writes the file at once. All changes are one step that flow-undo takes back; if one of them is not possible, none is made. " +
                      "A flow that runs on the open level goes on with the new rules, and living things grow again. The changes: " +
                      """{"op":"add_box","box":"count","name":"how many","at":[200,0],"settings":{}} {"op":"remove_box","name":"x"} {"op":"move_box","name":"x","at":[0,0]} """ +
                      """{"op":"rename_box","name":"x","to":"y"} {"op":"set","name":"x","settings":{"count":3},"unset":["lean"]} {"op":"connect","from":"x.out","to":"y.in"} """ +
                      """{"op":"cut","from":"x.out","to":"y.in"} {"op":"set_flow","about":"…","beat":0.2,"grid":{"size":[32,1,32],"layers":{"alive":"small"}},"settings":{"height":6},"unset":[]} """ +
                      """{"op":"tidy"}. "grid":false removes the grid. flow-boxes has the boxes and their ports.""", Access = CommandAccess.Write)]
public sealed class FlowEdit(LevelWorkspace? workspace = null, IFlowRunner? runner = null, IFlowEditor? editor = null) : DrawCommand<FlowEdit.Arguments>(workspace, runner, editor)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var path = PathOf(arguments.Flow);
        var before = Editor.Look(path);
        var after = Editor.Change(path, Read(arguments.Changes), By, arguments.Label);
        return Brief(after, after.Version == before.Version ? "Nothing changed." : $"{after.Undo[^1].Label} in {path}.");
    }

    private static List<FlowChange> Read(string json)
    {
        // The types are from Fluint.Layer, so nothing of this module stays in the options.
        var options = new JsonSerializerOptions(LevelJson.OptionsFor(typeof(FlowChange))) { AllowOutOfOrderMetadataProperties = true, RespectRequiredConstructorParameters = true };
        try
        {
            return json.TrimStart().StartsWith('[') ? JsonSerializer.Deserialize<List<FlowChange>>(json, options)! : [JsonSerializer.Deserialize<FlowChange>(json, options)!];
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException)
        {
            throw new LevelEditException("invalid_json", $"The changes cannot be read: {exception.Message}",
                "Each one is an object with an \"op\", such as {\"op\":\"connect\",\"from\":\"x.out\",\"to\":\"y.in\"}. The description of flow-edit has all of them.");
        }
    }

    public sealed class Arguments
    {
        [Parameter("One change as an object, or a list of them.", Rest = true, Json = true)]
        public required string Changes { get; init; }

        [Parameter(WhichFlow)]
        public string? Flow { get; init; }

        [Parameter("What to call the step in the history.")]
        public string? Label { get; init; }
    }
}

[Command("flow-undo", "Takes back the last change of a flow, whoever made it. Every flow has a history of its own.", Access = CommandAccess.Write)]
public sealed class FlowUndo(LevelWorkspace? workspace = null, IFlowRunner? runner = null, IFlowEditor? editor = null) : DrawCommand<FlowShow.Arguments>(workspace, runner, editor)
{
    protected override CommandResult Execute(FlowShow.Arguments arguments)
    {
        var drawing = Editor.Undo(PathOf(arguments.Flow), By);
        return Brief(drawing, $"Took back: {drawing.Redo[^1].Label}, by {drawing.Redo[^1].By}.");
    }
}

[Command("flow-redo", "Does the change again that flow-undo took back.", Access = CommandAccess.Write)]
public sealed class FlowRedo(LevelWorkspace? workspace = null, IFlowRunner? runner = null, IFlowEditor? editor = null) : DrawCommand<FlowShow.Arguments>(workspace, runner, editor)
{
    protected override CommandResult Execute(FlowShow.Arguments arguments)
    {
        var drawing = Editor.Redo(PathOf(arguments.Flow), By);
        return Brief(drawing, $"Did again: {drawing.Undo[^1].Label}.");
    }
}

[Command("flow-new", "Makes a new flow without boxes. flow-edit fills it.", Access = CommandAccess.Write)]
public sealed class FlowNew(LevelWorkspace? workspace = null, IFlowRunner? runner = null, IFlowEditor? editor = null) : DrawCommand<FlowNew.Arguments>(workspace, runner, editor)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var drawing = Editor.Make(FlowFiles.PathFor(arguments.Flow), By);
        return Brief(drawing, $"Made {drawing.Path}.");
    }

    public sealed class Arguments
    {
        [Parameter("Its name: \"life\" becomes flows/life.flow.")]
        public required string Flow { get; init; }
    }
}

[Command("flow-gather", "Makes a box of boxes: moves them into a new flow and puts one box in their place. Wires that lead in and out become its ports, " +
                        "and settings of the flow that they use become its settings.", Access = CommandAccess.Write)]
public sealed class FlowGather(LevelWorkspace? workspace = null, IFlowRunner? runner = null, IFlowEditor? editor = null) : DrawCommand<FlowGather.Arguments>(workspace, runner, editor)
{
    protected override CommandResult Execute(Arguments arguments)
    {
        var (path, into) = (PathOf(arguments.Flow), FlowFiles.PathFor(arguments.Into));
        return Brief(Editor.Gather(path, arguments.Boxes, into, By), $"{arguments.Boxes.Length} boxes of {path} are in {into} now. flow-undo brings them back; the new file stays.");
    }

    public sealed class Arguments
    {
        [Parameter("The name of the new flow: \"spread\" becomes flows/spread.flow.")]
        public required string Into { get; init; }

        [Parameter("The names of the boxes.")]
        public required string[] Boxes { get; init; }

        [Parameter(WhichFlow)]
        public string? Flow { get; init; }
    }
}
