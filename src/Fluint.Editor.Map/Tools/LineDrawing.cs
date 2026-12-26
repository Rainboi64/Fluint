//
// LineDrawing.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI.Panels;
using Fluint.Layer.UI;

namespace Fluint.Editor.Map.Tools;

/// <summary>What has become of lines that are being drawn.</summary>
internal enum DrawingState
{
    Going,
    Done,
    GivenUp
}

/// <summary>
///     Lines that a person draws point by point: around an area, or a way through space. It has the keys, the mouse and the picture. The
///     lines in one plane are a <see cref="Sketch" />; a way that also goes up is several of them, one after the other.
/// </summary>
internal sealed class LineDrawing
{
    // A press this many seconds after the click before it, and no further away than this, in points, is a double click.
    public const double DoubleClick = 0.4;
    public const float DoubleClickReach = 8;

    private readonly bool _canStayOpen;
    private readonly List<Sketch> _legs;
    private readonly TypedNumber _length = new();
    private readonly Vector3 _normal;
    private readonly ILocalizationManager? _texts;

    private int? _axis;

    // The mouse is at the first point, which is in another sketch than the last one.
    private bool _isAtStart;
    private Vector2 _pointer, _pressed;
    private double _sinceClick;

    /// <param name="texts">Null for English.</param>
    /// <param name="plane">What the first lines are drawn on.</param>
    /// <param name="start">The first point, in that plane.</param>
    /// <param name="view">The view it begins in.</param>
    /// <param name="pointer">Where the mouse was pressed in it.</param>
    /// <param name="canStayOpen">Whether it can end anywhere, and leave its plane. Otherwise it goes around an area.</param>
    /// <param name="axis">0, 1 or 2 when the first line goes along that axis until the person says something else.</param>
    public LineDrawing(ILocalizationManager? texts, SketchPlane plane, Vector2 start, string view, Vector2 pointer, bool canStayOpen, int? axis = null)
    {
        (_texts, _legs, _normal, _pressed, _pointer, _canStayOpen, _axis) = (texts, [new Sketch(plane, start, view)], plane.Normal, pointer, pointer, canStayOpen, axis);
    }

    public string View => _legs[^1].View;

    public SketchPlane Plane => _legs[0].Plane;

    /// <summary>How many lines were set.</summary>
    public int Lines => _legs.Sum(leg => leg.Lines);

    public bool IsClosed
    {
        get;
        private set;
    }

    /// <summary>Whether it would be closed if it ended at the mouse.</summary>
    public bool WouldClose => Closes;

    private bool Closes => _isAtStart || (_legs.Count == 1 && _legs[0].Closes);

    /// <summary>The points in the world, those of bends too.</summary>
    /// <param name="withNext">Also the line that follows the mouse.</param>
    public ImmutableArray<Vector3> Points(bool withNext)
    {
        var points = _legs.SelectMany((leg, i) => leg.Drawn().Skip(i == 0 ? 0 : 1).Select(leg.Plane.ToWorld)).ToList();
        if (withNext && !_isAtStart)
        {
            points.AddRange(_legs[^1].Next().Select(_legs[^1].Plane.ToWorld));
        }

        if (points.Count > 1 && (IsClosed || (withNext && Closes)) && Vector3.Distance(points[0], points[^1]) < 1e-4f)
        {
            points.RemoveAt(points.Count - 1);
        }

        return [.. points];
    }

    public string Hint(IMapContext context)
    {
        var keys = MapKeys.Of(context);
        if (Closes)
        {
            return _texts.Text("block.hint.close", "Click: close the shape   Scroll: bend the last line   {0}: give up", keys.NameOf(MapKeys.Cancel));
        }

        return !_canStayOpen
            ? _texts.Text("block.hint.lines", "Click: next point   Scroll: bend the line   Digits: exact length   {0}: close   Backspace: one point back   {1}: no snapping   {2}: give up",
                keys.NameOf(MapKeys.Build), MapKeys.Command, keys.NameOf(MapKeys.Cancel))
            : _texts.Text("line.hint", "Click: next point   Double click or {0}: the end   {1}, {2}, {3}: along one axis, also up   Scroll: bend the line   Digits: exact length   Backspace: one point back   {4}: give up",
                keys.NameOf(MapKeys.Build), keys.NameOf(MapKeys.AxisX), keys.NameOf(MapKeys.AxisY), keys.NameOf(MapKeys.AxisZ), keys.NameOf(MapKeys.Cancel));
    }

    /// <inheritdoc cref="IMapTool.ActionsOf" />
    public IEnumerable<PanelAction> ActionsOf(IMapContext context)
    {
        yield return ToolKeys.GiveUp(context, _texts, _texts.Text("now.lines.give_up", "Give the lines up"));
        yield return Back(context, _texts, _length);
        yield return ToolKeys.Done(context, _texts, _canStayOpen ? _texts.Text("now.lines.end", "End the lines here") : _texts.Text("now.lines.close", "Close the shape"));
        foreach (var action in _length.Actions(_texts, _texts.Text("now.length", "Exact length of this line"), _texts.Text("now.length.short", "Length"), true).Concat(_canStayOpen ? ToolKeys.Along(context, _texts) : []))
        {
            yield return action;
        }
    }

    /// <summary>One point back: with the key for undo, and with Backspace as long as it has no digit to take back.</summary>
    public static PanelAction Back(IMapContext context, ILocalizationManager? texts, TypedNumber length)
    {
        var undo = ToolKeys.Of(context, "point_back", texts.Text("now.point_back", "One point back"), MapKeys.Undo);
        return length.Text.Length > 0 ? undo : undo with { Keys = [KeyStroke.Of(Key.Backspace), .. undo.Keys] };
    }

    public DrawingState Update(IMapContext context, InputFrame input)
    {
        _sinceClick += input.Time;
        var (leg, keys) = (_legs[^1], MapKeys.Of(context));
        if (keys.IsPressed(input, MapKeys.Cancel, true))
        {
            input.ConsumeAll();
            return DrawingState.GivenUp;
        }

        if (keys.IsPressed(input, MapKeys.Undo) || (_length.Text.Length == 0 && input.IsKeyJustPressed(Key.Backspace)))
        {
            input.ConsumeAll();
            return Back() ? DrawingState.Going : DrawingState.GivenUp;
        }

        if (_length.Take(input, true))
        {
            input.ConsumeKeyboard();
        }

        foreach (var (action, axis) in ((string, int)[])[(MapKeys.AxisX, 0), (MapKeys.AxisY, 1), (MapKeys.AxisZ, 2)])
        {
            if (_canStayOpen && keys.IsPressed(input, action))
            {
                input.ConsumeKeyboard();
                GoAlong(context, axis);
                leg = _legs[^1];
            }
        }

        if (!context.State.Views.ContainsKey(leg.View) && context.HasPointer)
        {
            leg.View = context.View.Id;
        }

        var isHere = context.HasPointer && context.View.Id == leg.View;
        if (isHere)
        {
            Follow(context, input, leg);
        }

        if (keys.IsPressed(input, MapKeys.Build, true))
        {
            input.ConsumeKeyboard();
            return _length.Text.Length > 0 && !Closes ? Add(leg)
                : !_canStayOpen ? End(true)
                // One click and then Enter is a line too.
                : Lines == 0 || Closes ? Set(leg) : End(false);
        }

        if (!context.HasPointer || !input.IsMouseButtonJustPressed(MouseButton.Left))
        {
            return DrawingState.Going;
        }

        input.ConsumeMouse();
        if (!isHere)
        {
            context.Say(_texts.Text("block.other_view", "The lines go on in the view where you began. {0} gives them up.", keys.NameOf(MapKeys.Cancel)));
            return DrawingState.Going;
        }

        var isDouble = _sinceClick <= DoubleClick && Vector2.Distance(_pressed, input.Pointer) <= DoubleClickReach;
        (_sinceClick, _pressed) = (0, input.Pointer);
        return Closes ? Set(leg) : isDouble && _canStayOpen && Lines > 0 ? End(false) : Add(leg);
    }

    public void Draw(IMapPainter painter, bool isProblem)
    {
        var leg = _legs[^1];
        var color = isProblem ? ThemeColor.Problem : ThemeColor.Pending;
        foreach (var guide in leg.Guides)
        {
            painter.Line(leg.Plane.ToWorld(guide), leg.Plane.ToWorld(leg.Aim), ThemeColor.Muted, 1);
        }

        var points = Points(false);
        for (var i = 0; i + 1 < points.Length; i++)
        {
            painter.Line(points[i], points[i + 1], color, 2);
        }

        var last = points[^1];
        var aim = _isAtStart ? points[0] : leg.Plane.ToWorld(leg.Aim);
        foreach (var next in _isAtStart ? [aim] : leg.Next().Select(leg.Plane.ToWorld))
        {
            painter.Line(last, next, _axis is { } axis ? SpatialGizmo.ColorOf(axis) : ThemeColor.Accent, 2);
            last = next;
        }

        foreach (var point in _legs.SelectMany(one => one.Points.Select(one.Plane.ToWorld)))
        {
            Dot(painter, point, 2.5f, color);
        }

        Dot(painter, aim, Closes ? 5 : 2.5f, ThemeColor.Accent);
        if (painter.View.Id != leg.View || (Vector2.Distance(leg.Last, leg.Aim) < 1e-4f && _length.Text.Length == 0))
        {
            return;
        }

        var length = _isAtStart ? Snapping.Metres(Vector3.Distance(points[^1], points[0]))
            : _length.Text.Length > 0 && !Closes ? $"{_length.Text} m" : Snapping.Metres(Vector2.Distance(leg.Last, leg.Aim));
        var bend = MathF.Round(Math.Abs(leg.Bend), 3);
        painter.Label(_pointer + new Vector2(0, 34), $"{(_axis is { } along ? $"{"xyz"[along]} " : "")}{length}{(bend == 0 || _isAtStart ? "" : $"   {_texts.Text("block.bend", "bend {0}", Snapping.Metres(bend))}")}", ThemeColor.Accent);
    }

    public static void Dot(IMapPainter painter, Vector3 at, float half, ThemeColor color)
    {
        if (painter.View.TryToScreen(at, out var screen))
        {
            painter.Fill(screen - new Vector2(half, half), screen + new Vector2(half, half), color);
        }
    }

    private void Follow(IMapContext context, InputFrame input, Sketch leg)
    {
        _pointer = input.Pointer;
        var (view, pointer) = (context.View, input.Pointer);
        _isAtStart = _canStayOpen && _legs.Count > 1 && Points(false).Length >= 3 && _length.Text.Length == 0
                     && view.TryToScreen(_legs[0].Plane.ToWorld(_legs[0].Start), out var first) && Vector2.Distance(first, pointer) <= Sketch.CloseReach;
        if (_axis is { } axis)
        {
            // The place on the axis that is nearest to the mouse. The sketch follows that instead.
            var last = leg.Plane.ToWorld(leg.Last);
            var by = view.IsFlat ? (view.ToWorld(pointer) - last)[axis] : SpatialGizmo.AlongAxis(view.RayAt(pointer), last, axis) ?? 0;
            pointer = view.TryToScreen(last + ((LevelAxis)axis).ToVector() * by, out var there) ? there : pointer;
        }

        // At the first point the shape closes, whatever else is there.
        var caught = _isAtStart ? null : _axis is { } only
            // It stays on the axis, and goes as far as the point that is caught.
            ? context.Catch(input.Pointer, new CatchOptions { Line = (leg.Plane.ToWorld(leg.Last), ((LevelAxis)only).ToVector()), PointsOnly = true })
            : leg.Plane.Catch(context, pointer, leg.Last);
        context.Caught = leg.Follow(view, pointer, context.GridStep, input.Raw.IsCommandHeld(), _length.Value, caught);
        leg.Bend += context.Scroll * Snapping.ScrollStep(context, input.Raw.IsShiftHeld()) / 2;
    }

    // Lets the next line go along an axis of the world, or with the same key again wherever the mouse is.
    private void GoAlong(IMapContext context, int axis)
    {
        var view = context.View;
        if (_axis == axis)
        {
            _axis = null;
            Turn(_normal);
            return;
        }

        if (view.IsFlat && (int)view.Depth == axis)
        {
            context.Say(_texts.Text("line.unseen", "This view looks along {0}, so nothing would be seen of it. Draw that part in the 3D view.", "xyz"[axis]), true);
            return;
        }

        // Of the planes with this axis in it, the one that is seen best.
        var normal = view.IsFlat ? -view.Forward
            : Enumerable.Range(0, 3).Where(other => other != axis).Select(other => ((LevelAxis)other).ToVector()).MaxBy(way => Math.Abs(Vector3.Dot(way, view.Forward)));
        _axis = axis;
        Turn(normal);
    }

    // From the last point on, the lines are drawn in another plane.
    private void Turn(Vector3 normal)
    {
        var leg = _legs[^1];
        var last = leg.Plane.ToWorld(leg.Last);
        var plane = SketchPlane.Through(last, normal);
        if (leg.Lines == 0)
        {
            _legs.RemoveAt(_legs.Count - 1);
        }

        _legs.Add(new Sketch(plane, plane.ToPlane(last), leg.View));
    }

    private bool Back()
    {
        _length.Clear();
        (_axis, _isAtStart) = (null, false);
        while (!_legs[^1].Back())
        {
            if (_legs.Count == 1)
            {
                return false;
            }

            _legs.RemoveAt(_legs.Count - 1);
        }

        return true;
    }

    private DrawingState Add(Sketch leg)
    {
        _length.Clear();
        if (leg.Add() && _axis != null)
        {
            // Up is one line. After it one goes on at that height.
            _axis = null;
            Turn(_normal);
        }

        return DrawingState.Going;
    }

    // Sets the point under the mouse and ends there.
    private DrawingState Set(Sketch leg)
    {
        IsClosed = Closes;
        _length.Clear();
        return _isAtStart || leg.Add() ? DrawingState.Done : DrawingState.Going;
    }

    private DrawingState End(bool isClosed)
    {
        IsClosed = isClosed;
        return DrawingState.Done;
    }
}
