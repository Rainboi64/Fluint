//
// JointTool.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Fluint.Layer.Ecs;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using Fluint.Layer.Values;

namespace Fluint.Machines.Editor;

/// <summary>What the next joint will be.</summary>
public sealed record JointChoice
{
    [Value("Hinge: turns about an axis. Slider: moves along it. Fixed: is held. Gears: two gears turn in the ratio of their teeth. Cable: a tight cable from one to the other.")]
    public JointKind Kind { get; init; } = JointKind.Hinge;

    [Value("Gives it a motor: turns per minute for a hinge, metres per second for a slider. Nothing for no motor.", Step = 1)]
    public float? Motor { get; init; }
}

/// <summary>
///     Joins two parts: a click on the round edge or the hole of what moves, then one on what it moves on. While time stands still, dragging moves a machine by hand; while
///     it goes on, that is for the <see cref="MachineOverlay" />, which pulls and throws.
/// </summary>
/// <remarks>
///     It only finds out what is meant. The operation <c>create_joint</c> makes the joint, and <see cref="IMachines" /> moves the parts, which
///     never changes the level.
/// </remarks>
public sealed class JointTool(IMachines? machines = null, IRoundEdges? edges = null, ILocalizationManager? texts = null) : IMapTool, IToolSettings
{
    public const string ToolId = "joint";

    private const string Operation = "create_joint";

    // Less movement than this between press and release, in points, is a shaky click and not a drag.
    private const float ClickReach = 4;

    // More lines than this say no more about how a part will move, and each costs time in every view.
    private const int MostLines = 600;

    private readonly AxisFinder _finder = new(edges);
    private FoundAxis? _first, _hover;
    private Entity? _part, _other;
    private List<(Double3 From, Double3 To)> _lines = [];
    private Vector2 _pressed;
    private bool _isDown, _isPulling;
    private double _since, _now;

    // What is pulled by hand: the object, where it is held on it at rest, and a plane that faces the viewer.
    private (Entity Object, Double3 AtRest, Vector3 Plane)? _hand;

    public string Id => ToolId;

    public string Title => texts.Text("tool", "Joint");

    public PanelIcon Icon => JointIcons.Joint;

    public Key Shortcut => Key.J;

    public int Order => 30;

    public string Hint(IMapContext context)
    {
        if (_isPulling)
        {
            return texts.Text("hint.pull", "The machine follows the hand. Stop puts everything back.");
        }

        if (context.Document.Motion.State == MotionState.Playing)
        {
            return texts.Text("hint.playing", "Drag a part to pull it, and let go to throw it. Stop the machine to join parts.");
        }

        if (context.Document.Motion.State != MotionState.Stopped)
        {
            return texts.Text("hint.running", "Drag a part to move it by hand. Stop the machine to join parts.");
        }

        var kind = ChoiceOf(context).Kind;
        if (_part is not { } part)
        {
            return kind switch
            {
                JointKind.Gears => texts.Text("hint.gears", "Click the first gear   Drag: move a machine by hand"),
                JointKind.Cable => texts.Text("hint.cable", "Click the wheel or the thing that the cable begins at   Drag: move a machine by hand"),
                JointKind.Fixed => texts.Text("hint.fixed", "Click the part that is held   Drag: move a machine by hand"),
                _ => texts.Text("hint.first", "Click a round edge or a hole of the part that moves   Drag: move a machine by hand")
            };
        }

        var name = context.Document.NameOf(part);
        var target = _other is { } other ? context.Document.NameOf(other) : texts.Text("level", "the level");
        return kind switch
        {
            JointKind.Gears => texts.Text("hint.gears.second", "{0}: click the other gear   Esc: give up", name),
            JointKind.Cable => texts.Text("hint.cable.second", "{0}: click what the cable goes to   Esc: give up", name),
            _ => texts.Text("hint.second", "{0} on {1}: click what it moves on, or empty space for the level   Scroll: larger or smaller part   Esc: give up", name, target)
        };
    }

    public bool TakesScroll(IMapContext context)
    {
        return _part != null;
    }

    public bool GiveUp(IMapContext context)
    {
        var had = _part != null;
        Forget();
        return had;
    }

    public void Cancel(IMapContext context)
    {
        Forget();
    }

    public void Update(IMapContext context, InputFrame input)
    {
        _now += input.Time; // That is the time since the last frame.
        if (_part is { } part && !context.Document.Registry.IsAlive(part))
        {
            Forget(); // Somebody has deleted it meanwhile.
        }

        if (input.KeyboardAvailable && input.IsKeyJustPressed(Key.Escape))
        {
            if (_part == null && !_isDown)
            {
                context.State.Tool = "select";
            }

            Forget();
            input.ConsumeAll();
            return;
        }

        var isStopped = context.Document.Motion.State == MotionState.Stopped;
        if (!isStopped)
        {
            (_part, _first, _hover, _other) = (null, null, null, null);
        }

        if (!_isDown)
        {
            var isFree = context.HasPointer && input.MouseAvailable;
            _hover = isFree && isStopped ? _finder.Find(context, input.Pointer, true) : null;
            context.Hovered = _hover?.Object ?? StableId.None;
            _other = _hover != null && context.Document.Registry.TryGetEntity(_hover.Object, out var over) ? PartChoice.Of(context.Document, over, _part) : null;
            Scroll(context);
            if (isFree && input.IsMouseButtonJustPressed(MouseButton.Left))
            {
                (_isDown, _pressed) = (true, input.Pointer);
                _hand = Grab(context, input.Pointer);
                input.ConsumeMouse();
            }

            return;
        }

        if (!_isPulling && _hand != null && Vector2.Distance(_pressed, input.Pointer) >= ClickReach)
        {
            _isPulling = true;
            (_part, _first) = (null, null);
        }

        if (_isPulling)
        {
            Pull(context, input.Pointer);
        }

        if (!input.Raw.IsMouseButtonHeld(MouseButton.Left))
        {
            var isClick = !_isPulling && Vector2.Distance(_pressed, input.Pointer) < ClickReach;
            (_isDown, _isPulling, _hand) = (false, false, null);
            if (isClick && context.Document.Motion.State == MotionState.Stopped)
            {
                Click(context);
            }
        }

        input.ConsumeMouse();
    }

    // ---------------------------------------------------------------------------------------------------------
    // Joining
    // ---------------------------------------------------------------------------------------------------------

    private void Click(IMapContext context)
    {
        if (_part is not { } part || _first is not { } first)
        {
            if (_hover is not { } hover || _other is not { } chosen)
            {
                context.Say(texts.Text("nothing", "There is nothing to join."));
                return;
            }

            Choose(context.Document, chosen);
            (_first, _since) = (hover, _now);
            return;
        }

        var kind = ChoiceOf(context).Kind;
        var isPair = kind is JointKind.Gears or JointKind.Cable;
        if (_hover != null && (isPair ? _hover.Object == first.Object : _other is { } other && PartChoice.Around(context.Document, other).Contains(part)))
        {
            context.Say(texts.Text("same", "{0} cannot be joined with itself. Click another part, or empty space for the level.", context.Document.NameOf(part)), true);
            return;
        }

        if (_hover == null && isPair)
        {
            context.Say(texts.Text("needs_two", "Click the second part."), true);
            return;
        }

        var before = Apart(first, _hover);
        if (context.ExecuteJson(RequestOf(context, kind, part, first)) is not { Ok: true } result)
        {
            return; // The line at the bottom says why, and the first part stays chosen.
        }

        Forget();
        if (result.Created.Count > 0)
        {
            context.Session.Selection = LevelSelection.Of(result.Created[0].Id);
        }

        if (before is { } gap && kind == JointKind.Hinge)
        {
            context.Say(texts.Text("apart", "The two round edges are {0} mm apart. The joint is on the axis of the first one.", Math.Round(gap * 1000, 1)), true);
        }
    }

    private string RequestOf(IMapContext context, JointKind kind, Entity part, FoundAxis first)
    {
        var document = context.Document;
        var request = new Dictionary<string, object> { ["op"] = Operation, ["kind"] = kind.ToString().ToLowerInvariant() };
        if (kind is JointKind.Gears or JointKind.Cable)
        {
            // Gears and wheels are blocks in a part. The operation finds the hinges that they turn on.
            (request["part"], request["on"]) = (first.Object.ToString(), _hover!.Object.ToString());
            if (kind == JointKind.Cable)
            {
                var (from, to, tied) = CableOf(first, _hover);
                (request["at"], request["on_at"], request["tied"]) = (from.ToVector3(), to.ToVector3(), tied);
            }

            return LevelJson.Serialize(request);
        }

        request["part"] = document.IdOf(part).ToString();
        if (_other is { } other)
        {
            request["on"] = document.IdOf(other).ToString();
        }

        var axis = Forward(first.Axis);
        (request["at"], request["axis"]) = (first.Point.ToVector3(), axis.ToVector3());
        if (ChoiceOf(context).Motor is { } speed && kind != JointKind.Fixed)
        {
            request["speed"] = speed;
        }

        return LevelJson.Serialize(request);
    }

    // The straight piece from where the cable is tied, or from the side of the wheel that was clicked.
    private static (Double3 From, Double3 To, string Tied) CableOf(FoundAxis first, FoundAxis second)
    {
        var axis = first.IsRound ? first.Axis : second.IsRound ? second.Axis : new Double3(0, 0, 1);
        var (from, to) = (first.Point, second.Point);
        if (first.IsRound && second.IsRound)
        {
            to -= axis * Double3.Dot(to - from, axis);
        }
        else if (first.IsRound)
        {
            from += axis * Double3.Dot(to - from, axis);
        }
        else if (second.IsRound)
        {
            to += axis * Double3.Dot(from - to, axis);
        }

        var tied = first.IsRound ? second.IsRound ? "none" : "on" : second.IsRound ? "part" : "both";
        (Double3 From, Double3 To, double Score) best = (from, to, double.PositiveInfinity);
        foreach (var side in (ReadOnlySpan<int>)[1, -1])
        {
            foreach (var otherSide in (ReadOnlySpan<int>)[1, -1])
            {
                var (a, b) = JointMarks.Tangent(from, first.Radius * side, to, second.Radius * otherSide, axis);
                // Of the four lines the one that is nearest to where the wheels were clicked.
                var score = (first.IsRound ? (a - first.Touch).Length : 0) + (second.IsRound ? (b - second.Touch).Length : 0);
                if (score < best.Score)
                {
                    best = (a, b, score);
                }
            }
        }

        return (best.From, best.To, tied);
    }

    private void Scroll(IMapContext context)
    {
        if (context.Scroll == 0 || _part is not { } part || _first == null || !context.Document.Registry.TryGetEntity(_first.Object, out var clicked))
        {
            return;
        }

        var around = PartChoice.Around(context.Document, clicked);
        Choose(context.Document, around[Math.Clamp(around.IndexOf(part) + context.Scroll, 0, around.Count - 1)]);
    }

    private void Choose(LevelDocument document, Entity part)
    {
        _part = part;
        _lines = [];
        foreach (var piece in document.AllMembersOf(part).Prepend(part).SelectMany(entity => document.PiecesOf(entity)).Where(piece => !piece.IsPoint))
        {
            var solid = piece.Solid!;
            foreach (var edge in solid.Topology.Edges)
            {
                _lines.Add((piece.Pose.ToWorld(solid.Position(edge.A)), piece.Pose.ToWorld(solid.Position(edge.B))));
            }
        }

        if (_lines.Count > MostLines)
        {
            // The long ones show the form. The sides of circles are short and many.
            _lines = [.. _lines.OrderByDescending(line => (line.To - line.From).LengthSquared).Take(MostLines)];
        }
    }

    private void Forget()
    {
        (_part, _other, _first, _hover, _hand, _isDown, _isPulling, _lines) = (null, null, null, null, null, false, false, []);
    }

    // All hinges of a machine count the same way when their axes point to where more of the numbers are positive.
    private static Double3 Forward(Double3 axis)
    {
        return axis.X + axis.Y + axis.Z < 0 ? -axis : axis;
    }

    /// <summary>How far two round edges are from having one axis, or null when they have.</summary>
    private static double? Apart(FoundAxis first, FoundAxis? second)
    {
        if (second is not { IsRound: true } || !first.IsRound || Double3.Cross(first.Axis, second.Axis).Length > 1e-2)
        {
            return null;
        }

        var gap = Double3.Cross(second.Point - first.Point, first.Axis).Length;
        return gap > 1e-4 ? gap : null;
    }

    // ---------------------------------------------------------------------------------------------------------
    // By hand
    // ---------------------------------------------------------------------------------------------------------

    private (Entity, Double3, Vector3)? Grab(IMapContext context, Vector2 pointer)
    {
        var hits = context.Pick(pointer);
        if (machines == null || context.Document.Motion.State == MotionState.Playing || hits.Count == 0 || !context.Document.Registry.TryGetEntity(hits[0].Id, out var entity))
        {
            return null;
        }

        var part = context.Document.Motion.PartOf(entity);
        var plane = hits[0].Point;
        return (entity, part?.Motion.Back(plane) ?? plane, plane);
    }

    private void Pull(IMapContext context, Vector2 pointer)
    {
        if (_hand is not { } hand || machines == null)
        {
            return;
        }

        if (context.Document.Motion.State == MotionState.Playing)
        {
            _hand = null; // Somebody else has begun to play it, and this would stop that.
            return;
        }

        var (view, document) = (context.View, context.Document);
        var ray = view.RayAt(pointer);
        var target = ray.At(Vector3.Dot(hand.Plane - ray.Origin, view.Forward) / Vector3.Dot(ray.Direction, view.Forward));
        var held = document.Motion.PartOf(hand.Object) is { } part ? part.Motion.Moved(hand.AtRest) : hand.AtRest;
        try
        {
            var result = machines.Drag(document, hand.Object, held.ToVector3(), target);
            if (result is { Arrived: false, Reason: { } reason })
            {
                context.Say(reason);
            }
        }
        catch (LevelEditException exception)
        {
            context.Say(exception.Message, true);
            _hand = null;
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Drawing
    // ---------------------------------------------------------------------------------------------------------

    public void Draw(IMapContext context, IMapPainter painter)
    {
        if (_isPulling || context.Document.Motion.State != MotionState.Stopped)
        {
            return;
        }

        if (_hover is { } hover)
        {
            DrawAxis(painter, hover, ThemeColor.Pending);
        }

        if (_first is not { } first)
        {
            return;
        }

        DrawAxis(painter, first, ThemeColor.Accent);
        var kind = ChoiceOf(context).Kind;
        if (kind is JointKind.Gears or JointKind.Cable)
        {
            if (_hover is { } second && second.Object != first.Object)
            {
                var (from, to) = kind == JointKind.Cable && CableOf(first, second) is var cable ? (cable.From, cable.To) : (first.Point, second.Point);
                painter.Line(from.ToVector3(), to.ToVector3(), ThemeColor.Pending, 2);
            }

            return;
        }

        // It swings to and fro, so that everybody sees which part it is and which way it will go.
        var swing = Math.Sin((_now - _since) * 2.5);
        var axis = Forward(first.Axis);
        var motion = kind switch
        {
            JointKind.Hinge => RigidMotion.About(first.Point, axis, swing * 0.35),
            JointKind.Slider => RigidMotion.Along(axis * (swing * 24 * painter.View.MetresPerPoint(first.Point.ToVector3()))),
            _ => RigidMotion.None
        };
        CanvasColor color = (CanvasColor)ThemeColor.Pending with { Opacity = 0.55f };
        foreach (var (from, to) in _lines)
        {
            painter.Line(motion.Moved(from).ToVector3(), motion.Moved(to).ToVector3(), color, 1);
        }
    }

    private static void DrawAxis(IMapPainter painter, FoundAxis found, ThemeColor color)
    {
        if (found.IsEdge)
        {
            painter.Line(found.From.ToVector3(), found.To.ToVector3(), color, 3);
            return;
        }

        if (found.IsRound)
        {
            const int sides = 32;
            var (u, v) = PolygonMath.PlaneAxes(found.Axis);
            for (var i = 0; i < sides; i++)
            {
                painter.Line(On(i), On(i + 1), color, 2.5f);
            }

            Vector3 On(int side)
            {
                var (sin, cos) = Math.SinCos(side * Math.Tau / sides);
                return (found.Point + (u * cos + v * sin) * found.Radius).ToVector3();
            }
        }

        var reach = found.Axis * (24 * painter.View.MetresPerPoint(found.Point.ToVector3()));
        painter.Line((found.Point - reach).ToVector3(), (found.Point + reach).ToVector3(), color, 1.5f);
    }

    // ---------------------------------------------------------------------------------------------------------
    // The settings
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>What was chosen is kept with the other choices for building, so that it outlives the module.</summary>
    private static JointChoice ChoiceOf(IMapContext context)
    {
        var values = DescribedValues.Of(typeof(JointChoice));
        var choice = new JointChoice();
        foreach (var (name, json) in context.State.ShapeOptions.GetValueOrDefault(Operation, PropertyMap.Empty))
        {
            if (values.Find(name) != null)
            {
                using var value = JsonDocument.Parse(json);
                values.Set(choice, name, value.RootElement);
            }
        }

        return choice;
    }

    public IReadOnlyList<ToolSetting> SettingsOf(IMapContext context)
    {
        var choice = ChoiceOf(context);
        var values = DescribedValues.Of(typeof(JointChoice));
        return
        [
            .. values.Values.Where(info => info.Name != "motor" || choice.Kind is JointKind.Hinge or JointKind.Slider)
                .Select(info => new ToolSetting(info.Name == "motor" ? info with { Unit = choice.Kind == JointKind.Hinge ? "rpm" : "m/s" } : info, values.Get(choice, info.Name)))
        ];
    }

    public string? Set(IMapContext context, string name, string json)
    {
        using var value = JsonDocument.Parse(json);
        if (DescribedValues.Of(typeof(JointChoice)).Check(name, value.RootElement) is { } problem)
        {
            return problem;
        }

        context.State.ShapeOptions[Operation] = context.State.ShapeOptions.GetValueOrDefault(Operation, PropertyMap.Empty).With(name, json);
        return null;
    }

    public string? ProblemOf(IMapContext context)
    {
        return machines == null ? texts.Text("no_engine", "The module that runs machines is not loaded.") : null;
    }
}
