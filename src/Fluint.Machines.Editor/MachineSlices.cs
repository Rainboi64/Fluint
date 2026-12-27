//
// MachineSlices.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Scripts;
using Fluint.Layer.UI.Panels;

namespace Fluint.Machines.Editor;

/// <summary>
///     What machines have on the wheel. Behind one slice are all the tools: they are for what is under the mouse, or else for what is selected. It is done at once when it is
///     clear what is meant, and otherwise the tool begins with it; over nothing they take the tool. A selected joint has a wheel of its own, and so has a level that runs.
/// </summary>
public sealed class MachineSlices(IJointFinder? finder = null, IMatter? matter = null, IRoundEdges? edges = null, ILevelRunner? runner = null, ILevelScripts? scripts = null, ILocalizationManager? texts = null)
    : IMapSlices
{
    /// <summary>The slice that all tools for machines are behind.</summary>
    internal const string Tools = "machine";

    // What is straight on, with the most used one in the middle.
    private static readonly (MachineVerb Verb, Key Letter)[] Places =
    [
        (MachineVerb.Cam, Key.A), (MachineVerb.Gears, Key.G), (MachineVerb.Spring, Key.P), (MachineVerb.Hinge, Key.H), (MachineVerb.Motor, Key.M),
        (MachineVerb.Slider, Key.S), (MachineVerb.Loose, Key.L), (MachineVerb.Cable, Key.C), (MachineVerb.Fixed, Key.F)
    ];

    private readonly JointMaker _maker = new(finder, matter, texts);
    private readonly AxisFinder _axes = new(edges);

    // Asked for on every frame while the wheel is open, and the same until something changes.
    private (LevelDocument Document, long Revision, StableId Object, string?[] Problems)? _known;

    public string? TitleOf(IMapContext context)
    {
        return JointOf(context) is var (entity, joint) ? texts.Text("wheel.of", "{0} selected", JointCard.WhatIs(context.Document, entity, joint, texts)) : null;
    }

    public IReadOnlyList<WheelSlice> Of(IMapContext context, MapWheel wheel)
    {
        ArgumentNullException.ThrowIfNull(wheel);
        return wheel.Kind switch
        {
            MapWheelKind.Own when wheel.Owner == this && JointOf(context) is var (entity, joint) => [.. OfJoint(context, entity, joint), .. OfTools(context)],
            MapWheelKind.Objects or MapWheelKind.Nothing => OfTools(context),
            MapWheelKind.Tool when MachineVerbs.IsTool(wheel.Tool!) => OfTools(context),
            MapWheelKind.Playing => OfRun(context),
            _ => []
        };
    }

    /// <summary>The slice that the tools are behind.</summary>
    internal static WheelSlice Parent(ILocalizationManager? texts)
    {
        return new WheelSlice(Tools, MachineVerbs.GroupOf(texts).Title, Key.J, null) { Place = WheelPlace.Left, Action = "map.tools.machine" };
    }

    private List<WheelSlice> OfTools(IMapContext context)
    {
        var under = context.OpenedAt is { } at && AxisFinder.Under(context, at) is [var hit, ..] ? hit.Id : StableId.None;
        var id = !under.IsNone ? under : context.Session.Selection.Objects is [var selected] ? selected : StableId.None;
        var problems = ProblemsOf(context, id);
        List<WheelSlice> slices =
        [
            Parent(texts),
            .. Places.Select((one, index) => new WheelSlice(one.Verb.IdOf(), texts.TitleOf(one.Verb), one.Letter, () => Run(context, one.Verb, id, under.IsNone ? null : context.OpenedAt))
            {
                Behind = Tools, IsUsual = one.Verb == MachineVerb.Motor, Problem = problems[index], OtherWords = texts.WordsFor(one.Verb), Action = $"map.tool.{one.Verb.IdOf()}"
            })
        ];
        if (runner != null)
        {
            slices.Add(new WheelSlice("run", context.Document.Motion.State == MotionState.Playing ? texts.Text("wheel.pause", "Pause") : texts.Text("wheel.run", "Run"), Key.R,
                () => Press(context, context.Document.Motion.State == MotionState.Playing ? "pause" : "play")) { Behind = Tools, OtherWords = texts.Text("wheel.run.words", "play start simulate") });
        }

        return slices;
    }

    // ---------------------------------------------------------------------------------------------------------
    // While it runs
    // ---------------------------------------------------------------------------------------------------------

    private IReadOnlyList<WheelSlice> OfRun(IMapContext context)
    {
        if (runner == null)
        {
            return [];
        }

        var isPlaying = context.Document.Motion.State == MotionState.Playing;
        var keeps = MachineOverlay.CanKeep(context.Document, scripts) || context.Document.Registry.View<Loose>().GetEnumerator().MoveNext();
        return
        [
            new WheelSlice(isPlaying ? "pause" : "play", isPlaying ? texts.Text("wheel.pause", "Pause") : texts.Text("wheel.go_on", "Go on"), Key.P, () => Press(context, isPlaying ? "pause" : "play")) { Place = WheelPlace.Up },
            new WheelSlice("keep", texts.Text("wheel.keep", "Keep"), Key.K, () => Press(context, "keep"))
            {
                Place = WheelPlace.DownRight, Problem = keeps ? null : texts.Text("wheel.keep.nothing", "Nothing is left behind here that the level could keep.")
            },
            new WheelSlice("stop", texts.Text("wheel.stop", "Stop"), Key.S, () => Press(context, "stop")) { Place = WheelPlace.Down },
            new WheelSlice("start_over", texts.Text("wheel.start_over", "Start over"), Key.R, () =>
            {
                Press(context, "stop");
                Press(context, "play");
            }) { Place = WheelPlace.Left }
        ];
    }

    private void Press(IMapContext context, string what)
    {
        MachineOverlay.Run(runner, scripts, context.Document, json => context.ExecuteJson(json), what, message => context.Say(message, true));
    }

    // ---------------------------------------------------------------------------------------------------------
    // A selected joint
    // ---------------------------------------------------------------------------------------------------------

    private static (Entity Entity, Joint Joint)? JointOf(IMapContext context)
    {
        return context.Session.Selection is { Editing: null, Objects: [var id] } && context.Document.Registry.TryGetEntity(id, out var entity) && context.Document.Registry.TryGet<Joint>(entity, out var joint)
            ? (entity, joint) : null;
    }

    private IEnumerable<WheelSlice> OfJoint(IMapContext context, Entity entity, Joint joint)
    {
        var (registry, id) = (context.Document.Registry, context.Document.IdOf(entity));
        var name = id.ToString();
        var (isHinge, isDriven) = (joint.Kind == JointKind.Hinge, joint.Kind is JointKind.Hinge or JointKind.Slider);
        if (registry.TryGet<Motor>(entity, out var motor))
        {
            foreach (var slice in OfMotor(context, name, motor, registry.TryGet<MotorPlace>(entity, out var goal) ? goal.To : null, isHinge))
            {
                yield return slice;
            }
        }
        else if (isDriven)
        {
            yield return new WheelSlice("motor", texts.TitleOf(MachineVerb.Motor), Key.M, () => Do(context, new { op = "set_motor", joint = name, speed = JointMaker.SpeedOf(joint.Kind) })) { Place = WheelPlace.Up };
        }

        if (registry.TryGet<JointSpring>(entity, out var spring))
        {
            const string stiffness = "stiffness";
            yield return new WheelSlice(stiffness, texts.Text("wheel.stiffness", "Stiffness"), Key.T, null) { Place = WheelPlace.DownLeft };
            yield return Stiffer("softer", texts.Text("wheel.softer", "Softer"), Key.S, -2);
            yield return Stiffer("stiffer", texts.Text("wheel.stiffer", "Stiffer"), Key.T, 2);

            WheelSlice Stiffer(string which, string title, Key letter, int steps)
            {
                return new WheelSlice(which, title, letter, () => Do(context, new { op = "set_joint", joint = name, stiffness = Math.Clamp(SpringChoice.Next(spring.Stiffness, steps), 0.001f, 1e9f) })) { Behind = stiffness };
            }
        }

        // The card asks for it, as when its line is clicked.
        yield return new WheelSlice("sits_on", texts.Text("wheel.sits_on", "Sits on"), Key.O, () => (context.State.Tool, context.State.BeginWith) = ("select", id)) { Place = WheelPlace.Down };
        yield return new WheelSlice("remove", texts.Text("card.remove", "Remove"), Key.X, () => Do(context, new { op = "delete", objects = new[] { name } })) { Place = WheelPlace.UpLeft, Action = "map.delete" };
    }

    private IEnumerable<WheelSlice> OfMotor(IMapContext context, string joint, Motor motor, float? to, bool isHinge)
    {
        const string speed = "speed", strength = "strength";
        yield return new WheelSlice(speed, texts.Text("card.speed", "Speed"), Key.E, null) { Place = WheelPlace.Up };
        (float Value, Key Letter)[] speeds = isHinge ? [(10, Key.D1), (30, Key.D3), (60, Key.D6), (120, Key.D2), (600, Key.D0)] : [(0.1f, Key.D1), (0.25f, Key.D2), (0.5f, Key.D5), (1, Key.D0), (2, Key.D4)];
        foreach (var slice in WheelChoices.Of(speed, speeds.Select(one => (Number(one.Value), Number(one.Value), one.Letter, one.Value)), value => value == Math.Abs(motor.Speed),
                     value => Do(context, new { op = "set_motor", joint, speed = motor.Speed < 0 ? -value : value })))
        {
            yield return slice;
        }

        yield return new WheelSlice("other_way", texts.Text("card.way", "Other way"), Key.W, () => Do(context, to is { } goal ? new { op = "set_motor", joint, to = -goal } : (object)new { op = "set_motor", joint, speed = -motor.Speed }))
        {
            Place = WheelPlace.UpRight, OtherWords = texts.Text("wheel.other_way.words", "reverse direction")
        };
        yield return new WheelSlice("place", to == null ? texts.Text("wheel.place", "Go to a place") : texts.Text("wheel.endless", "Go on and on"), Key.P,
            () => Do(context, to == null ? new { op = "set_motor", joint, to = isHinge ? JointCard.UsualAngle : JointCard.UsualWay } : (object)new { op = "set_motor", joint, endless = true })) { Place = WheelPlace.Right };
        yield return new WheelSlice(strength, texts.Text("wheel.strength", "Strength"), Key.F, null) { Place = WheelPlace.DownRight, OtherWords = texts.Text("wheel.strength.words", "force torque power") };
        var unit = isHinge ? "N·m" : "N";
        foreach (var slice in WheelChoices.Of(strength, [("10", $"10 {unit}", Key.D1, 10f), ("100", $"100 {unit}", Key.D2, 100f), ("1000", $"1000 {unit}", Key.D3, 1000f), ("none", texts.Text("wheel.no_limit", "No limit"), Key.N, 0f)],
                     value => value == motor.Strongest, value => Do(context, new { op = "set_motor", joint, strongest = value })))
        {
            yield return slice;
        }

        string Number(float value)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{value:0.###}{(isHinge ? "" : " m/s")}");
        }
    }

    private static void Do(IMapContext context, object request)
    {
        context.ExecuteJson(LevelJson.Serialize(request));
    }

    // ---------------------------------------------------------------------------------------------------------
    // The tools
    // ---------------------------------------------------------------------------------------------------------

    private string?[] ProblemsOf(IMapContext context, StableId id)
    {
        var document = context.Document;
        if (document.Motion.State != MotionState.Stopped)
        {
            var problem = texts.Text("hint.stop", "Stop the machine to build on it.");
            return [.. Places.Select(_ => problem)];
        }

        if (_known is { } known && known.Document == document && known.Revision == document.ContentRevision && known.Object == id)
        {
            return known.Problems;
        }

        var problems = new string?[Places.Length];
        if (document.Registry.TryGetEntity(id, out var entity) && !document.Registry.Has<Joint>(entity))
        {
            for (var i = 0; i < Places.Length; i++)
            {
                var verb = Places[i].Verb;
                // What it sits on takes a while to find, and does not matter before it is chosen.
                problems[i] = verb is MachineVerb.Motor or MachineVerb.Hinge or MachineVerb.Slider or MachineVerb.Spring or MachineVerb.Fixed
                    ? _maker.ProblemOf(document, verb, _maker.Find(document, verb, new JointQuestion(entity) { IsOnLevel = true })) : null;
            }
        }

        _known = (document, document.ContentRevision, id, problems);
        return problems;
    }

    private void Run(IMapContext context, MachineVerb verb, StableId id, Vector2? at)
    {
        var (document, state) = (context.Document, context.State);
        state.LastTools[MachineVerbs.GroupOf(texts).Id] = verb.IdOf();
        if (document.Registry.TryGetEntity(id, out var entity))
        {
            // A selected joint stands for its part.
            if (document.Registry.TryGet<Joint>(entity, out var joint) && document.Registry.TryGetEntity(joint.Part, out var part))
            {
                (entity, id) = (part, joint.Part);
            }

            if (verb == MachineVerb.Loose)
            {
                LooseTool.Toggle(context, LooseTool.ThingAt(document, entity), texts.TitleOf(verb));
                return;
            }

            if (verb is not (MachineVerb.Cable or MachineVerb.Gears or MachineVerb.Cam))
            {
                var round = at is { } point && _axes.Find(context, point, false) is { IsRound: true } axis && axis.Object == id ? new RoundEdge(axis.Point, axis.Axis, axis.Radius, false, true) : (RoundEdge?)null;
                if (_maker.Find(document, verb, new JointQuestion(entity) { Round = round }) is { IsSure: true } guess)
                {
                    _maker.Do(context, verb, guess);
                    return;
                }
            }

            state.BeginWith = id;
        }

        state.Tool = verb.IdOf();
    }
}
