//
// RoundAction.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Editor.Map.Panels;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Localization;

namespace Fluint.Editor.Map.Tools;

/// <summary>Rounds or bevels the picked edges, those around the picked faces, or all of one block. The size follows the mouse.</summary>
/// <param name="map">The editor.</param>
/// <param name="rounder">Knows how much fits. Null when no loaded module does; then the operation stops where it has to.</param>
/// <param name="texts">The translations.</param>
public sealed class RoundAction(MapController map, ISolidRounder? rounder, ILocalizationManager? texts)
{
    private int _steps = RoundEdgesRequest.UsualSteps;

    /// <summary>How many steps the next edges get. It goes into the operation; this is only what is offered first.</summary>
    public int Steps
    {
        get => _steps;
        set => _steps = Math.Clamp(value, 1, ISolidRounder.MostSteps);
    }

    public FollowAction Follow => new(MapKeys.Round, texts.Text("action.round", "Round edges"), Icons.Round, false, Begin, WhyNot) { OtherWords = texts.Text("action.round.words", "bevel fillet chamfer smooth") };

    /// <summary>How many steps, in words.</summary>
    public string StepsText => _steps == 1 ? texts.Text("round.bevel", "bevel") : texts.Text("round.steps", "{0} steps", _steps);

    private string? WhyNot()
    {
        return map.WhyNotWork() ?? map.Edit.WhyNot(RoundEdgesRequest.Operation)
            ?? (map.Edit.IsOn && map.Edit.Kind == ElementKind.Corners
                ? texts.Text("edit.round.only_edges", "Edges can be rounded, and those around faces. {0} picks edges.", map.Keys.NameOf(MapKeys.Edges))
                : Block == null ? texts.Text("round.one_block", "Select one block to round its edges, or open it with {0} to choose some.", map.Keys.NameOf(MapKeys.EditMode))
                : map.Operations.All(known => known.Name != RoundEdgesRequest.Operation)
                    ? texts.Text("edit.no_operation", "This needs the operation {0}, and no loaded module has it.", RoundEdgesRequest.Operation)
                : null);
    }

    private Solid? Block => map.Session.Selection.Objects is [var id] && map.Scene.Find(id) is { Kind: LevelObjectKind.Solid, Solid: { } solid } ? solid : null;

    private void Begin()
    {
        if (WhyNot() is { } problem)
        {
            map.Say(problem, true);
            return;
        }

        var (selection, solid) = (map.Session.Selection, Block!);
        IReadOnlyList<SolidEdge> edges = selection.Editing == ElementKind.Edges ? [.. selection.Edges] : [];
        var faces = selection.Editing == ElementKind.Faces ? FaceSelector.Of(selection.Faces.AsSpan()) : null;
        float? most;
        try
        {
            var wanted = RoundEdgesRequest.EdgesOf(solid, edges, faces == null ? [] : [.. selection.Faces]);
            most = (float?)rounder?.Largest(solid, wanted);
        }
        catch (LevelEditException exception)
        {
            map.Say($"{exception.Message} {exception.Hint}", true);
            return;
        }

        map.BeginAmount(new MapAmount
        {
            Label = "round edges",
            Origin = map.SelectionBounds!.Value.Center,
            Most = most,
            Text = size => size > 0 && size >= most
                ? texts.Text("round.most", "{0} · {1} · no more fits", Snapping.Metres(size), StepsText)
                : $"{Snapping.Metres(size)} · {StepsText}",
            Hint = texts.Text("round.hint", "Scroll or digits: how round it is"),
            Counts = new RoundSteps(map, this, texts),
            Request = size => new RoundEdgesRequest { Object = selection.Objects[0].ToString(), Edges = edges, Faces = faces, Size = size, Steps = Steps }
        }, map.Pointer);
    }
}
