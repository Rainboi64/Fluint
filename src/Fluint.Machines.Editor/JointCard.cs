//
// JointCard.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Machines.Editor;

/// <summary>
///     A small card beside a part whose joint is selected: what it is on, how fast, how stiff, the other way, and away with it. The panel "Details" has all the
///     rest at the same time.
/// </summary>
/// <remarks>It shows what the level says, so it is there after any way to select a joint, and in the next version of this module too. Agents use the operations.</remarks>
public sealed class JointCard(IOutlines? outlines = null, IMatter? matter = null, ILocalizationManager? texts = null) : IMapOverlay
{
    private readonly JointMaker _maker = new(null, matter, texts);

    // Where a motor goes that has just been told to go to a place, and how much one step of the wheel changes that: degrees and metres.
    internal const float UsualAngle = 30, UsualWay = 0.3f;
    private const float AngleStep = 5, WayStep = 0.05f;

    private const float Width = 172, Row = 22, Padding = 9, Gap = 22;

    // Who takes another tool goes on with something else, and the card would lie over it. With the tool Select it is back.
    private StableId _putAway;
    private string? _tool;

    // While somebody says what the part sits on, for this joint.
    private StableId _asksFor;

    // What is pressed, so that it only counts when it is let go there too.
    private string? _pressed;

    // One movement of the fingers over a number is one undo step.
    private LevelUndoStep? _step;
    private string? _stepOf;

    private enum LineKind
    {
        Title,
        On,
        Number,
        Buttons,
        Note
    }

    private sealed record Line(LineKind Kind, string Id, string Text, string Value = "");

    private sealed record Card(StableId Id, Entity Joint, JointKind Kind, Vector2 From, IReadOnlyList<Line> Lines)
    {
        public Vector2 Size => new(Width, Lines.Count * Row + Padding * 2 - 4);
    }

    // ---------------------------------------------------------------------------------------------------------
    // What is on it
    // ---------------------------------------------------------------------------------------------------------

    private Card? CardIn(IMapContext context, MapView view)
    {
        var document = context.Document;
        if (view.Id != context.State.ActiveView || context.IsFinished(view.Id) || context.Session.Selection.Editing != null || context.Session.Selection.Objects is not [var id] || id == _putAway
            || !document.Registry.TryGetEntity(id, out var entity) || !document.Registry.TryGet<Joint>(entity, out var joint) || !document.Registry.TryGetEntity(joint.Part, out var part))
        {
            return null;
        }

        var (isDriven, hasMotor, hasSpring) = (joint.Kind is JointKind.Hinge or JointKind.Slider, document.Registry.Has<Motor>(entity), document.Registry.Has<JointSpring>(entity));
        // What rides on a cam is brought back by the spring of its own slider or hinge.
        var way = joint.Kind == JointKind.Cam ? TwoClickTool.MovedBy(document, joint.Part) : null;
        // By the name of the tool that somebody has clicked with.
        var what = WhatIs(document, entity, joint, texts);
        var lines = new List<Line> { new(LineKind.Title, "title", document.NameOf(part), what) };
        var on = _asksFor == id ? texts.Text("card.asks", "Click what it sits on") : texts.Text("card.on", "on {0}", document.Registry.TryGetEntity(joint.On, out var other) ? document.NameOf(other) : texts.Text("level", "the level"));
        lines.Add(new Line(LineKind.On, "on", on));
        if (document.Registry.TryGet<Motor>(entity, out var motor))
        {
            lines.Add(new Line(LineKind.Number, "speed", texts.Text("card.speed", "Speed"), Number(Math.Abs(motor.Speed), joint.Kind == JointKind.Hinge ? "rpm" : "m/s")));
            // Either it goes on and on, or to one place and stays.
            lines.Add(new Line(LineKind.Number, "place", texts.Text("card.place", "Goes"), document.Registry.TryGet<MotorPlace>(entity, out var goal)
                ? texts.Text("card.to", "to {0}", joint.Kind == JointKind.Hinge ? string.Create(CultureInfo.InvariantCulture, $"{goal.To:0.###}°") : Number(goal.To, "m")) : texts.Text("card.endless", "on and on")));
        }

        var kind = way is { } carrier ? document.Registry.Get<Joint>(carrier).Kind : joint.Kind;
        if (document.Registry.TryGet<JointSpring>(way ?? entity, out var spring))
        {
            lines.Add(new Line(LineKind.Number, "stiffness", texts.Text("card.stiff", "How stiff"), Number(spring.Stiffness, kind == JointKind.Hinge ? "N·m/°" : "N/m")));
        }

        if (isDriven && !hasMotor && !hasSpring)
        {
            lines.Add(new Line(LineKind.Note, "free", joint.Kind == JointKind.Hinge ? texts.Text("card.turns", "Turns freely") : texts.Text("card.slides", "Slides freely")));
        }

        var hasKeys = document.Registry.TryGet<JointKeys>(entity, out var keys);
        if (hasMotor || hasKeys)
        {
            lines.Add(new Line(LineKind.Number, "keys", texts.Text("card.keys", "Keys"), hasKeys ? UsualKeys.NamesOf(keys) : texts.Text("card.keys.none", "none")));
        }

        lines.Add(new Line(LineKind.Buttons, "buttons", motor.Speed != 0 || hasKeys ? texts.Text("card.way", "Other way") : way != null && spring == default ? texts.Text("card.spring", "Add a spring") : "", texts.Text("card.remove", "Remove")));
        return new Card(id, entity, joint.Kind, PlaceOf(document, view, entity, part, lines.Count), lines);
    }

    /// <summary>What a joint is called: by its motor or its spring, and otherwise by its kind.</summary>
    internal static string WhatIs(LevelDocument document, Entity entity, Joint joint, ILocalizationManager? texts)
    {
        return document.Registry.Has<Motor>(entity) ? texts.TitleOf(MachineVerb.Motor) : document.Registry.Has<JointSpring>(entity) ? texts.TitleOf(MachineVerb.Spring) : texts.NameOf(joint.Kind);
    }

    // At the right of the part, or at its left when there is no space, and always inside of the view.
    private static Vector2 PlaceOf(LevelDocument document, MapView view, Entity joint, Entity part, int lines)
    {
        var size = new Vector2(Width, lines * Row + Padding * 2 - 4);
        var (least, most) = (new Vector2(float.PositiveInfinity, float.PositiveInfinity), new Vector2(float.NegativeInfinity, float.NegativeInfinity));
        foreach (var corner in document.BoundsOf(part)?.Corners() ?? [document.PoseOf(joint).Position])
        {
            if (view.TryToScreen(corner, out var at))
            {
                (least, most) = (Vector2.Min(least, at), Vector2.Max(most, at));
            }
        }

        if (least.X > most.X)
        {
            (least, most) = (view.Size / 2, view.Size / 2); // It is behind the viewer.
        }

        var x = most.X + Gap + size.X <= view.Size.X ? most.X + Gap : least.X - Gap - size.X;
        var y = (least.Y + most.Y - size.Y) / 2;
        // Not over the buttons at the top.
        return new Vector2(MathF.Round(Math.Clamp(x, 8, Math.Max(8, view.Size.X - size.X - 8))), MathF.Round(Math.Clamp(y, 44, Math.Max(44, view.Size.Y - size.Y - 8))));
    }

    private static string Number(float value, string unit)
    {
        return string.Create(CultureInfo.InvariantCulture, $"{value:0.###} {unit}");
    }

    // The line or the button at a point, by its name. "" is the card itself.
    private static string? At(Card card, Vector2 point)
    {
        var inside = point - card.From;
        if (inside.X < 0 || inside.Y < 0 || inside.X > card.Size.X || inside.Y > card.Size.Y)
        {
            return null;
        }

        var row = (int)Math.Floor((inside.Y - Padding + 2) / Row);
        return row < 0 || row >= card.Lines.Count ? "" : card.Lines[row] switch
        {
            { Kind: LineKind.Buttons } line => inside.X < Width / 2 ? line.Text.Length > 0 ? "way" : "" : "remove",
            { Kind: LineKind.On or LineKind.Number } line => line.Id,
            _ => ""
        };
    }

    // ---------------------------------------------------------------------------------------------------------
    // The mouse
    // ---------------------------------------------------------------------------------------------------------

    public void Update(IMapContext context)
    {
        var tool = context.State.Tool;
        if (_tool != null && tool != _tool)
        {
            _putAway = context.Session.Selection.Objects is [var shown] && MachineVerbs.IsTool(tool) ? shown : StableId.None;
        }
        else if (context.Session.Selection.Objects is not [var still] || still != _putAway)
        {
            _putAway = StableId.None;
        }

        _tool = tool;
        // The wheel asks for the same as a click on the line.
        if (tool == "select" && context.State.BeginWith is { IsNone: false } begin)
        {
            (_asksFor, context.State.BeginWith) = (begin, StableId.None);
        }

        if (!_asksFor.IsNone && (context.Session.Selection.Objects is not [var id] || id != _asksFor))
        {
            _asksFor = StableId.None;
        }
    }

    public bool TakesClick(IMapContext context, Vector2 point)
    {
        return CardIn(context, context.View) is { } card && (At(card, point) != null || _asksFor == card.Id);
    }

    public void Click(IMapContext context, Vector2 point)
    {
        _pressed = CardIn(context, context.View) is { } card ? At(card, point) ?? "level" : null;
    }

    public void Release(IMapContext context, Vector2 point)
    {
        var pressed = _pressed;
        _pressed = null;
        if (pressed == null || CardIn(context, context.View) is not { } card || (At(card, point) ?? "level") != pressed)
        {
            return;
        }

        var joint = card.Id.ToString();
        switch (pressed)
        {
            case "level":
                SitOn(context, card, point);
                break;
            case "on":
                _asksFor = _asksFor == card.Id ? StableId.None : card.Id;
                break;
            case "way" when card.Kind == JointKind.Cam:
                PressOn(context, card);
                break;
            case "place" when context.Document.Registry.Has<Motor>(card.Joint):
                context.ExecuteJson(LevelJson.Serialize(context.Document.Registry.Has<MotorPlace>(card.Joint) ? new { op = "set_motor", joint, endless = true }
                    : (object)new { op = "set_motor", joint, to = card.Kind == JointKind.Slider ? UsualWay : UsualAngle }));
                break;
            case "keys" when !context.Document.Registry.Has<JointKeys>(card.Joint):
                context.ExecuteJson(UsualKeys.Give(context.Document, card.Joint), texts.Text("card.keys", "Keys"));
                break;
            case "way" when context.Document.Registry.TryGet<JointKeys>(card.Joint, out var keys):
                var requests = UsualKeys.Turned(joint, keys).ToList();
                if (context.Document.Registry.TryGet<Motor>(card.Joint, out var own) && own.Speed != 0)
                {
                    requests.Insert(0, context.Document.Registry.TryGet<MotorPlace>(card.Joint, out var to) ? new { op = "set_motor", joint, to = -to.To } : (object)new { op = "set_motor", joint, speed = -own.Speed });
                }

                context.ExecuteJson(LevelJson.Serialize(requests), texts.Text("card.way", "Other way"));
                break;
            case "way" when context.Document.Registry.TryGet<MotorPlace>(card.Joint, out var goal):
                context.ExecuteJson(LevelJson.Serialize(new { op = "set_motor", joint, to = -goal.To }));
                break;
            case "way" when context.Document.Registry.TryGet<Motor>(card.Joint, out var motor):
                context.ExecuteJson(LevelJson.Serialize(new { op = "set_motor", joint, speed = -motor.Speed }));
                break;
            case "remove":
                context.ExecuteJson(LevelJson.Serialize(new { op = "delete", objects = new[] { joint } }));
                break;
        }
    }

    // The joint whose spring the card shows.
    private static Entity SpringOf(LevelDocument document, Card card)
    {
        return card.Kind == JointKind.Cam && TwoClickTool.MovedBy(document, document.Registry.Get<Joint>(card.Joint).Part) is { } way ? way : card.Joint;
    }

    // A spring that holds the part on its cam.
    private void PressOn(IMapContext context, Card card)
    {
        var document = context.Document;
        var way = SpringOf(document, card);
        var (joint, cam) = (document.Registry.Get<Joint>(way), document.Registry.Get<Joint>(card.Joint));
        if (way == card.Joint || !document.Registry.TryGetEntity(joint.Part, out var part) || !document.Registry.TryGetEntity(cam.Part, out var rider) || !document.Registry.TryGetEntity(cam.On, out var on))
        {
            return;
        }

        var (place, plane) = (document.PoseOf(way), document.PoseOf(card.Joint));
        var (at, axis) = ((Double3)place.Position, place.DirectionToWorld(new Double3(0, 1, 0)).Normalized());
        var push = outlines?.Between(document, rider, on, plane.Position, plane.DirectionToWorld(new Double3(0, 1, 0)).Normalized())?.Push ?? new Double3(0, 1, 0);
        var away = joint.Kind == JointKind.Slider ? Double3.Dot(push, axis) : Double3.Dot(Double3.Cross((Double3)plane.Position - at, push), axis);
        // It is relaxed a little farther in than the part can go, so that it always presses.
        var relaxed = (away < 0 ? 1 : -1) * (joint.Kind == JointKind.Slider ? 0.1f : 20f);
        var stiffness = _maker.StiffnessOf(document, new JointGuess(part, joint.Kind, at, axis, null));
        context.ExecuteJson(LevelJson.Serialize(new { op = "set_joint", joint = document.IdOf(way).ToString(), stiffness, relaxed }), texts.TitleOf(MachineVerb.Spring));
    }

    private void SitOn(IMapContext context, Card card, Vector2 point)
    {
        var document = context.Document;
        var part = document.Registry.Get<Joint>(card.Joint).Part;
        var on = "";
        if (AxisFinder.Under(context, point) is [var hit, ..] && document.Registry.TryGetEntity(hit.Id, out var under) && document.Registry.TryGetEntity(part, out var own))
        {
            if (PartChoice.Around(document, under).Contains(own))
            {
                context.Say(texts.Text("same", "{0} cannot sit on itself. Click another thing, or empty space for the level.", document.NameOf(own)), true);
                return;
            }

            on = document.IdOf(PartChoice.Of(document, under, own)).ToString();
        }

        if (context.ExecuteJson(LevelJson.Serialize(new { op = "set_joint", joint = card.Id.ToString(), on })) is { Ok: true })
        {
            _asksFor = StableId.None;
        }
    }

    public bool TakesScroll(IMapContext context, Vector2 point)
    {
        return CardIn(context, context.View) is { } card && At(card, point) != null;
    }

    public void Scroll(IMapContext context, Vector2 point, int steps)
    {
        if (CardIn(context, context.View) is not { } card || At(card, point) is not ("speed" or "place" or "stiffness") || At(card, point) is not { } what)
        {
            return;
        }

        var spring = SpringOf(context.Document, card);
        var joint = (what is "speed" or "place" ? card.Id : context.Document.IdOf(spring)).ToString();
        object request;
        if (what == "speed" && context.Document.Registry.TryGet<Motor>(card.Joint, out var motor))
        {
            request = new { op = "set_motor", joint, speed = Faster(motor.Speed, steps, card.Kind) };
        }
        else if (what == "place")
        {
            if (!context.Document.Registry.TryGet<MotorPlace>(card.Joint, out var goal))
            {
                return;
            }

            var step = card.Kind == JointKind.Slider ? WayStep : AngleStep;
            // On a round number.
            request = new { op = "set_motor", joint, to = (float)Math.Round((Math.Round(goal.To / step) + steps) * step, 4) };
        }
        else if (context.Document.Registry.TryGet<JointSpring>(spring, out var now))
        {
            request = new { op = "set_joint", joint, stiffness = Math.Clamp(JointMaker.Next(now.Stiffness, steps), 0.001f, 1e9f) };
        }
        else
        {
            return;
        }

        Change(context, $"{what}.{joint}", LevelJson.Serialize(request));
    }

    /// <summary>The next round number, in the same direction. Never 0: a motor that stands still is hard to find again.</summary>
    internal static float Faster(float speed, int steps, JointKind kind)
    {
        var (size, sign) = (Math.Round(Math.Abs(speed), 4), speed < 0 ? -1 : 1);
        for (var i = 0; i < Math.Abs(steps); i++)
        {
            // Fine where it is slow, coarse where it is fast, and always on a round number.
            var least = kind == JointKind.Slider ? 0.05 : 1;
            var about = steps > 0 ? size : size - least / 2;
            var step = Math.Max(least, Math.Pow(10, Math.Floor(Math.Log10(Math.Max(about, least)))) / 2);
            size = Math.Max(least, steps > 0 ? (Math.Floor(size / step + 1e-6) + 1) * step : (Math.Ceiling(size / step - 1e-6) - 1) * step);
        }

        return (float)(Math.Round(size, 4) * sign);
    }

    private void Change(IMapContext context, string what, string request)
    {
        var steps = context.Session.History.Undo;
        var isMore = _stepOf == what && _step != null && ReferenceEquals(steps.LastOrDefault(), _step);
        if (!isMore)
        {
            context.ExecuteJson(request);
        }
        else if (context.Editor.Amend(context.Session, request) is { Ok: false, Error: { } error })
        {
            context.Say(error.Message, true);
        }

        (_step, _stepOf) = (steps.LastOrDefault(), what);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Drawing
    // ---------------------------------------------------------------------------------------------------------

    public void Draw(IMapContext context, IMapPainter painter)
    {
        if (CardIn(context, painter.View) is not { } card)
        {
            return;
        }

        DrawWay(context.Document, painter, card);
        var hot = painter.Pointer is { } pointer ? At(card, pointer) : null;
        painter.Fill(card.From, card.From + card.Size, ThemeColor.Raised, 0.95f, 4);
        for (var i = 0; i < card.Lines.Count; i++)
        {
            var line = card.Lines[i];
            var at = card.From + new Vector2(Padding, Padding - 2 + i * Row);
            var (left, right) = (new Vector2(card.From.X + 4, at.Y), new Vector2(card.From.X + Width - 4, at.Y + Row - 2));
            var text = at + new Vector2(0, 3);
            switch (line.Kind)
            {
                case LineKind.Title:
                    painter.Text(text, Fit(painter, line.Text, Width - Padding * 2 - 50), ThemeColor.Text);
                    Right(line.Value, ThemeColor.Muted);
                    break;
                case LineKind.On:
                    if (hot == "on" || _asksFor == card.Id)
                    {
                        painter.Fill(left, right, ThemeColor.Hover, 1, 3);
                    }

                    painter.Text(text, Fit(painter, line.Text, Width - Padding * 2), _asksFor == card.Id ? ThemeColor.Accent : hot == "on" ? ThemeColor.Text : ThemeColor.Muted);
                    break;
                case LineKind.Number:
                    if (hot == line.Id)
                    {
                        painter.Fill(left, right, ThemeColor.Hover, 1, 3);
                    }

                    painter.Text(text, line.Text, ThemeColor.Muted);
                    Right(line.Value, ThemeColor.Text);
                    break;
                case LineKind.Buttons:
                    var middle = card.From.X + Width / 2;
                    if (hot is "way" or "remove")
                    {
                        painter.Fill(new Vector2(hot == "way" ? left.X : middle, left.Y), new Vector2(hot == "way" ? middle : right.X, right.Y), ThemeColor.Hover, 1, 3);
                    }

                    painter.Text(text, line.Text, ThemeColor.Text);
                    Right(line.Value, ThemeColor.Text);
                    break;
                default:
                    painter.Text(text, line.Text, ThemeColor.Muted);
                    break;
            }

            void Right(string words, ThemeColor color)
            {
                painter.Text(new Vector2(card.From.X + Width - Padding - painter.WidthOf(words), text.Y), words, color);
            }
        }

        if (hot == "place")
        {
            painter.Label(card.From + new Vector2(Width / 2, card.Size.Y + 12), context.Document.Registry.Has<MotorPlace>(card.Joint)
                ? texts.Text("card.place.scroll", "Scroll to change, click to go on and on") : texts.Text("card.place.hint", "Click to go to one place and stay"), ThemeColor.Text);
        }
        else if (hot == "keys")
        {
            painter.Label(card.From + new Vector2(Width / 2, card.Size.Y + 12), context.Document.Registry.Has<JointKeys>(card.Joint)
                ? texts.Text("card.keys.set", "What each key does is in the Details") : texts.Text("card.keys.hint", "Click to move it with keys while the level plays"), ThemeColor.Text);
        }
        else if (hot is "speed" or "stiffness")
        {
            painter.Label(card.From + new Vector2(Width / 2, card.Size.Y + 12), texts.Text("card.scroll", "Scroll to change"), ThemeColor.Text);
        }
        else if (hot == "on" && _asksFor.IsNone)
        {
            painter.Label(card.From + new Vector2(Width / 2, card.Size.Y + 12), texts.Text("card.on.hint", "Click to choose what it sits on"), ThemeColor.Text);
        }
    }

    // The way it will go at Play. While it runs everybody sees it.
    private static void DrawWay(LevelDocument document, IMapPainter painter, Card card)
    {
        if (document.Motion.State != MotionState.Stopped || !document.Registry.TryGet<Motor>(card.Joint, out var motor) || motor.Speed == 0
            || (document.Registry.TryGet<MotorPlace>(card.Joint, out var goal) && goal.To == 0)
            || !document.Registry.TryGetEntity(document.Registry.Get<Joint>(card.Joint).Part, out var part))
        {
            return;
        }

        var pose = document.PoseOf(card.Joint);
        var (at, axis) = ((Double3)pose.Position, pose.DirectionToWorld(new Double3(0, 1, 0)).Normalized() * Math.Sign(document.Registry.Has<MotorPlace>(card.Joint) ? goal.To : motor.Speed));
        var reach = document.BoundsOf(part)?.Corners().Max(corner => MotionArrow.Away(card.Kind, at, axis, corner)) ?? 0;
        // A box around something round goes farther out than the round thing.
        MotionArrow.Draw(painter, card.Kind, at, axis, card.Kind == JointKind.Slider ? reach : reach * 0.8, false, ThemeColor.Accent);
    }

    private static string Fit(ICanvas canvas, string text, float width)
    {
        if (canvas.WidthOf(text) <= width)
        {
            return text;
        }

        var length = text.Length;
        while (length > 1 && canvas.WidthOf(text[..length] + "...") > width)
        {
            length--;
        }

        return text[..length] + "...";
    }
}
