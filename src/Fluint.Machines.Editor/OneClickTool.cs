//
// OneClickTool.cs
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
using Fluint.Layer.UI.Panels;

namespace Fluint.Machines.Editor;

/// <summary>
///     Points at a part, sees how it will move, clicks. The <see cref="IJointFinder" /> says about which axis and on what. Where it is wrong or cannot know,
///     the person says it: scrolling for the part, X, Y and Z for the axis, and a second click for what it sits on.
/// </summary>
public abstract class OneClickTool : MachineTool
{
    private readonly JointMaker _maker;

    // What was found, and for what question. Asked again only when something in it is different.
    private (LevelDocument Document, long Revision, JointQuestion Question)? _asked;
    private JointGuess? _guess;

    // What was chosen by hand for the object under the mouse.
    private (StableId Object, Entity Part)? _part;
    private Double3? _axis;

    // The part that waits for a click on what it sits on.
    private (Entity Part, RoundEdge? Round, Double3 Near)? _waits;

    private (LevelDocument Document, long Revision, Entity Part, List<(Double3 From, Double3 To)> Lines)? _lines;
    private double _since;
    private StableId _over;

    private protected OneClickTool(MachineVerb verb, IMachines? machines, IRoundEdges? edges, IJointFinder? finder, IMatter? matter, ILocalizationManager? texts)
        : base(verb, machines, edges, texts)
    {
        _maker = new JointMaker(finder, matter, texts);
    }

    private protected override string HintFor(IMapContext context)
    {
        var document = context.Document;
        if (_waits is { } waits && document.Registry.IsAlive(waits.Part))
        {
            return Texts.Text("hint.on", "{0}: now click what it sits on, or empty space for the level   Esc: give up", document.NameOf(waits.Part));
        }

        if (_guess is not { } guess)
        {
            return About;
        }

        if (guess.Joint != null)
        {
            return _maker.ProblemOf(document, Verb, guess) ?? Texts.Text("hint.has", "{0}   Click: its card", Describe(document, guess));
        }

        var more = TakesScroll(context) ? Texts.Text("hint.scroll", "   Scroll: larger or smaller part") : "";
        return guess.IsSure ? Texts.Text("hint.found", "{0}   Click: {1}{2}   X Y Z: axis   Shift-click: say what it sits on", Describe(document, guess), Title.ToLowerInvariant(), more)
            : Texts.Text("hint.unsure", "{0} can sit on {1}   Click: then say which", document.NameOf(guess.Part), string.Join(Texts.Text("or", " or "), guess.Others.Select(document.NameOf)));
    }

    private string Describe(LevelDocument document, JointGuess guess)
    {
        var on = guess.On is { } other ? document.NameOf(other) : Texts.Text("level", "the level");
        return guess.Kind == JointKind.Slider ? Texts.Text("slides_on", "{0} slides on {1}", document.NameOf(guess.Part), on) : Texts.Text("turns_on", "{0} turns on {1}", document.NameOf(guess.Part), on);
    }

    public override bool TakesScroll(IMapContext context)
    {
        return _waits == null && _guess is { Joint: null } && Pointed is { } hit && context.Document.Registry.TryGetEntity(hit.Id, out var entity) && PartChoice.Possible(context.Document, entity, null).Count > 1;
    }

    private protected override bool Forget()
    {
        var had = _waits != null || _axis != null;
        (_waits, _axis, _part, _guess, _asked, _lines) = (null, null, null, null, null, null);
        return had;
    }

    private protected override void Point(IMapContext context, Vector2 point, MapHit? hit)
    {
        var document = context.Document;
        if (_waits is { } gone && !document.Registry.IsAlive(gone.Part))
        {
            _waits = null; // Somebody has deleted it meanwhile.
        }

        // Whoever has chosen the tool for something that was pointed at does not have to point again.
        if (!context.State.BeginWith.IsNone)
        {
            var begin = context.State.BeginWith;
            context.State.BeginWith = StableId.None;
            if (document.Registry.TryGetEntity(begin, out var chosen) && _maker.Find(document, Verb, new JointQuestion(chosen)) is { Joint: null } first)
            {
                _waits = (first.Part, null, first.At);
            }
        }

        var id = hit?.Id ?? StableId.None;
        if (id != _over)
        {
            (_over, _since) = (id, Now);
            _axis = _waits == null ? null : _axis;
            if (_part?.Object != id)
            {
                _part = null;
            }
        }

        if (_waits is { } waits)
        {
            var on = hit != null && document.Registry.TryGetEntity(id, out var under) && !PartChoice.Around(document, under).Contains(waits.Part) ? (Entity?)PartChoice.Of(document, under, waits.Part) : null;
            Look(document, new JointQuestion(waits.Part) { IsPart = true, Round = waits.Round, Near = waits.Near, Axis = _axis, On = on, IsOnLevel = on == null });
            context.Hovered = on is { } other ? document.IdOf(other) : StableId.None;
            return;
        }

        if (hit == null || !document.Registry.TryGetEntity(id, out var entity))
        {
            (_guess, _asked) = (null, null);
            return;
        }

        if (TakesScroll(context) && context.Scroll != 0 && _guess is { } before)
        {
            var possible = PartChoice.Possible(document, entity, null).ToList();
            _part = (id, possible[Math.Clamp(possible.IndexOf(before.Part) + context.Scroll, 0, possible.Count - 1)]);
        }

        // The place on the object matters only where there is something round, so that not every movement of the mouse is a new question.
        var round = Axes.Find(context, point, false) is { IsRound: true } axis && axis.Object == id ? new RoundEdge(axis.Point, axis.Axis, axis.Radius, false, true) : (RoundEdge?)null;
        Look(document, new JointQuestion(_part?.Part ?? entity) { IsPart = _part != null, Round = round, Axis = _axis });
        context.Hovered = _guess is { } now ? document.IdOf(now.Part) : id;
    }

    private void Look(LevelDocument document, JointQuestion question)
    {
        if (_asked is { } asked && asked.Document == document && asked.Revision == document.ContentRevision && asked.Question == question)
        {
            return;
        }

        _guess = _maker.Find(document, Verb, question);
        _asked = (document, document.ContentRevision, question);
    }

    private protected override bool TurnTo(IMapContext context, Double3 axis)
    {
        if (_guess is not { } guess)
        {
            return false;
        }

        if (guess.Joint is { } joint)
        {
            // It is there already, so the axis of the joint changes and not that of a guess.
            context.ExecuteJson(LevelJson.Serialize(new { op = "set_joint", joint = context.Document.IdOf(joint).ToString(), axis = axis.ToVector3() }));
            return true;
        }

        _axis = _axis == axis ? null : axis;
        return true;
    }

    private protected override void Click(IMapContext context, bool withShift)
    {
        var document = context.Document;
        if (_guess is not { } guess)
        {
            context.Say(Pointed == null ? Texts.Text("nothing", "There is nothing here. {0}", About) : _maker.ProblemOf(document, Verb, null)!, Pointed != null);
            return;
        }

        if (_waits == null && guess.Joint == null && (withShift || !guess.IsSure))
        {
            _waits = (guess.Part, _asked?.Question.Round, guess.At);
            return;
        }

        if (_waits is { } waits && Pointed is { } hit && document.Registry.TryGetEntity(hit.Id, out var under) && PartChoice.Around(document, under).Contains(waits.Part))
        {
            context.Say(Texts.Text("same", "{0} cannot sit on itself. Click another thing, or empty space for the level.", document.NameOf(waits.Part)), true);
            return;
        }

        if (_maker.Do(context, Verb, guess))
        {
            Forget();
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Drawing
    // ---------------------------------------------------------------------------------------------------------

    private protected override void DrawMarks(IMapContext context, IMapPainter painter)
    {
        if (_guess is not { Joint: null } guess || !context.Document.Registry.IsAlive(guess.Part))
        {
            return;
        }

        var document = context.Document;
        if (_lines is not { } lines || lines.Document != document || lines.Revision != document.ContentRevision || lines.Part != guess.Part)
        {
            _lines = lines = (document, document.ContentRevision, guess.Part, LinesOf(document, guess.Part));
        }

        var perPoint = painter.View.MetresPerPoint(guess.At.ToVector3());
        // It swings to and fro, so that everybody sees which part it is and which way it will go.
        var swing = Math.Sin((Now - _since) * 2.5);
        var motion = guess.Kind == JointKind.Slider ? RigidMotion.Along(guess.Axis * (swing * 18 * perPoint)) : RigidMotion.About(guess.At, guess.Axis, swing * 0.3);
        CanvasColor color = (CanvasColor)ThemeColor.Pending with { Opacity = 0.55f };
        foreach (var (from, to) in lines.Lines)
        {
            painter.Line(motion.Moved(from).ToVector3(), motion.Moved(to).ToVector3(), color, 1);
        }

        var reach = lines.Lines.Count == 0 ? 0 : lines.Lines.Max(line => Math.Max(Away(line.From), Away(line.To)));
        if (guess.Kind == JointKind.Slider)
        {
            DrawStraight(painter, guess, Math.Max(reach + 14 * perPoint, 36 * perPoint));
        }
        else
        {
            DrawBent(painter, guess, Math.Max(reach + 10 * perPoint, 20 * perPoint));
        }

        if (guess.On is { } on && document.BoundsOf(on) is { } box && painter.View.TryToScreen(guess.At.ToVector3(), out var at) && painter.View.Id == context.View.Id && box.Size.Length() > 0)
        {
            painter.Label(at + new Vector2(0, -16), Texts.Text("on", "{0} on {1}", document.NameOf(guess.Part), document.NameOf(on)), ThemeColor.Text);
        }

        double Away(Double3 point)
        {
            return guess.Kind == JointKind.Slider ? Math.Abs(Double3.Dot(point - guess.At, guess.Axis)) : Double3.Cross(point - guess.At, guess.Axis).Length;
        }
    }

    // The way a motor turns: counter-clockwise when the axis points at you. What turns freely goes both ways.
    private void DrawBent(IMapPainter painter, JointGuess guess, double radius)
    {
        const int sides = 18;
        const double bend = 1.9;
        var (u, v) = PolygonMath.PlaneAxes(guess.Axis);
        var axis = guess.Axis * (24 * painter.View.MetresPerPoint(guess.At.ToVector3()));
        painter.Line((guess.At - axis).ToVector3(), (guess.At + axis).ToVector3(), ThemeColor.Pending, 1.5f);
        for (var i = 0; i < sides; i++)
        {
            painter.Line(On(i), On(i + 1), ThemeColor.Pending, 2.5f);
        }

        DrawTip(painter, On(sides - 1), On(sides));
        if (Verb != MachineVerb.Motor)
        {
            DrawTip(painter, On(1), On(0));
        }

        Vector3 On(int side)
        {
            var (sin, cos) = Math.SinCos(0.6 + side * bend / sides);
            return (guess.At + (u * cos + v * sin) * radius).ToVector3();
        }
    }

    private void DrawStraight(IMapPainter painter, JointGuess guess, double length)
    {
        var (from, to) = ((guess.At - guess.Axis * length).ToVector3(), (guess.At + guess.Axis * length).ToVector3());
        painter.Line(from, to, ThemeColor.Pending, 2.5f);
        DrawTip(painter, from, to);
        if (Verb != MachineVerb.Motor)
        {
            DrawTip(painter, to, from);
        }
    }

    private static void DrawTip(IMapPainter painter, Vector3 from, Vector3 to)
    {
        if (!painter.View.TryToScreen(from, out var back) || !painter.View.TryToScreen(to, out var tip) || Vector2.Distance(back, tip) < 0.5f)
        {
            return;
        }

        var way = Vector2.Normalize(tip - back);
        var side = new Vector2(-way.Y, way.X);
        painter.Triangle(tip + way * 8, tip - way * 2 + side * 5, tip - way * 2 - side * 5, ThemeColor.Pending);
    }
}

/// <summary>Makes a part turn or slide by itself.</summary>
public sealed class MotorTool(IMachines? machines = null, IRoundEdges? edges = null, IJointFinder? finder = null, IMatter? matter = null, ILocalizationManager? texts = null)
    : OneClickTool(MachineVerb.Motor, machines, edges, finder, matter, texts)
{
    public const string ToolId = "motor";
}

/// <summary>Lets a part turn freely.</summary>
public sealed class HingeTool(IMachines? machines = null, IRoundEdges? edges = null, IJointFinder? finder = null, IMatter? matter = null, ILocalizationManager? texts = null)
    : OneClickTool(MachineVerb.Hinge, machines, edges, finder, matter, texts)
{
    public const string ToolId = "hinge";
}

/// <summary>Lets a part slide freely.</summary>
public sealed class SliderTool(IMachines? machines = null, IRoundEdges? edges = null, IJointFinder? finder = null, IMatter? matter = null, ILocalizationManager? texts = null)
    : OneClickTool(MachineVerb.Slider, machines, edges, finder, matter, texts)
{
    public const string ToolId = "slider";
}

/// <summary>Pulls a part back to where it is now.</summary>
public sealed class SpringTool(IMachines? machines = null, IRoundEdges? edges = null, IJointFinder? finder = null, IMatter? matter = null, ILocalizationManager? texts = null)
    : OneClickTool(MachineVerb.Spring, machines, edges, finder, matter, texts)
{
    public const string ToolId = "spring";
}
