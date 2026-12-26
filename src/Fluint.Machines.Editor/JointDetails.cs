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

/// <summary>A selected joint in the panel "Details": what it joins, where it is now, its motor, the forces, its limits, its teeth or its wheels.</summary>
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
        var now = Read(context, document.IdOf(entity));
        var isDriven = joint.Kind is JointKind.Hinge or JointKind.Slider;
        if (isDriven)
        {
            DrawNow(ui, context, joint.Kind, document.IdOf(entity));
            DrawMotor(ui, context, entity, joint.Kind, id);
            DrawResistance(ui, context, entity, joint.Kind, id, now);
            DrawSpring(ui, context, entity, joint.Kind, id);
            DrawLimits(ui, context, entity, joint.Kind, id);
        }

        DrawForces(ui, now);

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
            context.ExecuteJson(LevelJson.Serialize(has ? new { op = "set_motor", joint = id, speed = JointMaker.SpeedOf(kind) } : (object)new { op = "set_motor", joint = id }));
            return;
        }

        if (has)
        {
            Values(ui, context, "set_motor", id, motor, name => (name, kind) switch
            {
                ("strongest", JointKind.Hinge) => "N·m",
                ("strongest", _) => "N",
                ("lets_go", JointKind.Hinge) => "rpm",
                (_, JointKind.Hinge) => "rpm",
                _ => "m/s"
            });
            DrawPlace(ui, context, entity, kind, id);
        }
    }

    private void DrawPlace(IPanelUi ui, IMapContext context, Entity entity, JointKind kind, string id)
    {
        var has = context.Document.Registry.TryGet<MotorPlace>(entity, out var place);
        if (ui.Checkbox($"place.{id}", ref has, texts.Text("place", "Goes to a place"), texts.Text("place.hint", "It goes there and holds it, instead of going on and on. The speed is how fast it goes there.")))
        {
            context.ExecuteJson(LevelJson.Serialize(has ? new { op = "set_motor", joint = id, to = kind == JointKind.Hinge ? 30f : 0.3f } : (object)new { op = "set_motor", joint = id, endless = true }));
            return;
        }

        if (has)
        {
            Values(ui, context, "set_motor", id, place, _ => kind == JointKind.Hinge ? "°" : "m");
        }
    }

    // Only while it runs, and only in a machine that feels its weight: nothing else knows a force.
    private void DrawForces(IPanelUi ui, JointReading? now)
    {
        if (now is { HasLetGo: true })
        {
            ui.Text(texts.Text("let_go", "The motor has let go"), ThemeColor.Muted);
        }
        else if (now is { MotorForce: { } force, MostMotorForce: { } most })
        {
            ui.Text(texts.Text("force", "The motor gives {0}, at most {1} so far", Texts.ForceOf(now, force), Texts.ForceOf(now, most)), ThemeColor.Muted);
        }

        if (now?.SpringForce is { } spring)
        {
            ui.Text(texts.Text("spring.force", "The spring gives {0}", Texts.ForceOf(now, spring)), ThemeColor.Muted);
        }

        if (now is { Kind: JointKind.Cam })
        {
            DrawCam(ui, now);
        }
        else if (now?.LoadInNewtons is { } load)
        {
            ui.Text(texts.Text("load", "The joint holds {0}", Texts.LoadOf(load)), ThemeColor.Muted);
        }
    }

    private void DrawCam(IPanelUi ui, JointReading now)
    {
        if (now is { Gap: { } gap, LoadInNewtons: { } push })
        {
            ui.Text(gap > 0 ? texts.Text("cam.off", "It has lifted off by {0}", Texts.LengthOf(gap)) : texts.Text("cam.push", "It touches, and is pushed with {0}", Texts.LoadOf(push)), ThemeColor.Muted);
        }

        ui.Text(now.FeelsWeight ? texts.Text("cam.weighed", "The outline only pushes. A spring or its weight has to bring the part back.")
            : texts.Text("cam.exact", "It always lies on the outline and cannot lift off, because this machine does not feel its weight. A spring or a loose part changes that."), ThemeColor.Muted);
    }

    // What holds a joint back changes nothing in a machine that only moves as its motors say.
    private void DrawResistance(IPanelUi ui, IMapContext context, Entity entity, JointKind kind, string id, JointReading? now)
    {
        if (context.Document.Registry.TryGet<JointResistance>(entity, out var resistance) || now is { FeelsWeight: true })
        {
            Values(ui, context, "set_joint", id, resistance, name => (name, kind) switch
            {
                ("friction", JointKind.Hinge) => "N·m",
                ("friction", _) => "N",
                (_, JointKind.Hinge) => "N·m/rpm",
                _ => "N·s/m"
            });
        }
    }

    private void DrawSpring(IPanelUi ui, IMapContext context, Entity entity, JointKind kind, string id)
    {
        var has = context.Document.Registry.TryGet<JointSpring>(entity, out var spring);
        if (ui.Checkbox($"spring.{id}", ref has, texts.Text("spring", "Spring"), texts.Text("spring.hint", "Pulls it to one place. With a spring the whole machine feels its weight.")))
        {
            context.ExecuteJson(LevelJson.Serialize(new { op = "set_joint", joint = id, stiffness = !has ? 0f : kind == JointKind.Hinge ? 1f : 1000f }));
            return;
        }

        if (has)
        {
            ui.Text(texts.Text("spring.weight", "The whole machine feels its weight"), ThemeColor.Muted);
            Values(ui, context, "set_joint", id, spring, name => (name, kind) switch
            {
                ("stiffness", JointKind.Hinge) => "N·m/°",
                ("stiffness", _) => "N/m",
                (_, JointKind.Hinge) => "°",
                _ => "m"
            });
        }
    }

    private JointReading? Read(IMapContext context, StableId id)
    {
        try
        {
            return machines?.Read(context.Document, id);
        }
        catch (LevelEditException)
        {
            // What is wrong with it is said by the panel "Machine".
            return null;
        }
    }

    private void DrawLimits(IPanelUi ui, IMapContext context, Entity entity, JointKind kind, string id)
    {
        var has = context.Document.Registry.TryGet<JointLimits>(entity, out var limits);
        if (ui.Checkbox($"limits.{id}", ref has, texts.Text("limits", "Limits"), texts.Text("limits.hint", "How far it can go. The machine stands still when it gets there.")))
        {
            var reach = kind == JointKind.Hinge ? 90f : 0.5f;
            context.ExecuteJson(LevelJson.Serialize(has ? new { op = "set_joint", joint = id, least = -reach, most = reach } : (object)new { op = "set_joint", joint = id, unlimited = true }));
            return;
        }

        if (has)
        {
            Values(ui, context, "set_joint", id, limits, _ => kind == JointKind.Hinge ? "°" : "m");
        }
    }

    /// <summary>The values of a component. The operations call them like the component does.</summary>
    private void Values(IPanelUi ui, IMapContext context, string operation, string id, object component, Func<string, string>? unitOf)
    {
        var described = DescribedValues.Of(component.GetType());
        foreach (var info in described.Values)
        {
            var json = described.Get(component, info.Name);
            if (!ui.Value($"{info.Name}.{id}", unitOf == null ? info : info with { Unit = unitOf(info.Name) }, ref json) || json == null)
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
