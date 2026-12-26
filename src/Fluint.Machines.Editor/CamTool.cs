//
// CamTool.cs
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
using Fluint.Layer.UI;

namespace Fluint.Machines.Editor;

/// <summary>Lets a part ride on the outline of another one. What the two need to move, a slider or a hinge, is made too when it is missing.</summary>
/// <remarks>The joint is between the two blocks that were clicked and not their groups, because a shaft can have several cams.</remarks>
public sealed class CamTool(IMachines? machines = null, IRoundEdges? edges = null, IJointFinder? finder = null, IOutlines? outlines = null, ILocalizationManager? texts = null)
    : TwoClickTool(MachineVerb.Cam, machines, edges, texts)
{
    public const string ToolId = "cam";

    // What a click would do, looked up again when the level or one of the two is another.
    private (LevelDocument Document, long Revision, StableId Rider, StableId Cam, Plan Plan)? _known;

    /// <param name="Requests">What is missing, and the cam itself.</param>
    /// <param name="Touch">Where they touch, or would.</param>
    /// <param name="Problem">Why it cannot be done.</param>
    private sealed record Plan(IReadOnlyList<Dictionary<string, object>> Requests, OutlineTouch? Touch, string? Problem = null);

    // The two lie on each other, so what counts is the block under the mouse and not a round edge that is near.
    private protected override FoundAxis? Look(IMapContext context, Vector2 point, MapHit? hit)
    {
        return hit is not { Id: var id } ? null : base.Look(context, point, hit) is { } found && found.Object == id ? found : Whole(context.Document, id);
    }

    private protected override string SecondHint(IMapContext context, string first)
    {
        if (First is not { } rider || Hover is not { } cam || cam.Object == rider.Object || !context.Document.Registry.TryGetEntity(cam.Object, out var entity))
        {
            return Texts.Text("hint.cam.second", "{0}: now click what pushes it   Esc: give up", first);
        }

        var (plan, name) = (PlanOf(context.Document, rider, cam), context.Document.NameOf(entity));
        return plan.Problem ?? (plan.Touch is { Gap: > 0.002 } apart ? Texts.Text("hint.cam.apart", "{0} rides on {1}, now {2} mm away   Click: cam", first, name, Math.Round(apart.Gap * 1000))
            : Texts.Text("hint.cam.on", "{0} rides on {1}   Click: cam", first, name));
    }

    private protected override bool Join(IMapContext context, FoundAxis first, FoundAxis? second)
    {
        if (second == null)
        {
            context.Say(Texts.Text("needs_cam", "Click what pushes it."), true);
            return false;
        }

        var plan = PlanOf(context.Document, first, second);
        if (plan.Problem != null)
        {
            context.Say(plan.Problem, true);
            return false;
        }

        return Run(context, plan.Requests);
    }

    private protected override (Double3 From, Double3 To) LineOf(LevelDocument document, FoundAxis first, FoundAxis second)
    {
        return PlanOf(document, first, second).Touch is { } touch ? (first.Point, touch.Place) : base.LineOf(document, first, second);
    }

    private Plan PlanOf(LevelDocument document, FoundAxis rider, FoundAxis cam)
    {
        if (_known is not { } known || known.Document != document || known.Revision != document.ContentRevision || known.Rider != rider.Object || known.Cam != cam.Object)
        {
            _known = known = (document, document.ContentRevision, rider.Object, cam.Object, Find(document, rider, cam));
        }

        return known.Plan;
    }

    private Plan Find(LevelDocument document, FoundAxis rider, FoundAxis cam)
    {
        if (!document.Registry.TryGetEntity(rider.Object, out var part) || !document.Registry.TryGetEntity(cam.Object, out var on))
        {
            return new Plan([], null, Texts.Text("needs_cam", "Click what pushes it."));
        }

        var requests = new List<Dictionary<string, object>>();
        var request = new Dictionary<string, object> { ["op"] = "create_joint", ["kind"] = "cam", ["part"] = rider.Object.ToString(), ["on"] = cam.Object.ToString() };
        var (moves, turns) = (PartChoice.MovedBy(document, rider.Object), PartChoice.MovedBy(document, cam.Object));
        if (turns is { } slider && document.Registry.Get<Joint>(slider).Kind == JointKind.Slider)
        {
            // A wedge that slides. The plane follows from how both move, and nothing here says how the other one should.
            return moves != null ? new Plan([request], null)
                : new Plan([], null, Texts.Text("cam.slides", "{1} slides. Say first how {0} moves, with Slider or Hinge.", document.NameOf(part), document.NameOf(on)));
        }

        if (TurnOf(document, finder, cam, requests) is not { } turn)
        {
            return new Plan([], null, Texts.Text("cannot_turn", "{0} cannot turn.", document.NameOf(on)));
        }

        var touch = Touch(document, part, on, turn.Axis);
        if (touch == null && outlines != null)
        {
            return new Plan([], null, Texts.Text("cam.beside", "{0} and {1} are beside each other and can never touch.", document.NameOf(part), document.NameOf(on)));
        }

        if (moves == null)
        {
            if (Way(document, part, on, turn.Axis, touch) is not { } way)
            {
                return new Plan([], touch, Texts.Text("cam.way", "Say first how {0} moves, with Slider or Hinge.", document.NameOf(part)));
            }

            requests.Add(RequestOf(document, way));
        }

        return new Plan([.. requests, request], touch);
    }

    // In the middle of where both are along the axis.
    private OutlineTouch? Touch(LevelDocument document, Entity part, Entity on, Double3 axis)
    {
        if (outlines == null || document.BoundsOf(part) is not { } own || document.BoundsOf(on) is not { } other)
        {
            return null;
        }

        var (first, second) = (own.Corners().Select(Along).ToList(), other.Corners().Select(Along).ToList());
        var (low, high) = (Math.Max(first.Min(), second.Min()), Math.Min(first.Max(), second.Max()));
        return low < high ? outlines.Between(document, part, on, axis * ((low + high) / 2), axis) : null;

        double Along(Vector3 corner)
        {
            return Double3.Dot(corner, axis);
        }
    }

    // A bar that is held at one end rocks. Everything else goes to and fro in the direction in which it is pushed.
    private JointGuess? Way(LevelDocument document, Entity part, Entity on, Double3 axis, OutlineTouch? touch)
    {
        if (finder == null || touch is not { } where)
        {
            return null;
        }

        var free = finder.Find(document, new JointQuestion(part) { Except = on });
        if (free is { Kind: JointKind.Hinge, IsSure: true, Joint: null } && Double3.Cross(free.Axis, axis).Length < 1e-3)
        {
            var arm = where.Place - free.At;
            arm -= axis * Double3.Dot(arm, axis);
            if (Double3.Cross(arm, where.Push).Length > arm.Length * 0.5 && arm.Length > 1e-3)
            {
                return free;
            }
        }

        var straight = new[] { new Double3(1, 0, 0), new Double3(0, 1, 0), new Double3(0, 0, 1) }.MaxBy(one => Math.Abs(Double3.Dot(one, where.Push)));
        var question = new JointQuestion(part) { Kind = JointKind.Slider, Except = on, Axis = Math.Abs(Double3.Dot(straight, where.Push)) > 0.8 ? straight : where.Push };
        return finder.Find(document, question) is { Joint: null } found ? found : null;
    }
}
