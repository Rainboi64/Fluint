//
// MachineOverlay.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Scripts;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Machines.Editor;

/// <summary>
///     Quiet marks for the joints of the level, and Play, Pause, Stop and Keep at the top of the 3D view. A level where nothing can move and no script runs looks as ever. While it
///     runs, everything that moves can be dragged and thrown: with Select, with a tool for machines, and in a finished picture.
/// </summary>
/// <remarks>
///     The marks stand out in a look that is for mechanisms, see <see cref="IMapContext.HasClearMarks" />. A finished picture has none of them, but
///     to watch a level run is what it is for: there the buttons come when the mouse is near them. It also gives the time to the level that is on
///     the screen.
/// </remarks>
public sealed class MachineOverlay(ILevelRunner? runner = null, ILevelHand? hand = null, ILocalizationManager? texts = null, ILevelScripts? scripts = null, TimeProvider? clock = null) : IMapOverlay
{
    private const float Button = 26, Top = 8, Padding = 8, TimeWidth = 52;

    // How close the mouse has to be before a finished picture shows the buttons.
    private const float Near = 60;

    // The mark in the middle of what is selected would be in the way of its handles.
    private const float HandleReach = 14;

    private readonly JointMarks _marks = new();
    private readonly KeepHint _keep = new(scripts, texts);
    private (LevelDocument? Document, string? Text) _said;

    // Decided before the views are drawn: while they are, the list of them only has those that came first.
    private string? _barView;

    // Whether anything is marked as loose, and the revision of the level when that was looked up.
    private (LevelDocument? Document, long Revision, bool Is) _hasLoose;

    // What was under the mouse last and whether it hears keys. The mouse asks in every picture.
    private (StableId Id, long Revision, MotionId? What) _keyed = (default, -1, null);

    // Whether any script listens to keys, looked up when the level changes.
    private bool _hasKeys;

    // Whether a run can leave something behind that is not in the level.
    private bool _canKeep;
    private readonly MouseHand? _hand = hand == null ? null : new MouseHand(hand, clock ?? TimeProvider.System);

    // With another version of this module nobody knows any more what the mouse held.
    private bool _isNew = true;

    private enum Part
    {
        None,
        Run,
        Stop,
        Keep,
        Plate
    }

    public bool IsForFinished => true;

    public void Update(IMapContext context)
    {
        var document = context.Document;
        if (_isNew)
        {
            _isNew = false;
            hand?.LetGo(document);
        }

        try
        {
            runner?.Follow(document);
        }
        catch (LevelEditException exception)
        {
            context.Say(exception.Message, true);
        }

        _marks.Update(document);
        _barView = ViewOf(context);
        if (_hasLoose.Document != document || _hasLoose.Revision != document.ContentRevision)
        {
            _hasLoose = (document, document.ContentRevision, HasAny<Loose>(document));
            _hasKeys = scripts?.ListenersIn(document).Count > 0;
        }

        _canKeep = _hasLoose.Is || CanKeep(document, scripts);

        var now = (document, document.Motion.Message);
        if (_said != now)
        {
            _said = now;
            if (now.Message != null)
            {
                context.Say(now.Message, true);
            }
        }
    }

    public void Draw(IMapContext context, IMapPainter painter)
    {
        if (!IsShown)
        {
            return;
        }

        var motion = context.Document.Motion;
        _hand?.Draw(painter, motion);
        if (context.IsFinished(painter.View.Id))
        {
            if (painter.Pointer is { } near && IsNearBar(motion, painter.View, near))
            {
                DrawBar(context, painter);
            }

            return;
        }

        var isClear = context.HasClearMarks(painter.View.Id);
        var selected = context.Session.Selection.Objects;
        var hot = painter.Pointer is { } pointer && !IsBusy(context) ? _marks.At(motion, painter.View, pointer, isClear)?.Id : null;
        foreach (var mark in _marks.All)
        {
            CanvasColor color = selected.Contains(mark.Id) ? ThemeColor.Accent : mark.Id == hot ? ThemeColor.Text : isClear ? ThemeColor.Warning : (CanvasColor)ThemeColor.Muted with { Opacity = mark.IsLine && mark.Kind != JointKind.Cable ? 0.35f : 0.7f };
            JointMarks.Draw(motion, painter, mark, color, isClear);
        }

        if (hot is { } id && context.Document.Registry.TryGetEntity(id, out var entity))
        {
            painter.Label(painter.Pointer!.Value + new Vector2(0, -20), context.Document.NameOf(entity), ThemeColor.Text);
        }

        if (painter.View.Id == _barView)
        {
            DrawBar(context, painter);
        }
    }

    private bool IsShown => _marks.All.Count > 0 || _canKeep;

    /// <summary>Whether scripts have to do with the level: they are on its objects, or something that they have made is there. What is loose counts besides.</summary>
    public static bool CanKeep(LevelDocument document, ILevelScripts? scripts)
    {
        var motion = document.Motion;
        return scripts?.HasAny(document) == true || motion.Things.Count > 0 || (motion.State != MotionState.Stopped && motion.Fields.Count + motion.Values.Count > 0);
    }

    private static bool HasAny<T>(LevelDocument document) where T : struct
    {
        foreach (var _ in document.Registry.View<T>())
        {
            return true;
        }

        return false;
    }

    public bool TakesClick(IMapContext context, Vector2 point)
    {
        return IsShown && (PartAt(context, point) != Part.None || MarkAt(context, point) != null || MoverAt(context, point) != null || KeyedAt(context, point) != null);
    }

    public void Click(IMapContext context, Vector2 point)
    {
        switch (PartAt(context, point))
        {
            case Part.Run:
                Press(context, context.Document.Motion.State == MotionState.Playing ? "pause" : "play");
                break;
            case Part.Stop:
                Press(context, "stop");
                break;
            case Part.Keep:
                Press(context, "keep");
                break;
            case Part.None when MarkAt(context, point) is { } mark:
                context.Session.Selection = LevelSelection.Of(mark.Id);
                break;
            case Part.None when MoverAt(context, point) is { } hit:
                _hand!.Press(context, hit, point);
                break;
            case Part.None when KeyedAt(context, point) is { } what:
                context.State.GoAlong(context.Document, what, context.View.Id, true);
                break;
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // By hand
    // ---------------------------------------------------------------------------------------------------------

    // Only while it runs. When it stands still, nothing would follow the hand, and a drag means the level or, with a tool for machines, an exact place. A finished picture is there to be
    // watched and played with, so there it does not matter which tool one works with elsewhere.
    private MapHit? MoverAt(IMapContext context, Vector2 point)
    {
        return _hand != null && IsForHand(context) ? context.PickMover(point) : null;
    }

    private static bool IsForHand(IMapContext context)
    {
        return context.Document.Motion.State == MotionState.Playing && (context.IsFinished(context.View.Id) || !IsBusy(context) || MachineVerbs.IsTool(context.State.Tool));
    }

    // What no hand can move, because it stands still or goes where a script says, can be taken over too.
    private MotionId? KeyedAt(IMapContext context, Vector2 point)
    {
        if (!_hasKeys || !IsForHand(context) || context.Pick(point) is not [var hit, ..] || hit.Id.IsNone)
        {
            return null;
        }

        var document = context.Document;
        if (_keyed.Id != hit.Id || _keyed.Revision != document.ContentRevision)
        {
            _keyed = (hit.Id, document.ContentRevision, document.Registry.TryGetEntity(hit.Id, out var entity)
                ? new[] { hit.Id, OuterOf(document, entity) }.Select(id => (MotionId?)new MotionId(id)).FirstOrDefault(what => HasKeys(document, what!.Value)) : null);
        }

        return _keyed.What;
    }

    public void Drag(IMapContext context, Vector2 point)
    {
        _hand?.Drag(context, point);
    }

    public void Release(IMapContext context, Vector2 point)
    {
        if (_hand?.Release(context, point) is not { } hit || (!context.IsFinished(context.View.Id) && IsBusy(context)))
        {
            return;
        }

        if (!context.IsFinished(context.View.Id) && context.Document.Registry.TryGetEntity(hit.Id, out var entity))
        {
            context.Session.Selection = LevelSelection.Of(OuterOf(context.Document, entity));
        }

        if (hit.Mover is { } what && HasKeys(context.Document, what))
        {
            context.State.GoAlong(context.Document, what, context.View.Id, true);
        }
    }

    private bool HasKeys(LevelDocument document, MotionId what)
    {
        return scripts?.KeysOf(document, what) != null;
    }

    // What a click selects: the outermost group.
    private static StableId OuterOf(LevelDocument document, Entity entity)
    {
        for (var i = 0; i < 64 && document.GroupOf(entity) is { } group; i++)
        {
            entity = group;
        }

        return document.IdOf(entity);
    }

    private void Press(IMapContext context, string what)
    {
        Run(runner, scripts, context.Document, json => context.ExecuteJson(json), what, message => context.Say(message, true));
    }

    /// <summary>What the buttons do, here and in the panel.</summary>
    public static void Run(ILevelRunner? runner, ILevelScripts? scripts, LevelDocument document, Func<string, EditResult?>? edit, string what, Action<string> say)
    {
        if (runner == null)
        {
            say("The module that runs the level is not loaded.");
            return;
        }

        try
        {
            switch (what)
            {
                case "play":
                    runner.Play(document);
                    break;
                case "pause":
                    runner.Pause(document);
                    break;
                case "keep" when edit != null:
                    runner.Follow(document);
                    var kept = edit(KeepRequest.For(document, scripts));
                    if (kept is { Ok: false, Error: { } error })
                    {
                        say(error.Message);
                        break;
                    }

                    runner.Stop(document);
                    if (kept is { Warnings.Count: > 0 })
                    {
                        say(string.Join(' ', kept.Warnings));
                    }

                    break;
                default:
                    runner.Stop(document);
                    break;
            }
        }
        catch (LevelEditException exception)
        {
            say(exception.Message);
        }
    }

    // Another tool may want to click where a joint is, for example to put a second one there.
    private static bool IsBusy(IMapContext context)
    {
        return context.State.Tool != "select" || context.Session.Selection.Editing != null;
    }

    private JointMark? MarkAt(IMapContext context, Vector2 point)
    {
        if (IsBusy(context) || context.IsFinished(context.View.Id))
        {
            return null;
        }

        return context.SelectionBounds is { } box && context.View.TryToScreen(box.Center, out var middle) && Vector2.Distance(middle, point) < HandleReach ? null
            : _marks.At(context.Document.Motion, context.View, point, context.HasClearMarks(context.View.Id));
    }

    // ---------------------------------------------------------------------------------------------------------
    // Play, Pause and Stop
    // ---------------------------------------------------------------------------------------------------------

    // One is enough: the first 3D view on the screen, or else the first view. A finished picture only shows the buttons when the mouse is near, so another view goes first.
    private static string? ViewOf(IMapContext context)
    {
        return context.State.Panes.Keys.OrderBy(context.IsFinished).ThenBy(view => context.State.DirectionOf(view) != LevelView.Perspective).ThenBy(view => view.Length).ThenBy(view => view, StringComparer.Ordinal).FirstOrDefault();
    }

    private (Vector2 From, float Width) PlaceOf(LevelMotion motion, MapView view)
    {
        var width = motion.State == MotionState.Stopped ? Button : Button * Buttons + TimeWidth;
        return (new Vector2(MathF.Round((view.Size.X - width) / 2), Top), width);
    }

    // What joints move goes back in any case.
    private int Buttons => _canKeep ? 3 : 2;

    private bool IsNearBar(LevelMotion motion, MapView view, Vector2 point)
    {
        var (from, width) = PlaceOf(motion, view);
        return point.X > from.X - Near && point.X < from.X + width + Near && point.Y < from.Y + Button + Near;
    }

    private Part PartAt(IMapContext context, Vector2 point)
    {
        if (context.View.Id != _barView && !context.IsFinished(context.View.Id))
        {
            return Part.None;
        }

        var (from, width) = PlaceOf(context.Document.Motion, context.View);
        var inside = point - from;
        return inside.X < 0 || inside.Y < 0 || inside.X > width || inside.Y > Button ? Part.None
            : inside.X < Button ? Part.Run
            : inside.X < Button * 2 ? Part.Stop
            : inside.X < Button * Buttons ? Part.Keep
            : Part.Plate;
    }

    private void DrawBar(IMapContext context, IMapPainter painter)
    {
        var motion = context.Document.Motion;
        var (from, width) = PlaceOf(motion, painter.View);
        painter.Fill(from, from + new Vector2(width, Button), ThemeColor.Raised, 0.92f, 4);
        var pointer = painter.Pointer is { } at ? at - from : new Vector2(-1, -1);
        var hot = pointer.Y is >= 0 and <= Button && pointer.X >= 0 && pointer.X < Math.Min(width, Button * Buttons) ? (int)(pointer.X / Button) : -1;
        if (hot >= 0)
        {
            var corner = from + new Vector2(Button * hot, 0);
            painter.Fill(corner, corner + new Vector2(Button, Button), ThemeColor.Hover, 1, 4);
            var hint = hot == 2 ? _keep.For(context.Document) : hot == 1 ? texts.Text("stop.hint", "Stop, and put everything back")
                : motion.State == MotionState.Playing ? texts.Text("pause", "Pause") : texts.Text("play.hint", "Let everything run");
            painter.Label(from + new Vector2(width / 2, Button + 14), hint, ThemeColor.Text);
        }

        var middle = from + new Vector2(Button / 2, Button / 2);
        if (motion.State == MotionState.Playing)
        {
            painter.Fill(middle + new Vector2(-4.5f, -5), middle + new Vector2(-1.5f, 5), ThemeColor.Text);
            painter.Fill(middle + new Vector2(1.5f, -5), middle + new Vector2(4.5f, 5), ThemeColor.Text);
        }
        else
        {
            painter.Triangle(middle + new Vector2(-3.5f, -5.5f), middle + new Vector2(6, 0), middle + new Vector2(-3.5f, 5.5f), ThemeColor.Text);
        }

        if (motion.State == MotionState.Stopped)
        {
            return;
        }

        middle += new Vector2(Button, 0);
        painter.Fill(middle - new Vector2(4.5f, 4.5f), middle + new Vector2(4.5f, 4.5f), ThemeColor.Text);
        if (_canKeep)
        {
            // An arrow down onto a line: it is put down here.
            middle += new Vector2(Button, 0);
            painter.Fill(middle + new Vector2(-1, -5.5f), middle + new Vector2(1, 0), ThemeColor.Text);
            painter.Triangle(middle + new Vector2(-4, -1), middle + new Vector2(4, -1), middle + new Vector2(0, 3), ThemeColor.Text);
            painter.Fill(middle + new Vector2(-5, 4.5f), middle + new Vector2(5, 6), ThemeColor.Text);
        }

        // Nobody would guess that one can get in.
        if (hot < 0 && motion.State == MotionState.Playing && motion.Taken == null && _hasKeys && context.State.Follow is not { IsOver: false })
        {
            painter.Label(from + new Vector2(width / 2, Button + 14), texts.Text("keys.hint", "Click what has keys to drive it"), ThemeColor.Text);
        }

        painter.Text(from + new Vector2(Button * Buttons + Padding / 2, 6.5f), string.Create(CultureInfo.InvariantCulture, $"{motion.Time:0.0} s"), ThemeColor.Muted);
    }
}
