//
// TwoClickTool.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Machines;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using Vector2 = Fluint.Layer.Mathematics.Vector2;

namespace Fluint.Machines.Editor;

/// <summary>Clicks one thing, then the other.</summary>
public abstract class TwoClickTool : MachineTool
{
    private protected TwoClickTool(MachineVerb verb, IMachines? machines, IRoundEdges? edges, ILocalizationManager? texts) : base(verb, machines, edges, texts)
    {
    }

    /// <summary>What was clicked first.</summary>
    private protected FoundAxis? First
    {
        get;
        private set;
    }

    /// <summary>What the mouse is on.</summary>
    private protected FoundAxis? Hover
    {
        get;
        private set;
    }

    private protected virtual string SecondHint(IMapContext context, string first)
    {
        return Texts.Text("hint.second", "{0}: now click the other one   Esc: give up", first);
    }

    /// <summary>Joins them. Null for <paramref name="second" /> is the level. False when it could not be done.</summary>
    private protected abstract bool Join(IMapContext context, FoundAxis first, FoundAxis? second);

    private protected override string HintFor(IMapContext context)
    {
        return First is { } first && context.Document.Registry.TryGetEntity(first.Object, out var entity) ? SecondHint(context, context.Document.NameOf(entity)) : About;
    }

    private protected override bool Forget()
    {
        var had = First != null;
        (First, Hover) = (null, null);
        return had;
    }

    // The card of the joint made before would lie over what is clicked next.
    private void Begin(IMapContext context, FoundAxis? first)
    {
        First = first;
        if (first != null && context.Session.Selection.Objects.Any(id => context.Document.Registry.TryGetEntity(id, out var entity) && context.Document.Registry.Has<Joint>(entity)))
        {
            context.Session.Selection = LevelSelection.Empty;
        }
    }

    private protected override void Point(IMapContext context, Vector2 point, MapHit? hit)
    {
        var document = context.Document;
        if (First is { } first && !document.Registry.TryGetEntity(first.Object, out _))
        {
            First = null; // Somebody has deleted it meanwhile.
        }

        if (!context.State.BeginWith.IsNone)
        {
            var begin = context.State.BeginWith;
            context.State.BeginWith = StableId.None;
            Begin(context, Whole(document, begin));
        }

        Hover = float.IsNaN(point.X) ? null : Look(context, point, hit);
        context.Hovered = Hover?.Object ?? StableId.None;
    }

    /// <summary>What a click at a point would take.</summary>
    private protected virtual FoundAxis? Look(IMapContext context, Vector2 point, MapHit? hit)
    {
        return Axes.Find(context, point, true);
    }

    // Pointed at as a whole: the largest round thing on it, or its middle.
    private protected FoundAxis? Whole(LevelDocument document, StableId id)
    {
        if (!document.Registry.TryGetEntity(id, out var entity))
        {
            return null;
        }

        return Axes.Largest(document, id) ?? (document.BoundsOf(entity)?.Center is { } middle ? new FoundAxis(id, middle, new Double3(0, 1, 0), 0, middle, middle) : null);
    }

    private protected override void Click(IMapContext context, bool withShift)
    {
        if (First is not { } first)
        {
            if (Hover == null)
            {
                context.Say(Texts.Text("nothing", "There is nothing here. {0}", About));
                return;
            }

            Begin(context, Hover);
            return;
        }

        if (Hover?.Object == first.Object)
        {
            context.Say(Texts.Text("same.two", "That is the same one. Click another."), true);
            return;
        }

        if (Join(context, first, Hover))
        {
            Forget();
        }
    }

    private protected bool Run(IMapContext context, params IEnumerable<Dictionary<string, object>> requests)
    {
        if (context.ExecuteJson(LevelJson.Serialize(requests.ToArray()), Title) is not { Ok: true } result)
        {
            return false; // The line at the bottom says why, and the first one stays chosen.
        }

        if (result.Created is [.., var made])
        {
            context.Session.Selection = LevelSelection.Of(made.Id);
        }

        return true;
    }

    private protected override void DrawMarks(IMapContext context, IMapPainter painter)
    {
        if (Hover is { } hover)
        {
            DrawAxis(painter, hover, ThemeColor.Pending);
        }

        if (First is { } first)
        {
            DrawAxis(painter, first, ThemeColor.Accent);
            if (Hover is { } second && second.Object != first.Object)
            {
                var (from, to) = LineOf(context.Document, first, second);
                painter.Line(from.ToVector3(), to.ToVector3(), ThemeColor.Pending, 2);
            }
        }
    }

    private protected virtual (Double3 From, Double3 To) LineOf(LevelDocument document, FoundAxis first, FoundAxis second)
    {
        return (first.Point, second.Point);
    }

    /// <summary>The hinge that an object turns on: its own or that of the nearest group around it.</summary>
    private protected static Pose? HingeOf(LevelDocument document, StableId id)
    {
        return MovedBy(document, id) is { } joint && document.Registry.Get<Joint>(joint).Kind == JointKind.Hinge ? document.PoseOf(joint) : null;
    }

    /// <summary>The joint that moves an object: its own or that of the nearest group around it.</summary>
    internal static Entity? MovedBy(LevelDocument document, StableId id)
    {
        if (!document.Registry.TryGetEntity(id, out var entity))
        {
            return null;
        }

        foreach (var part in PartChoice.Around(document, entity).Select(document.IdOf))
        {
            foreach (var row in document.Registry.View<Joint>())
            {
                if (row.Item1.Part == part && row.Item1.Carries)
                {
                    return row.Entity;
                }
            }
        }

        return null;
    }

    /// <summary>How to make the joint that was found.</summary>
    private protected static Dictionary<string, object> RequestOf(LevelDocument document, JointGuess guess)
    {
        var request = new Dictionary<string, object>
        {
            ["op"] = "create_joint", ["kind"] = guess.Kind.ToString().ToLowerInvariant(), ["part"] = document.IdOf(guess.Part).ToString(), ["at"] = guess.At.ToVector3(), ["axis"] = guess.Axis.ToVector3()
        };
        if (guess.On is { } on)
        {
            request["on"] = document.IdOf(on).ToString();
        }

        return request;
    }

    /// <summary>The axis that a wheel turns about. When it turns on nothing yet, the hinge that it needs is added to the requests. Null when it cannot turn.</summary>
    private protected static (Double3 At, Double3 Axis)? TurnOf(LevelDocument document, IJointFinder? finder, FoundAxis wheel, List<Dictionary<string, object>> requests)
    {
        if (HingeOf(document, wheel.Object) is { } pose)
        {
            return (pose.Position, pose.DirectionToWorld(new Double3(0, 1, 0)).Normalized());
        }

        var question = document.Registry.TryGetEntity(wheel.Object, out var entity)
            ? new JointQuestion(entity) { Kind = JointKind.Hinge, Round = wheel.IsRound ? new RoundEdge(wheel.Point, wheel.Axis, wheel.Radius, false, true) : null } : null;
        if (question == null || finder?.Find(document, question) is not { Joint: null } guess)
        {
            return null;
        }

        requests.Add(RequestOf(document, guess));
        return (guess.At, guess.Axis);
    }
}

/// <summary>Lets two wheels turn each other. What turns on nothing yet gets a hinge.</summary>
public sealed class GearsTool(IMachines? machines = null, IRoundEdges? edges = null, IJointFinder? finder = null, ILocalizationManager? texts = null)
    : TwoClickTool(MachineVerb.Gears, machines, edges, texts)
{
    public const string ToolId = "gears";

    // How many teeth a wheel without any gets for each metre of its radius: enough that the ratio is exact.
    private const double Finest = 1000;

    private protected override string SecondHint(IMapContext context, string first)
    {
        return Texts.Text("hint.gears.second", "{0}: now click the other wheel   Esc: give up", first);
    }

    private protected override bool Join(IMapContext context, FoundAxis first, FoundAxis? second)
    {
        if (second == null)
        {
            context.Say(Texts.Text("needs_two", "Click the other wheel."), true);
            return false;
        }

        var requests = new List<Dictionary<string, object>>();
        if (!Hinge(context, first, requests, out var one) || !Hinge(context, second, requests, out var other))
        {
            return false;
        }

        var gears = new Dictionary<string, object> { ["op"] = "create_joint", ["kind"] = "gears", ["part"] = first.Object.ToString(), ["on"] = second.Object.ToString() };
        var (own, others) = (SizeOf(context.Document, first, one), SizeOf(context.Document, second, other));
        if (own.Teeth == null || others.Teeth == null)
        {
            // Wheels without teeth turn each other as if they had very fine ones.
            var (a, b) = ((int)Math.Round(own.Radius * Finest), (int)Math.Round(others.Radius * Finest));
            if (a < 1 || b < 1)
            {
                context.Say(Texts.Text("not_round", "Both have to be round."), true);
                return false;
            }

            var shared = (int)BigInteger.GreatestCommonDivisor(a, b);
            (gears["teeth"], gears["on_teeth"]) = (a / shared, b / shared);
        }

        return Run(context, [.. requests, gears]);
    }

    private bool Hinge(IMapContext context, FoundAxis wheel, List<Dictionary<string, object>> requests, out (Double3 At, Double3 Axis) axis)
    {
        axis = TurnOf(context.Document, finder, wheel, requests) ?? default;
        if (axis != default)
        {
            return true;
        }

        context.Say(Texts.Text("cannot_turn", "{0} cannot turn.", context.Document.Registry.TryGetEntity(wheel.Object, out var entity) ? context.Document.NameOf(entity) : ""), true);
        return false;
    }

    private (int? Teeth, double Radius) SizeOf(LevelDocument document, FoundAxis wheel, (Double3 At, Double3 Axis) axis)
    {
        if (!document.Registry.TryGetEntity(wheel.Object, out var entity))
        {
            return (null, 0);
        }

        foreach (var piece in document.PiecesOf(entity).Where(piece => !piece.IsPoint && piece.Box == null))
        {
            if (edges?.TeethOf(piece.Solid!, piece.Pose, axis.At, axis.Axis) is { } teeth)
            {
                return (teeth.Count, (teeth.Least + teeth.Most) / 2);
            }
        }

        return (null, Axes.Largest(document, wheel.Object)?.Radius ?? 0);
    }
}

/// <summary>A tight cable from one thing to another. Around a wheel that turns it does not slip, and to everything else it is tied.</summary>
public sealed class CableTool(IMachines? machines = null, IRoundEdges? edges = null, ILocalizationManager? texts = null) : TwoClickTool(MachineVerb.Cable, machines, edges, texts)
{
    public const string ToolId = "cable";

    private protected override string SecondHint(IMapContext context, string first)
    {
        return Texts.Text("hint.cable.second", "{0}: now click the other end   Esc: give up", first);
    }

    private protected override bool Join(IMapContext context, FoundAxis first, FoundAxis? second)
    {
        if (second == null)
        {
            context.Say(Texts.Text("needs_end", "Click the other end."), true);
            return false;
        }

        var (from, to, tied) = CableOf(context.Document, first, second);
        return Run(context, new Dictionary<string, object>
        {
            ["op"] = "create_joint", ["kind"] = "cable", ["part"] = first.Object.ToString(), ["on"] = second.Object.ToString(), ["at"] = from.ToVector3(), ["on_at"] = to.ToVector3(), ["tied"] = tied
        });
    }

    private protected override (Double3 From, Double3 To) LineOf(LevelDocument document, FoundAxis first, FoundAxis second)
    {
        var (from, to, _) = CableOf(document, first, second);
        return (from, to);
    }

    // The straight piece from where the cable is tied, or from the side of the wheel that was clicked.
    private static (Double3 From, Double3 To, string Tied) CableOf(LevelDocument document, FoundAxis first, FoundAxis second)
    {
        var (isWheel, isOther) = (first.IsRound && HingeOf(document, first.Object) != null, second.IsRound && HingeOf(document, second.Object) != null);
        var axis = isWheel ? first.Axis : isOther ? second.Axis : new Double3(0, 0, 1);
        var (from, to) = (first.Point, second.Point);
        if (isWheel && isOther)
        {
            to -= axis * Double3.Dot(to - from, axis);
        }
        else if (isWheel)
        {
            from += axis * Double3.Dot(to - from, axis);
        }
        else if (isOther)
        {
            to += axis * Double3.Dot(from - to, axis);
        }

        var tied = isWheel ? isOther ? "none" : "on" : isOther ? "part" : "both";
        (Double3 From, Double3 To, double Score) best = (from, to, double.PositiveInfinity);
        foreach (var side in (ReadOnlySpan<int>)[1, -1])
        {
            foreach (var otherSide in (ReadOnlySpan<int>)[1, -1])
            {
                var (a, b) = JointMarks.Tangent(from, isWheel ? first.Radius * side : 0, to, isOther ? second.Radius * otherSide : 0, axis);
                // Of the four lines the one that is nearest to where the wheels were clicked.
                var score = (isWheel ? (a - first.Touch).Length : 0) + (isOther ? (b - second.Touch).Length : 0);
                if (score < best.Score)
                {
                    best = (a, b, score);
                }
            }
        }

        return (best.From, best.To, tied);
    }
}

/// <summary>Holds one part to another, so that it goes where the other goes.</summary>
public sealed class FixedTool(IMachines? machines = null, IRoundEdges? edges = null, ILocalizationManager? texts = null) : TwoClickTool(MachineVerb.Fixed, machines, edges, texts)
{
    public const string ToolId = "fixed";

    // Which of the groups around what was clicked is the part.
    private (StableId Object, Entity Part)? _part;

    private protected override string SecondHint(IMapContext context, string first)
    {
        return Texts.Text("hint.fixed.second", "{0}: now click what holds it, or empty space for the level   Scroll: larger or smaller part   Esc: give up",
            First is { } clicked && PartOf(context.Document, clicked) is { } part ? context.Document.NameOf(part) : first);
    }

    public override bool TakesScroll(IMapContext context)
    {
        return First != null;
    }

    private Entity? PartOf(LevelDocument document, FoundAxis clicked)
    {
        return _part is { } chosen && chosen.Object == clicked.Object && document.Registry.IsAlive(chosen.Part) ? chosen.Part
            : document.Registry.TryGetEntity(clicked.Object, out var entity) ? PartChoice.Of(document, entity, null) : null;
    }

    private protected override void Point(IMapContext context, Vector2 point, MapHit? hit)
    {
        base.Point(context, point, hit);
        if (First is { } first && context.Scroll != 0 && PartOf(context.Document, first) is { } part && context.Document.Registry.TryGetEntity(first.Object, out var entity))
        {
            var around = PartChoice.Around(context.Document, entity);
            _part = (first.Object, around[Math.Clamp(around.IndexOf(part) + context.Scroll, 0, around.Count - 1)]);
        }
    }

    private protected override bool Join(IMapContext context, FoundAxis first, FoundAxis? second)
    {
        var document = context.Document;
        if (!document.Registry.TryGetEntity(first.Object, out var clicked))
        {
            return false;
        }

        Entity? on = second != null && document.Registry.TryGetEntity(second.Object, out var holder) ? holder : null;
        var part = _part?.Object == first.Object ? _part.Value.Part : PartChoice.Of(document, clicked, on);
        if (on is { } other && PartChoice.Around(document, other).Contains(part))
        {
            context.Say(Texts.Text("same", "{0} cannot sit on itself. Click another thing, or empty space for the level.", document.NameOf(part)), true);
            return false;
        }

        var request = new Dictionary<string, object> { ["op"] = "create_joint", ["kind"] = "fixed", ["part"] = document.IdOf(part).ToString() };
        if (on is { } holds)
        {
            request["on"] = document.IdOf(PartChoice.Of(document, holds, part)).ToString();
        }

        return Run(context, request);
    }

    private protected override void DrawMarks(IMapContext context, IMapPainter painter)
    {
        base.DrawMarks(context, painter);
        if (First is { } first && PartOf(context.Document, first) is { } part)
        {
            foreach (var (from, to) in LinesOf(context.Document, part))
            {
                painter.Line(from.ToVector3(), to.ToVector3(), (CanvasColor)ThemeColor.Pending with { Opacity = 0.55f }, 1);
            }
        }
    }
}
