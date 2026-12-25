//
// MachineSlices.cs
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
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI.Panels;

namespace Fluint.Machines.Editor;

/// <summary>
///     The tools for machines on a page of the wheel. They are for what is under the mouse, or else for what is selected: it is done at once when it is clear what is
///     meant, and otherwise the tool begins with it. Over nothing they take the tool.
/// </summary>
public sealed class MachineSlices(IJointFinder? finder = null, IMatter? matter = null, IRoundEdges? edges = null, ILocalizationManager? texts = null) : IMapSlices
{
    // Fixed is only among the tools.
    private static readonly (MachineVerb Verb, WheelPlace Place)[] Places =
    [
        (MachineVerb.Motor, WheelPlace.Up), (MachineVerb.Hinge, WheelPlace.UpRight), (MachineVerb.Slider, WheelPlace.Right), (MachineVerb.Spring, WheelPlace.DownRight),
        (MachineVerb.Loose, WheelPlace.Down), (MachineVerb.Cable, WheelPlace.DownLeft), (MachineVerb.Gears, WheelPlace.Left),
        (MachineVerb.Cam, WheelPlace.UpLeft)
    ];

    private readonly JointMaker _maker = new(finder, matter, texts);
    private readonly AxisFinder _axes = new(edges);

    // Asked for on every frame while the wheel is open, and the same until something changes.
    private (LevelDocument Document, long Revision, StableId Object, string?[] Problems)? _known;

    public IReadOnlyList<WheelSlice> Of(IMapContext context)
    {
        if (context.Session.Selection.Editing != null)
        {
            return [];
        }

        var group = MachineVerbs.GroupOf(texts);
        var page = new WheelPage(group.Id, group.Title);
        var under = context.OpenedAt is { } at && AxisFinder.Under(context, at) is [var hit, ..] ? hit.Id : StableId.None;
        var id = !under.IsNone ? under : context.Session.Selection.Objects is [var selected] ? selected : StableId.None;
        var problems = ProblemsOf(context, id);
        return
        [
            .. Places.Select((one, index) => new WheelSlice(one.Verb.IdOf(), one.Place, texts.TitleOf(one.Verb), () => Run(context, one.Verb, id, under.IsNone ? null : context.OpenedAt))
            {
                Page = page, Problem = problems[index]
            })
        ];
    }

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
                problems[i] = verb is MachineVerb.Motor or MachineVerb.Hinge or MachineVerb.Slider or MachineVerb.Spring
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
                LooseTool.Toggle(context, LooseTool.LooseAround(document, entity) ?? PartChoice.Around(document, entity)[^1], texts.TitleOf(verb));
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
