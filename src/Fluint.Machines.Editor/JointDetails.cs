//
// JointDetails.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Machines;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using Fluint.Layer.Values;

namespace Fluint.Machines.Editor;

/// <summary>A selected joint in the panel "Details": what it joins, where it is now, its motor, its limits, its teeth or its wheels.</summary>
public sealed class JointDetails(IMachines? machines = null, ILocalizationManager? texts = null) : IObjectDetails
{
    // The undo step that the drag in progress has made.
    private LevelUndoStep? _step;

    public bool Knows(LevelDocument document, Entity entity)
    {
        return document.Registry.Has<Joint>(entity);
    }

    public void Draw(IPanelUi ui, IMapContext context, Entity entity)
    {
        var (document, id) = (context.Document, context.Document.IdOf(entity).ToString());
        document.Registry.TryGet<Joint>(entity, out var joint);
        ui.Text(joint.On.IsNone ? texts.Text("joins.level", "{0}: {1} on the level", texts.NameOf(joint.Kind), NameOf(document, joint.Part))
            : texts.Text("joins", "{0}: {1} on {2}", texts.NameOf(joint.Kind), NameOf(document, joint.Part), NameOf(document, joint.On)), ThemeColor.Muted);
        var isDriven = joint.Kind is JointKind.Hinge or JointKind.Slider;
        if (isDriven)
        {
            DrawNow(ui, context, joint.Kind, document.IdOf(entity));
            DrawMotor(ui, context, entity, joint.Kind, id);
            DrawLimits(ui, context, entity, joint.Kind, id);
        }

        if (document.Registry.TryGet<GearPair>(entity, out var gears))
        {
            Values(ui, context, "set_joint", id, gears, null);
        }

        if (document.Registry.TryGet<Cable>(entity, out var cable))
        {
            Values(ui, context, "set_joint", id, cable, null);
        }
    }

    // Moves the machine and not the level, so it is there only while the machine does not run by itself.
    private void DrawNow(IPanelUi ui, IMapContext context, JointKind kind, StableId id)
    {
        if (machines == null)
        {
            return;
        }

        try
        {
            var motion = context.Document.Motion;
            var value = motion.Joints.TryGetValue(id, out var state) ? kind == JointKind.Slider ? state.Value : state.Value * 180 / Math.PI : 0;
            if (motion.State == MotionState.Playing)
            {
                ui.Text(texts.Text("now", "Now at {0}", Texts.ValueOf(kind, value)));
                return;
            }

            value = Math.Round(value, 4);
            if (ui.Number($"now.{id}", ref value, null, null, texts.Text("now.label", "Move to"), texts.Text("now.hint", "Moves the machine by hand, counted from where it is at rest. The level stays as it is, and Stop puts everything back."),
                    kind == JointKind.Slider ? 0.01 : 1, kind == JointKind.Slider ? "m" : "°") && machines.Drive(context.Document, id, value) is { Arrived: false, Reason: { } reason })
            {
                context.Say(reason, true);
            }
        }
        catch (LevelEditException exception)
        {
            context.Say(exception.Message, true);
        }
    }

    private void DrawMotor(IPanelUi ui, IMapContext context, Entity entity, JointKind kind, string id)
    {
        var has = context.Document.Registry.TryGet<Motor>(entity, out var motor);
        if (ui.Checkbox($"motor.{id}", ref has, texts.Text("motor", "Motor"), texts.Text("motor.hint", "Moves it while the machine runs.")))
        {
            context.Execute(has ? new { op = "set_motor", joint = id, speed = kind == JointKind.Hinge ? 60f : 0.1f } : (object)new { op = "set_motor", joint = id });
            return;
        }

        if (has)
        {
            Values(ui, context, "set_motor", id, motor, kind == JointKind.Hinge ? "rpm" : "m/s");
        }
    }

    private void DrawLimits(IPanelUi ui, IMapContext context, Entity entity, JointKind kind, string id)
    {
        var has = context.Document.Registry.TryGet<JointLimits>(entity, out var limits);
        if (ui.Checkbox($"limits.{id}", ref has, texts.Text("limits", "Limits"), texts.Text("limits.hint", "How far it can go. The machine stands still when it gets there.")))
        {
            var reach = kind == JointKind.Hinge ? 90f : 0.5f;
            context.Execute(has ? new { op = "set_joint", joint = id, least = -reach, most = reach } : (object)new { op = "set_joint", joint = id, unlimited = true });
            return;
        }

        if (has)
        {
            Values(ui, context, "set_joint", id, limits, kind == JointKind.Hinge ? "°" : "m");
        }
    }

    /// <summary>The values of a component. The operations call them like the component does.</summary>
    private void Values(IPanelUi ui, IMapContext context, string operation, string id, object component, string? unit)
    {
        var described = DescribedValues.Of(component.GetType());
        foreach (var info in described.Values)
        {
            var json = described.Get(component, info.Name);
            if (!ui.Value($"{info.Name}.{id}", unit == null ? info : info with { Unit = unit }, ref json) || json == null)
            {
                continue;
            }

            using var value = JsonDocument.Parse(json);
            var request = LevelJson.Serialize(new Dictionary<string, object> { ["op"] = operation, ["joint"] = id, [info.Name] = value.RootElement });
            Change(ui, context, request);
        }
    }

    // One drag of the mouse is one undo step.
    private void Change(IPanelUi ui, IMapContext context, string request)
    {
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

    private static string NameOf(LevelDocument document, StableId id)
    {
        return document.Registry.TryGetEntity(id, out var entity) ? document.NameOf(entity) : "?";
    }
}
