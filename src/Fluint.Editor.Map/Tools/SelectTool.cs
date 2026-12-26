//
// SelectTool.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Editor.Map.Panels;
using Fluint.Editor.Map.Scene;
using Fluint.Editor.Map.Catching;
using Fluint.Layer.Ecs;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Tools;

/// <summary>Selects objects and moves, copies, stretches and turns them.</summary>
/// <remarks>
///     A press can still become anything. Only when the mouse has moved a few points is it a drag, and
///     <see cref="StartDrag" /> decides which one; until then a release is a click.
/// </remarks>
public sealed class SelectTool : IMapTool
{
    public const string ToolId = "select";

    public bool LeavesNotes(IMapContext context)
    {
        return true;
    }

    // Less movement than this between press and release, in points, is a shaky click and not a drag.
    internal const float DragThreshold = 4;

    private const float AngleStep = 15;

    // A press this many seconds after a click, and no more than this many points away, is the second half of a double click.
    private const double DoubleClick = 0.4;
    private const float DoubleClickReach = 8;

    private static readonly string[] Selection = ["@selection"];

    // What the last click was on, unless it was the second of two already.
    private StableId _clicked;
    private double _sinceClick = double.MaxValue;
    private bool _isSecondPress;
    // Whether that click went inside of a group. Another quick one is then the first of the next two.
    private bool _hasEntered;
    private readonly MoveCatch _catch = new();
    private Drag _drag;
    private Vector3 _grabPoint;
    private BoxHandle? _handle;
    private BoxHandle? _hotHandle;
    private GizmoPart? _hotPart;
    private bool _hotKnob;
    private bool _knob;
    private Vector2 _marqueeEnd;
    private Vector2 _lastClick = new(float.NaN, float.NaN);
    private List<MapHit> _pressHits = [];
    private Vector2 _pressPoint;
    private string _pressView = "";
    private GizmoPart? _part;

    // How the selection was when the drag began. Every move calculates from this, never from the move before.
    private LevelBounds _startBounds;
    private LevelSelection _startSelection = LevelSelection.Empty;
    private Vector3 _startPoint;

    // What the last move did, so that nothing is run again while the mouse stays in the same grid square.
    private object? _applied;
    private string _progress = "";

    // How far it had gone when the mouse began to count from _startPoint again, because somebody scrolled.
    private Vector3 _moved, _way;
    private float _turned;

    private enum Drag
    {
        None,
        Pressed,
        Move,
        Resize,
        Rotate,
        Marquee
    }

    public string Id => ToolId;

    public string Title => "Select";

    public PanelIcon Icon => Icons.Select;

    public Key Shortcut => Key.V;

    public int Order => 0;

    public string Hint(IMapContext context)
    {
        var keys = MapKeys.Of(context);
        var cancel = keys.NameOf(MapKeys.Cancel);
        return _drag switch
        {
            Drag.Move => $"Scroll: step by step   Shift: one direction only   Alt: leave a copy   {MapKeys.Command}: no snapping   {cancel}: put it back",
            Drag.Resize => $"{MapKeys.Command}: no snapping   {cancel}: put it back",
            Drag.Rotate => $"Scroll: step by step, with Shift by 1°   Steps of 15°   {MapKeys.Command}: any angle   {cancel}: put it back",
            Drag.Marquee => "To the right: what is completely inside   To the left: everything it touches",
            _ when Inside(context) is { } inside && context.Session.Selection.Objects.IsEmpty =>
                $"Inside of {inside.Name}   Click or drag a box to select in it   {keys.NameOf(MapKeys.SelectNothing)} or a click beside it: one step out",
            _ when context.Session.Selection.Objects.IsEmpty => "Click or drag a box to select   Shift: add or remove   Double click: go inside of a group",
            _ when context is MapController { Actions.SelectedPrefab: not null } => $"{ByKey()}   Double click: open the prefab, to change all copies",
            _ when Selected(context) is { Kind: LevelObjectKind.Group } => $"{ByKey()}   Double click: go inside, to select one item   Alt+click: only that one",
            _ when Selected(context) is { Kind: LevelObjectKind.Repeat } => $"{ByKey()}   {keys.NameOf(MapKeys.Counts)}: how many   Drag a round or square handle: how far apart   Double click: go inside, to change the first and with it all others",
            _ when Inside(context) is { Kind: LevelObjectKind.Living } thing => $"Inside of {thing.Name}   Click: choose a piece   {keys.NameOf(MapKeys.SelectNothing)} or a click beside it: out",
            _ when Selected(context) is { Kind: LevelObjectKind.Living } => $"{ByKey()}   Double click: go inside, to choose one piece",
            _ when Inside(context) is { } inside => $"{ByKey()}   {keys.NameOf(MapKeys.SelectNothing)} or a click beside it: out of {inside.Name}",
            _ => context.View.IsFlat
                ? $"{ByKey()}   Drag to move   Alt+drag: copy   Arrow keys: one grid step   Click again: what is underneath"
                : $"{ByKey()}   Drag the selection along the ground   Click again: what is behind"
        };

        string ByKey()
        {
            return $"{keys.NameOf(MapKeys.Move)} move, {keys.NameOf(MapKeys.Rotate)} rotate, {keys.NameOf(MapKeys.Scale)} scale";
        }

        static SceneObject? Inside(IMapContext context)
        {
            return (context as MapController)?.Inside.Current;
        }

        static SceneObject? Selected(IMapContext context)
        {
            return context is MapController map && map.Session.Selection.Objects is [var only] ? map.Scene.Find(only) : null;
        }
    }

    public void Update(IMapContext context, InputFrame input)
    {
        _sinceClick += input.Time;
        if (_drag == Drag.None)
        {
            Hover(context, input);
            if (context.HasPointer && input.IsMouseButtonJustPressed(MouseButton.Left))
            {
                Press(context, input.Pointer);
                input.ConsumeMouse();
            }

            return;
        }

        if (MapKeys.Of(context).IsPressed(input, MapKeys.Cancel, true))
        {
            Cancel(context);
            input.ConsumeAll();
            return;
        }

        // The hand shakes more in a double click, and that must not move anything.
        if (_drag == Drag.Pressed && Vector2.Distance(input.Pointer, _pressPoint) >= (_isSecondPress ? DoubleClickReach : DragThreshold))
        {
            StartDrag(context, input);
        }

        switch (_drag)
        {
            case Drag.Move:
                Move(context, input);
                break;
            case Drag.Resize:
                Resize(context, input.Pointer);
                break;
            case Drag.Rotate:
                Rotate(context, input);
                break;
            case Drag.Marquee:
                _marqueeEnd = input.Pointer;
                break;
        }

        if (_drag != Drag.None && !input.Raw.IsMouseButtonHeld(MouseButton.Left))
        {
            Release(context, input);
        }

        input.ConsumeMouse();
    }

    public void Draw(IMapContext context, IMapPainter painter)
    {
        if (_drag == Drag.Marquee)
        {
            if (painter.View.Id == _pressView)
            {
                painter.Rectangle(_pressPoint, _marqueeEnd, ThemeColor.Accent, _marqueeEnd.X < _pressPoint.X);
            }

            return;
        }

        if (BoundsFor(context) is not { } box)
        {
            return;
        }

        var isHere = painter.View.Id == context.View.Id;
        if (painter.View.IsFlat)
        {
            var (min, max) = BoxHandles.Rectangle(painter.View, box);
            painter.Rectangle(min, max, ThemeColor.Accent, true);
            if (_drag is Drag.None or Drag.Pressed or Drag.Resize && HasSize(painter.View, box))
            {
                BoxHandles.Draw(painter, box, isHere ? _handle ?? _hotHandle : null, ThemeColor.Accent);
            }

            if (_drag is Drag.None or Drag.Pressed or Drag.Rotate)
            {
                var knob = Knob(painter.View, box);
                painter.Line(new Vector2(knob.X, min.Y), knob, ThemeColor.Accent, 1);
                painter.Handle(knob, ThemeColor.Accent, isHere && (_knob || _hotKnob), true);
            }
        }
        else if (_drag is Drag.None or Drag.Pressed || (_part != null && isHere))
        {
            SpatialGizmo.Draw(painter, box, context.State.Gizmo, isHere ? _part ?? _hotPart : null);
        }

        if (_drag is Drag.Resize)
        {
            Dimensions.Draw(painter, box, ThemeColor.Accent);
        }
        else if (_drag is Drag.Move or Drag.Rotate && isHere && _progress.Length > 0)
        {
            var at = painter.View.IsFlat
                ? BoxHandles.Rectangle(painter.View, box).Max + new Vector2(0, 20)
                : painter.View.ToScreen(box.Center) + new Vector2(0, 110);
            painter.Label(at, _progress, ThemeColor.Accent);
        }
    }

    public bool TakesScroll(IMapContext context)
    {
        return _drag is Drag.Move or Drag.Rotate;
    }

    public StableId? Carried(IMapContext context)
    {
        return _drag == Drag.Move && _part == null && _startSelection.Objects is [var only] ? only : null;
    }

    public void Cancel(IMapContext context)
    {
        if (context.Session.History.Transaction != null && _drag is Drag.Move or Drag.Resize or Drag.Rotate)
        {
            context.Editor.Rollback(context.Session);
            context.Session.Selection = _startSelection;
        }

        Stop();
    }

    private void Stop()
    {
        _drag = Drag.None;
        (_handle, _part, _knob, _applied, _progress) = (null, null, false, null, "");
    }

    // ---------------------------------------------------------------------------------------------------------
    // Hovering and clicking
    // ---------------------------------------------------------------------------------------------------------

    // Where the handles are. Whoever drives the selection needs none.
    private static LevelBounds? BoundsFor(IMapContext context)
    {
        return context.State.Follow is { Drives: true } follow && follow.Document == context.Document ? null : context.SelectionBounds;
    }

    private void Hover(IMapContext context, InputFrame input)
    {
        (_hotHandle, _hotKnob, _hotPart) = (null, false, null);
        if (!context.HasPointer || !input.MouseAvailable)
        {
            return;
        }

        if (BoundsFor(context) is { } box)
        {
            if (context.View.IsFlat)
            {
                _hotHandle = HasSize(context.View, box) ? BoxHandles.At(context.View, box, input.Pointer) : null;
                _hotKnob = _hotHandle == null && Vector2.Distance(Knob(context.View, box), input.Pointer) <= 8;
            }
            else
            {
                _hotPart = SpatialGizmo.At(context.View, box, context.State.Gizmo, input.Pointer);
            }
        }

        if (_hotHandle == null && !_hotKnob && _hotPart == null)
        {
            context.Hovered = Choices(context, context.Pick(input.Pointer), input.Raw.IsAltHeld()).FirstOrDefault();
        }
    }

    private void Press(IMapContext context, Vector2 pointer)
    {
        _drag = Drag.Pressed;
        _pressPoint = _marqueeEnd = pointer;
        if (_pressView != context.View.Id)
        {
            _lastClick = new Vector2(float.NaN, float.NaN); // The same place in another view is another place.
        }

        _pressView = context.View.Id;
        _isSecondPress = _sinceClick <= DoubleClick && Vector2.Distance(_lastClick, pointer) <= DoubleClickReach;
        _pressHits = [.. context.Pick(pointer)];
        (_handle, _knob, _part) = (_hotHandle, _hotKnob, _hotPart);
    }

    private void Click(IMapContext context, InputFrame input)
    {
        var (session, map) = (context.Session, context as MapController);
        var choices = Choices(context, _pressHits, input.Raw.IsAltHeld());
        var adds = input.Raw.IsShiftHeld() || input.Raw.IsCommandHeld();
        if (choices.Count == 0)
        {
            if (!adds && _handle == null && _part == null && map?.Inside.GoOut() != true)
            {
                session.Selection = LevelSelection.Empty;
            }

            return;
        }

        var selected = session.Selection.Objects;
        var choice = choices[0];

        // A second click at the same place means "not that one, the one under it".
        var samePlace = Vector2.Distance(_lastClick, _pressPoint) < DragThreshold && !(_hasEntered && _isSecondPress);
        var isSecond = _isSecondPress && !adds && !_hasEntered;
        (_sinceClick, _hasEntered) = (0, false);
        if (isSecond && map != null && choices.Contains(_clicked))
        {
            if (map.Actions.PrefabOf(_clicked) != null)
            {
                session.Selection = LevelSelection.Of(_clicked);
                (_clicked, _lastClick) = (StableId.None, new Vector2(float.NaN, float.NaN));
                map.Actions.OpenPrefab();
                return;
            }

            if (map.Inside.Enter(_clicked, _pressHits))
            {
                (_clicked, _lastClick, _hasEntered) = (StableId.None, _pressPoint, true);
                return;
            }
        }

        _clicked = isSecond || adds ? StableId.None : samePlace && selected.Length == 1 && choices.Contains(selected[0]) ? selected[0] : choice;
        if (samePlace && !adds && selected.Length == 1 && choices.IndexOf(selected[0]) is >= 0 and var current)
        {
            choice = choices[(current + 1) % choices.Count];
        }

        _lastClick = _pressPoint;
        if (map != null)
        {
            // A piece is no object that could be selected, so Details offers what can be done with it.
            map.Desk.Show(SelectionDesk.Level); // Also when it was selected before.
            map.Desk.Place = PlaceOf(context, _pressHits.Find(hit => Choices(context, [hit], input.Raw.IsAltHeld()).Contains(choice)));
            map.Piece = !adds && (input.Raw.IsAltHeld() || map.Inside.Current?.Kind == LevelObjectKind.Living) && _pressHits.Find(hit => hit.Id == choice) is { Piece: { } piece } ? (choice, piece) : null;
        }

        session.Selection = !adds ? LevelSelection.Of(choice)
            : selected.Contains(choice) ? LevelSelection.Of(selected.Where(id => id != choice))
            : LevelSelection.Of([.. selected, choice]);
    }

    /// <summary>Where a click was. How far away that is cannot be seen in a flat view, so it is taken as the middle of the thing.</summary>
    private static Vector3? PlaceOf(IMapContext context, MapHit hit)
    {
        if (hit.Id.IsNone || !context.View.IsFlat || !context.Document.Registry.TryGetEntity(hit.Id, out var entity) || context.Document.BoundsOf(entity) is not { } bounds)
        {
            return hit.Id.IsNone ? null : hit.Point;
        }

        var (point, middle) = (hit.Point, bounds.Center);
        return context.View.Depth switch
        {
            LevelAxis.X => new Vector3(middle.X, point.Y, point.Z),
            LevelAxis.Y => new Vector3(point.X, middle.Y, point.Z),
            _ => new Vector3(point.X, point.Y, middle.Z)
        };
    }

    /// <summary>What a click can select: the groups that the objects are in, inside of a group what is directly in it, or with Alt the objects themselves.</summary>
    internal static List<StableId> Choices(IMapContext context, IReadOnlyList<MapHit> hits, bool parts)
    {
        return context is MapController map ? map.Inside.Choices(hits, parts)
            : hits.Select(hit => parts ? hit.Id : context.RootOf(hit.Id)).Distinct().ToList();
    }

    // ---------------------------------------------------------------------------------------------------------
    // Dragging
    // ---------------------------------------------------------------------------------------------------------

    private void StartDrag(IMapContext context, InputFrame input)
    {
        var session = context.Session;
        var bounds = context.SelectionBounds;
        (_lastClick, _sinceClick, _hasEntered) = (new Vector2(float.NaN, float.NaN), double.MaxValue, false);
        if (bounds is { } box && (_handle != null || _part is { Mode: MapGizmo.Resize }))
        {
            Begin(context, Drag.Resize, "resize", box);
            return;
        }

        if (bounds is { } turned && (_knob || _part is { Mode: MapGizmo.Rotate }))
        {
            Begin(context, Drag.Rotate, "rotate", turned);
            return;
        }

        if (_part is { Mode: MapGizmo.Move } && bounds is { } pulled)
        {
            Begin(context, Drag.Move, input.Raw.IsAltHeld() ? "duplicate" : "move", pulled);
            return;
        }

        // On something selected: move it. On the line of something else in a flat view: select that and move it.
        var selected = session.Selection.Objects;
        var parts = input.Raw.IsAltHeld();
        var inside = (context as MapController)?.Inside;
        var hits = inside?.Own(_pressHits) ?? _pressHits;
        var grabbed = hits.FirstOrDefault(hit => selected.Contains(hit.Id) || selected.Contains(context.RootOf(hit.Id)) || selected.Intersect(inside?.Around(hit.Id) ?? []).Any());
        if (grabbed == default && hits is [{ OnLine: true } first, ..] && !input.Raw.IsShiftHeld())
        {
            grabbed = first;
            session.Selection = LevelSelection.Of(Choices(context, [first], false));
        }

        if (grabbed != default && context.SelectionBounds is { } moved)
        {
            _grabPoint = grabbed.Point;
            Begin(context, Drag.Move, parts ? "duplicate" : "move", moved);
            return;
        }

        _drag = Drag.Marquee;
    }

    private void Begin(IMapContext context, Drag drag, string label, LevelBounds box)
    {
        _drag = drag;
        _startBounds = box;
        _startSelection = context.Session.Selection;
        _applied = null;
        (_moved, _way, _turned) = (Vector3.Zero, Vector3.Zero, 0);
        var ray = context.View.RayAt(_pressPoint);
        _startPoint = context.View.IsFlat ? context.View.ToWorld(_pressPoint)
            : _part is { Mode: MapGizmo.Move or MapGizmo.Resize } part ? AxisPoint(ray, box, part.Axis) ?? box.Center
            : _part is { Mode: MapGizmo.Rotate } ring ? SpatialGizmo.InPlane(ray, box.Center, Axis(ring.Axis)) ?? box.Center
            : _grabPoint;
        if (drag == Drag.Move && context is MapController map)
        {
            _catch.Begin(map, _pressPoint, _part == null);
        }

        if (!DragStart.Begin(context, label))
        {
            Stop();
        }
    }

    private void Move(IMapContext context, InputFrame input)
    {
        if (DragVector(context, input.Pointer) is not { } by)
        {
            return;
        }

        var (since, free) = (_moved, _part is { } only ? Axis(only.Axis) : context.View.IsFlat ? Vector3.One - Axis((int)context.View.Depth) : new Vector3(1, 0, 1));
        if (_part == null && input.Raw.IsShiftHeld())
        {
            // Along the longer of the two directions only.
            var all = since + by;
            var largest = Enumerable.Range(0, 3).MaxBy(axis => Math.Abs(all[axis]));
            (by, since, free) = (Axis(largest) * by[largest], Axis(largest) * since[largest], Axis(largest));
        }

        var further = Snapping.SnapMove(new LevelBounds(_startBounds.Min + since, _startBounds.Max + since), by, context.GridStep);
        if (context.Scroll == 0 && context is MapController map && _catch.Find(map, input.Pointer, since + by, since + further, free) is { } caught)
        {
            further = caught - since;
        }

        by = since + further;
        _way = further != Vector3.Zero && by != Vector3.Zero ? Vector3.Normalize(by) : _way;
        if (context.Scroll != 0)
        {
            // Shift already means "one direction only" here, so there are no finer steps.
            _way = _way != Vector3.Zero ? _way : _part is { } arrow ? Axis(arrow.Axis) : context.View.IsFlat ? context.View.Right : Vector3.UnitX;
            by = Snapping.ScrollMove(_startBounds, by, _way, Snapping.ScrollStep(context, false), context.Scroll);
            _startPoint += DragVector(context, input.Pointer) ?? Vector3.Zero;
            _moved = by;
            _catch.CountFrom(input.Pointer);
        }

        var copies = input.Raw.IsAltHeld();
        if (!Again(context, (by, copies)))
        {
            return;
        }

        _progress = string.Join("   ", Enumerable.Range(0, 3).Where(axis => by[axis] != 0)
            .Select(axis => $"{"xyz"[axis]} {(by[axis] > 0 ? "+" : "")}{Snapping.Metres(by[axis])}"));
        if (by == Vector3.Zero)
        {
            return;
        }

        if (!copies)
        {
            Check(context, context.Execute(new TranslateRequest { Objects = Selection, By = by }));
            return;
        }

        if (Check(context, context.ExecuteJson(LevelJson.Serialize(new { op = "duplicate", objects = Selection, offset = by }))) is { } made)
        {
            context.Session.Selection = Outermost(context, made);
        }
    }

    private void Resize(IMapContext context, Vector2 pointer)
    {
        if (DragVector(context, pointer) is not { } by)
        {
            return;
        }

        var except = (context as MapController)?.OthersThanSelection() ?? new CatchOptions();
        var box = _handle is { } handle
            ? BoxHandles.Drag(context, _startBounds, handle, by, pointer, _pressPoint, except)
            : BoxHandles.Pull(context, _startBounds, _part!.Value.Axis, _part.Value.Sign, by[_part.Value.Axis], pointer, _pressPoint, except);
        if (Again(context, box) && box != _startBounds)
        {
            Check(context, context.Execute(new ResizeRequest { Objects = Selection, Min = box.Min, Max = box.Max }));
        }
    }

    private void Rotate(IMapContext context, InputFrame input)
    {
        var axis = _part?.Axis ?? (int)context.View.Depth;
        var pivot = _startBounds.Center;
        var now = context.View.IsFlat
            ? context.View.ToWorld(input.Pointer)
            : SpatialGizmo.InPlane(context.View.RayAt(input.Pointer), pivot, Axis(axis));
        if (now is not { } point)
        {
            return;
        }

        // Only directions in the plane that is turned count; in a flat view the depth of the two points is arbitrary.
        var (from, to) = (_startPoint - pivot, point - pivot);
        from[axis] = to[axis] = 0;
        var degrees = SpatialGizmo.Angle(from, to, Axis(axis));
        degrees = _turned + MathF.Round(context.GridStep > 0 ? MathF.Round(degrees / AngleStep) * AngleStep : degrees, 1);
        if (context.Scroll != 0)
        {
            // Up is counter-clockwise on the screen, whichever way the axis points.
            var toViewer = context.View.IsFlat ? -context.View.Forward : context.View.Camera.Position - pivot;
            var steps = toViewer[axis] >= 0 ? context.Scroll : -context.Scroll;
            _turned = degrees = Snapping.Next(degrees, 0, input.Raw.IsShiftHeld() ? 1 : AngleStep, steps);
            _startPoint = point;
        }

        if (!Again(context, degrees))
        {
            return;
        }

        _progress = $"{degrees:0.#}°";
        if (degrees != 0)
        {
            Check(context, context.Execute(new RotateRequest
                { Objects = Selection, Axis = (LevelAxis)axis, Degrees = degrees, Pivot = pivot }));
        }
    }

    private void Release(IMapContext context, InputFrame input)
    {
        var drag = _drag;
        switch (drag)
        {
            case Drag.Pressed when !_knob:
                // Also on a handle: they cover the object they belong to, and what is under it.
                Click(context, input);
                break;
            case Drag.Marquee:
                SelectInside(context, input);
                break;
            case Drag.Move or Drag.Resize or Drag.Rotate:
                context.Editor.Commit(context.Session);
                break;
        }

        Stop();
    }

    private void SelectInside(IMapContext context, InputFrame input)
    {
        var whole = input.Pointer.X >= _pressPoint.X;
        var hits = context.PickInside(_pressPoint, input.Pointer, whole).Select(id => new MapHit(id, default, false)).ToList();
        var found = Choices(context, (context as MapController)?.Inside.Own(hits) ?? hits, input.Raw.IsAltHeld());
        context.Session.Selection = input.Raw.IsShiftHeld()
            ? LevelSelection.Of(context.Session.Selection.Objects.Union(found))
            : LevelSelection.Of(found);
    }

    /// <summary>How far the mouse has moved what it holds, in the world. Null when that cannot be told.</summary>
    private Vector3? DragVector(IMapContext context, Vector2 pointer)
    {
        if (context.View.IsFlat)
        {
            return context.View.ToWorld(pointer) - _startPoint;
        }

        var ray = context.View.RayAt(pointer);
        if (_part is { } part)
        {
            return AxisPoint(ray, _startBounds, part.Axis) - _startPoint;
        }

        return SpatialGizmo.InPlane(ray, _startPoint, Axis(1)) is { } onGround
            ? (onGround - _startPoint) * new Vector3(1, 0, 1)
            : null;
    }

    /// <summary>
    ///     Puts everything back to how the drag began, unless this position was applied already. Then the operation can run
    ///     on the original again, and rounding errors never add up.
    /// </summary>
    private bool Again(IMapContext context, object position)
    {
        if (position.Equals(_applied))
        {
            return false;
        }

        _applied = position;
        context.Editor.Rollback(context.Session, true);
        context.Session.Selection = _startSelection;
        return true;
    }

    // Somebody else may have deleted what is being dragged. Then the drag is over, with the reason in the line at the bottom.
    private EditResult? Check(IMapContext context, EditResult? result)
    {
        if (result == null)
        {
            Cancel(context);
        }

        return result;
    }

    /// <summary>The new objects, without those that are inside another new one.</summary>
    internal static LevelSelection Outermost(IMapContext context, EditResult result)
    {
        return Outermost(context, result.Created.Select(info => info.Id));
    }

    internal static LevelSelection Outermost(IMapContext context, IEnumerable<StableId> objects)
    {
        var made = objects.ToHashSet();
        var document = context.Document;
        return LevelSelection.Of(made.Where(id => document.Registry.TryGetEntity(id, out var entity)
                                                  && (document.GroupOf(entity) is not { } group || !made.Contains(document.IdOf(group)))).Order());
    }

    private static Vector3? AxisPoint(MapRay ray, LevelBounds box, int axis)
    {
        return SpatialGizmo.AlongAxis(ray, box.Center, axis) is { } distance ? box.Center + Axis(axis) * distance : null;
    }

    private static Vector3 Axis(int axis)
    {
        return ((LevelAxis)axis).ToVector();
    }

    private static Vector2 Knob(MapView view, LevelBounds box)
    {
        var (min, max) = BoxHandles.Rectangle(view, box);
        return new Vector2((min.X + max.X) * 0.5f, min.Y - 24);
    }

    // A light or a spawn point is a point: it can be moved, but there is nothing to stretch.
    private static bool HasSize(MapView view, LevelBounds box)
    {
        return box.Size[(int)view.Across] > 0 || box.Size[(int)view.Along] > 0;
    }
}
