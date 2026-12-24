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
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Machines.Editor;

/// <summary>Quiet marks for the joints of the level, and Play, Pause and Stop at the top of the 3D view. A level without joints looks as ever.</summary>
/// <remarks>
///     The marks stand out in a look that is for mechanisms, see <see cref="IMapContext.HasClearMarks" />. A finished picture has none of them, but
///     to watch a machine run is what it is for: there the buttons come when the mouse is near them. It also gives the time to the machines
///     while a level is on the screen.
/// </remarks>
public sealed class MachineOverlay(IMachines? machines = null, ILocalizationManager? texts = null) : IMapOverlay
{
    private const float Button = 26, Top = 8, Padding = 8, TimeWidth = 52;

    // How close the mouse has to be before a finished picture shows the buttons.
    private const float Near = 60;

    // The mark in the middle of what is selected would be in the way of its handles.
    private const float HandleReach = 14;

    private readonly JointMarks _marks = new();
    private (LevelDocument? Document, string? Text) _said;

    // Decided before the views are drawn: while they are, the list of them only has those that came first.
    private string? _barView;

    private enum Part
    {
        None,
        Run,
        Stop,
        Plate
    }

    public bool IsForFinished => true;

    public void Update(IMapContext context)
    {
        var document = context.Document;
        try
        {
            machines?.Follow(document);
        }
        catch (LevelEditException exception)
        {
            context.Say(exception.Message, true);
        }

        _marks.Update(document);
        _barView = ViewOf(context);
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
        if (_marks.All.Count == 0)
        {
            return;
        }

        var motion = context.Document.Motion;
        if (context.IsFinished(painter.View.Id))
        {
            if (painter.Pointer is { } near && IsNearBar(motion, painter.View, near))
            {
                DrawBar(motion, painter);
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
            DrawBar(motion, painter);
        }
    }

    public bool TakesClick(IMapContext context, Vector2 point)
    {
        return _marks.All.Count > 0 && (PartAt(context, point) != Part.None || MarkAt(context, point) != null);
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
            case Part.None when MarkAt(context, point) is { } mark:
                context.Session.Selection = LevelSelection.Of(mark.Id);
                break;
        }
    }

    private void Press(IMapContext context, string what)
    {
        Run(machines, context.Document, what, message => context.Say(message, true));
    }

    /// <summary>What the buttons do, here and in the panel.</summary>
    public static void Run(IMachines? machines, LevelDocument document, string what, Action<string> say)
    {
        if (machines == null)
        {
            say("The module that runs machines is not loaded.");
            return;
        }

        try
        {
            switch (what)
            {
                case "play":
                    machines.Play(document);
                    break;
                case "pause":
                    machines.Pause(document);
                    break;
                default:
                    machines.Stop(document);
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

    private static (Vector2 From, float Width) PlaceOf(LevelMotion motion, MapView view)
    {
        var width = motion.State == MotionState.Stopped ? Button : Button * 2 + TimeWidth;
        return (new Vector2(MathF.Round((view.Size.X - width) / 2), Top), width);
    }

    private static bool IsNearBar(LevelMotion motion, MapView view, Vector2 point)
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
            : Part.Plate;
    }

    private void DrawBar(LevelMotion motion, IMapPainter painter)
    {
        var (from, width) = PlaceOf(motion, painter.View);
        painter.Fill(from, from + new Vector2(width, Button), ThemeColor.Raised, 0.92f, 4);
        var pointer = painter.Pointer is { } at ? at - from : new Vector2(-1, -1);
        var hot = pointer.Y is >= 0 and <= Button && pointer.X >= 0 && pointer.X < Math.Min(width, Button * 2) ? (int)(pointer.X / Button) : -1;
        if (hot >= 0)
        {
            var corner = from + new Vector2(Button * hot, 0);
            painter.Fill(corner, corner + new Vector2(Button, Button), ThemeColor.Hover, 1, 4);
            var hint = hot == 1 ? texts.Text("stop.hint", "Stop, and put everything back")
                : motion.State == MotionState.Playing ? texts.Text("pause", "Pause") : texts.Text("play.hint", "Let the machines run");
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
        painter.Text(from + new Vector2(Button * 2 + Padding / 2, 6.5f), string.Create(CultureInfo.InvariantCulture, $"{motion.Time:0.0} s"), ThemeColor.Muted);
    }
}
