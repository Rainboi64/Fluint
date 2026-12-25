//
// RepeatDetails.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Panels;

/// <summary>A selected repeat in the panel "Details": how many there are, how far apart, the angle, and the axis or the mirror.</summary>
public sealed class RepeatDetails(ILocalizationManager? texts = null) : IObjectDetails
{
    private static readonly string[] Kinds = [.. Enum.GetNames<RepeatKind>()];

    // The undo step that the drag in progress has made.
    private LevelUndoStep? _step;

    public bool Knows(LevelDocument document, Entity entity)
    {
        return document.Registry.Has<Repeat>(entity) || document.Repeats.Around(entity) != null;
    }

    public void Draw(IPanelUi ui, IMapContext context, Entity entity)
    {
        var document = context.Document;
        if (!document.Registry.TryGet<Repeat>(entity, out var numbers))
        {
            // Whoever changes this changes all of them, and should know.
            if (document.Repeats.Around(entity) is { } around)
            {
                ui.Text(texts.Text("repeat.inside", "This is repeated: all others of {0} follow it.", document.NameOf(around)), ThemeColor.Muted);
            }

            return;
        }

        var id = document.IdOf(entity).ToString();
        ui.Text(texts.Text("repeat.about", "What is in it is shown {0} times. A double click goes inside: change the first, and all others follow.", numbers.Total), ThemeColor.Muted);
        if (document.Repeats.Of(entity)?.Problem is { } problem)
        {
            ui.Text(problem, ThemeColor.Problem);
        }

        var kind = numbers.Kind.ToString();
        if (ui.Choice($"kind.{id}", ref kind, Kinds, texts.Text("repeat.kind", "Arrangement")))
        {
            Change(ui, context, id, ("kind", kind.ToLowerInvariant()));
        }

        var frame = document.PoseOf(entity);
        switch (numbers.Kind)
        {
            case RepeatKind.Row:
                Count(ui, context, id, "count", texts.Text("repeat.count", "How many"), numbers.Count);
                var way = frame.DirectionToWorld(numbers.Step).ToVector3();
                var length = MathF.Round(way.Length(), 4);
                if (ui.Number($"distance.{id}", ref length, 0.001f, null, texts.Text("repeat.distance", "Distance"), texts.Text("repeat.distance.hint", "From one to the next."), 0.01f, "m") && way.Length() > 0)
                {
                    Change(ui, context, id, ("step", way * (length / way.Length())));
                }

                if (ui.Vector($"step.{id}", ref way, texts.Text("repeat.step", "Direction"), hint: texts.Text("repeat.step.hint", "The way from one to the next: to the east, up and to the south."), unit: "m"))
                {
                    Change(ui, context, id, ("step", way));
                }

                break;
            case RepeatKind.Grid:
                Count(ui, context, id, "count", texts.Text("repeat.grid.across", "Side by side"), numbers.Count);
                Count(ui, context, id, "count_z", texts.Text("repeat.grid.rows", "Rows"), numbers.CountZ);
                Count(ui, context, id, "count_y", texts.Text("repeat.grid.floors", "Above each other"), numbers.CountY);
                var step = numbers.Step;
                if (ui.Vector($"step.{id}", ref step, texts.Text("repeat.distances", "Distances"), hint: texts.Text("repeat.distances.hint", "Side by side, above each other, and from row to row."), unit: "m"))
                {
                    Change(ui, context, id, ("step", step));
                }

                break;
            case RepeatKind.Around:
                Count(ui, context, id, "count", texts.Text("repeat.count", "How many"), numbers.Count);
                var angle = numbers.Angle;
                if (ui.Number($"angle.{id}", ref angle, null, null, texts.Text("repeat.angle", "Angle"), texts.Text("repeat.angle.hint", "From the first to the last. 360 is a full circle."), 1, "°"))
                {
                    Change(ui, context, id, ("angle", angle));
                }

                var rise = numbers.Rise;
                if (ui.Number($"rise.{id}", ref rise, null, null, texts.Text("repeat.rise", "Rise"), texts.Text("repeat.rise.hint", "How much further along the axis each is than the one before, as in a spiral staircase."), 0.01f, "m"))
                {
                    Change(ui, context, id, ("rise", rise));
                }

                var isUpright = numbers.Upright;
                if (ui.Checkbox($"upright.{id}", ref isUpright, texts.Text("repeat.upright", "Upright"), texts.Text("repeat.upright.hint", "They are only put there and not turned, like the cabins of a Ferris wheel.")))
                {
                    Change(ui, context, id, ("upright", isUpright));
                }

                Place(ui, context, id, frame, texts.Text("repeat.axis_at", "Axis at"), texts.Text("repeat.axis", "Axis"));
                break;
            default:
                Place(ui, context, id, frame, texts.Text("repeat.mirror_at", "Mirror at"), texts.Text("repeat.mirror_looks", "Mirror looks"));
                break;
        }
    }

    private void Count(IPanelUi ui, IMapContext context, string id, string name, string label, int now)
    {
        if (ui.Number($"{name}.{id}", ref now, 1, Repeat.Most, label, null, 1))
        {
            Change(ui, context, id, (name, now));
        }
    }

    private void Place(IPanelUi ui, IMapContext context, string id, Pose frame, string at, string direction)
    {
        var point = frame.Position;
        if (ui.Vector($"at.{id}", ref point, at, unit: "m"))
        {
            Change(ui, context, id, ("at", point));
        }

        var up = frame.DirectionToWorld(new Double3(0, 1, 0)).ToVector3();
        var main = Enumerable.Range(0, 3).FirstOrDefault(axis => Math.Abs(up[axis]) > 0.9999f, -1);
        var name = main < 0 ? "" : ((LevelAxis)main).ToString();
        if (ui.Choice($"axis.{id}", ref name, [.. Enum.GetNames<LevelAxis>()], direction, placeholder: texts.Text("repeat.slanted", "Slanted")))
        {
            Change(ui, context, id, ("axis", Enum.Parse<LevelAxis>(name).ToVector()));
        }
    }

    // One drag of the mouse is one undo step.
    private void Change(IPanelUi ui, IMapContext context, string id, (string Name, object Value) what)
    {
        var request = LevelJson.Serialize(new Dictionary<string, object> { ["op"] = "set_repeat", ["object"] = id, [what.Name] = what.Value });
        var steps = context.Session.History.Undo;
        var isMore = ui.IsContinuing && _step != null && ReferenceEquals(steps.LastOrDefault(), _step);
        var before = isMore ? steps.ElementAtOrDefault(steps.Count - 2) : steps.LastOrDefault();
        if (!isMore)
        {
            context.ExecuteJson(request);
        }
        else if (context.Editor.Amend(context.Session, request) is { Ok: false, Error: { } error })
        {
            context.Say(error.Message, true);
        }

        // Dragged back to where it began there is no step any more, and the newest one is about something else.
        _step = steps.LastOrDefault() is { } step && !ReferenceEquals(step, before) ? step : null;
    }
}
