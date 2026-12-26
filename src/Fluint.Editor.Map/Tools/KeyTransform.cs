//
// KeyTransform.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Fluint.Editor.Map.Catching;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Tools;

/// <summary>
///     Moves, turns or scales the selection the way Blender does with G, R and S: one key, and it follows the mouse with no
///     button held, until a click or Enter. Any other operation with one number can do the same, see <see cref="MapAmount" />.
///     It works whichever tool is active, and has all input while it runs.
/// </summary>
/// <remarks>
///     Like a drag it is one transaction, and every position is calculated from how the selection was at the start. When
///     somebody else changes the selected objects in the middle, it stops, and their version stays.
/// </remarks>
public sealed class KeyTransform(ILocalizationManager? texts = null)
{
    private const float AngleStep = 15;

    // For scaling: with the mouse closer to the middle than this at the start, in points, a small movement would do too much.
    private const float LeastReach = 40;

    // With Shift, scrolling turns by this many degrees and scales by this much. Without it, by AngleStep and FactorStep.
    private const float FineAngle = 1, FactorStep = 0.1f, FineFactor = 0.01f;

    private readonly TypedNumber _typed = new();
    private readonly MoveCatch _catch = new();

    // What follows the mouse instead of the selection as a whole, or null.
    private MapAmount? _amount;
    private float _angle;
    private object? _applied;
    private int? _axis;
    private LevelBounds _box;
    private Vector3? _grabbed;
    private Vector2 _last;
    private MapGizmo _mode;
    private string _progress = "";
    private bool _isRefused;

    // The hand was somewhere else and counts from where it comes back.
    private bool _isHeldOn;

    // The mouse cannot show the amount in this view, see MapAmount.Start.
    private bool _isUnseen;
    private Vector3 _onGround;

    // What the last frame made of the mouse or the number.
    private (Vector3 By, float Number) _now;

    // What was there when the mouse began to count from _start: after scrolling, and after the view was moved.
    private (Vector3 By, float Number) _since;
    private LevelCamera _camera;
    private Vector3 _way;
    private Vector2 _outwards;
    private Vector2 _size;
    private LevelSelection? _selected;
    private long _revision;
    private Vector2 _start;

    public bool IsRunning
    {
        get;
        private set;
    }

    /// <summary>Whether it has a number that scrolling and digits can say, besides how far.</summary>
    public bool HasCounts => _amount?.Counts != null;

    /// <inheritdoc cref="IMapTool.LeavesView" />
    public bool LeavesView => _grabbed == null && _amount is not { IsDrag: true };

    /// <summary>The view it began in. The mouse counts there, wherever it goes.</summary>
    public string View
    {
        get;
        private set;
    } = "";

    public string Hint(IMapContext context)
    {
        var keys = MapKeys.Of(context);
        return _amount?.Counts is { IsOn: true } counts
            ? $"{counts.Hint(context)}   " + texts.Text("follow.hint.end", "Click or {0}: done   Right click or {1}: take it back", keys.NameOf(MapKeys.Build), keys.NameOf(MapKeys.Cancel))
            : _amount?.Hint is { } hint
            ? $"{hint}   {(_amount.Counts is { } off ? off.Hint(context) + "   " : "")}" + texts.Text("follow.hint.keys", "Shift: finer   {0}: no snapping   Click or {1}: done   Right click or {2}: take it back",
                MapKeys.Command, keys.NameOf(MapKeys.Build), keys.NameOf(MapKeys.Cancel))
            : _amount != null
            ? texts.Text("follow.hint.amount", "Scroll: more or less, with Shift finer   Digits: exact amount, - for the other way   {0}: no snapping   Click or {1}: done   Right click or {2}: take it back",
                MapKeys.Command, keys.NameOf(MapKeys.Build), keys.NameOf(MapKeys.Cancel))
            : _grabbed != null
            ? $"{keys.NameOf(MapKeys.AxisX)}, {keys.NameOf(MapKeys.AxisY)}, {keys.NameOf(MapKeys.AxisZ)}: one axis   Scroll: step by step, with Shift finer   {MapKeys.Command}: no snapping   {keys.NameOf(MapKeys.Cancel)}: put it back"
            : $"{keys.NameOf(MapKeys.AxisX)}, {keys.NameOf(MapKeys.AxisY)}, {keys.NameOf(MapKeys.AxisZ)}: one axis   Scroll: step by step, with Shift finer   Digits: exact amount   "
               + $"{MapKeys.Command}: no snapping   Click or {keys.NameOf(MapKeys.Build)}: done   Right click or {keys.NameOf(MapKeys.Cancel)}: put it back";
    }

    /// <summary>What its keys do meanwhile. It has all of them.</summary>
    internal IReadOnlyList<PanelAction> ActionsOf(IMapContext context)
    {
        List<PanelAction> all = [ToolKeys.GiveUp(context, texts, texts.Text("now.escape.doing", "Put it back")), ToolKeys.Done(context, texts)];
        if (_amount == null)
        {
            all.AddRange(ToolKeys.Along(context, texts));
        }

        if (HasCounts)
        {
            all.Add(ToolKeys.Counts(context, texts));
        }

        all.AddRange(_amount?.Counts is { IsOn: true } counts ? counts.ActionsOf(context)
            : _typed.Actions(texts, texts.Text("now.amount", "Exact amount"), texts.Text("now.amount.short", "Amount")));
        return all;
    }

    /// <summary>What it has on the wheel meanwhile.</summary>
    internal IReadOnlyList<WheelSlice> WheelOf(IMapContext context)
    {
        var slices = new List<WheelSlice>
        {
            WheelWords.Done(texts, () => End(context)),
            new("put_back", texts.Text("wheel.put_back", "Put back"), Key.Z, () => Cancel(context)) { Place = WheelPlace.UpLeft, Action = MapKeys.Cancel }
        };
        if (_amount == null)
        {
            slices.AddRange(WheelWords.Direction(texts, _axis, axis => _axis = _axis == axis ? null : axis));
        }
        else if (_amount.Counts is { } counts)
        {
            slices.Add(WheelWords.Count(texts));
            slices.AddRange(counts.WheelOf(context, WheelWords.CountId));
        }

        return slices;
    }

    /// <summary>Starts, if there is something selected.</summary>
    /// <param name="context">The editor.</param>
    /// <param name="mode">What to do; <see cref="MapGizmo.Resize" /> means to scale around the middle.</param>
    /// <param name="pointer">Where the mouse is in the view.</param>
    /// <param name="grabbed">For a drag: what the mouse holds. It then ends when the button is released.</param>
    /// <param name="axis">Only along or around this axis.</param>
    public void Begin(IMapContext context, MapGizmo mode, Vector2 pointer, Vector3? grabbed = null, int? axis = null)
    {
        if (IsRunning || context.SelectionBounds is not { } box)
        {
            return;
        }

        if (WhyNot(context, mode) is { } problem)
        {
            context.Say(problem);
            return;
        }

        var what = context.Session.Selection.Editing is { } kind ? $" {kind.ToString().ToLowerInvariant()}" : "";
        if (Start(context, mode switch { MapGizmo.Move => "move", MapGizmo.Rotate => "rotate", _ => "scale" } + what, box, pointer))
        {
            (_mode, _axis, _grabbed) = (mode, axis, grabbed);
            _now.Number = _since.Number = mode == MapGizmo.Resize ? 1 : 0;
            if (mode == MapGizmo.Move && context is MapController map)
            {
                _catch.Begin(map, pointer, axis == null);
            }
        }
    }

    /// <summary>Why the selection cannot be turned or scaled, or null when it can.</summary>
    public string? WhyNot(IMapContext context, MapGizmo mode)
    {
        // An object that is only a point still looks somewhere, so it can be turned. A corner cannot.
        var isPoint = context.SelectionBounds is { } box && box.Size.Length() <= 0;
        return !isPoint ? null
            : mode == MapGizmo.Resize ? texts.Text("follow.point.scale", "This is only a point, so there is nothing to scale.")
            : mode == MapGizmo.Rotate && context.Session.Selection.Editing != null ? texts.Text("follow.point.turn", "This is only a point, so there is nothing to turn.")
            : null;
    }

    /// <summary>Starts with one number of an operation instead of the selection as a whole. See <see cref="IMapContext.BeginAmount" />.</summary>
    public void Begin(IMapContext context, MapAmount amount, Vector2 pointer)
    {
        if (!IsRunning && Start(context, amount.Label, context.SelectionBounds ?? new LevelBounds(amount.Origin, amount.Origin), pointer))
        {
            _amount = amount;
            if (amount is { Start: { } start, Along: { } along } && Along(context.View, amount.Origin, along, Vector2.Zero) == null)
            {
                (_isUnseen, _now.Number, _since.Number) = (true, Limited(amount, start), Limited(amount, start));
            }
        }
    }

    private bool Start(IMapContext context, string label, LevelBounds box, Vector2 pointer)
    {
        if (!DragStart.Begin(context, label))
        {
            return false;
        }

        context.Say(""); // So that the line at the bottom shows the keys.
        (IsRunning, View, _mode, _box) = (true, context.View.Id, MapGizmo.Move, box);
        (_start, _last, _angle, _axis, _progress, _applied) = (pointer, pointer, 0, null, "", null);
        (_now, _way, _outwards, _camera) = ((Vector3.Zero, 0), Vector3.Zero, Vector2.Zero, context.View.Camera);
        _since = _now;
        _typed.Clear();
        (_amount, _grabbed, _onGround, _isRefused) = (null, null, Vector3.Zero, false);
        (_isUnseen, _isHeldOn) = (false, false);
        _selected = context.Session.Selection;
        _revision = context.Document.Revision;
        return true;
    }

    public void Update(IMapContext context, InputFrame input)
    {
        if (!input.KeyboardAvailable)
        {
            return; // A dialog is open.
        }

        var keys = MapKeys.Of(context);
        if (keys.IsPressed(input, MapKeys.Cancel, true) || input.IsMouseButtonJustPressed(MouseButton.Right))
        {
            Cancel(context);
            input.ConsumeAll();
            return;
        }

        // Moving the view moves nothing else, and neither does a hand that was on the wheel. The mouse counts on from what is there.
        if (context.View.Camera != _camera || _isHeldOn)
        {
            _isHeldOn = false;
            _camera = context.View.Camera;
            CountFrom(input.Pointer);
        }

        foreach (var (action, axis) in ((string, int)[])[(MapKeys.AxisX, 0), (MapKeys.AxisY, 1), (MapKeys.AxisZ, 2)])
        {
            if (_amount == null && keys.IsPressed(input, action, true))
            {
                _axis = _axis == axis ? null : axis;
            }
        }

        // The number that was typed stays while something else is counted.
        var counts = _amount?.Counts;
        counts?.Update(context, input);
        if (counts?.IsOn != true)
        {
            _typed.Take(input);
            if (context.Scroll != 0)
            {
                Scroll(context, input);
            }
        }

        Apply(context, input.Pointer);
        if (IsRunning && (keys.IsPressed(input, MapKeys.Build, true)
                          || (LeavesView ? input.IsMouseButtonJustPressed(MouseButton.Left) : !input.Raw.IsMouseButtonHeld(MouseButton.Left))))
        {
            End(context);
        }

        input.ConsumeAll();
    }

    private void End(IMapContext context)
    {
        IsRunning = false;
        context.Editor.Commit(context.Session);
    }

    public void Draw(IMapContext context, IMapPainter painter)
    {
        if ((context.SelectionBounds ?? (_amount == null ? null : _box)) is not { } box)
        {
            return;
        }

        // In Edit mode what is picked is marked by itself.
        if (painter.View.IsFlat && context.SelectionBounds != null && context.Session.Selection.Editing == null)
        {
            var (min, max) = BoxHandles.Rectangle(painter.View, box);
            painter.Rectangle(min, max, ThemeColor.Accent, true);
        }

        if (_mode == MapGizmo.Resize)
        {
            Dimensions.Draw(painter, box, ThemeColor.Accent);
        }

        foreach (var (from, to) in _amount?.Lines ?? [])
        {
            painter.Line(from, to, ThemeColor.Accent, 2);
        }

        _amount?.Counts?.Draw(context, painter);
        if (painter.View.Id == View && _amount?.Counts is not { IsOn: true })
        {
            var at = _amount != null ? _last + new Vector2(0, 34) : painter.View.IsFlat
                ? BoxHandles.Rectangle(painter.View, box).Max + new Vector2(0, 42)
                : painter.View.ToScreen(box.Center) + new Vector2(0, 110);
            painter.Label(at, _progress, _axis is { } axis ? SpatialGizmo.ColorOf(axis) : ThemeColor.Accent);
        }
    }

    /// <summary>Puts everything back. Does nothing when it is not running.</summary>
    public void Cancel(IMapContext context)
    {
        if (!IsRunning)
        {
            return;
        }

        IsRunning = false;
        if (context.Editor.Rollback(context.Session).Warnings is [var kept, ..])
        {
            context.Say(kept, true);
        }

        // What was picked could be gone meanwhile, as an edge that is rounded.
        if (_selected is { Editing: not null } before)
        {
            context.Session.Selection = before;
        }
    }

    /// <summary>The hand was busy with something else, such as the wheel. What there is stays, and the mouse counts from where it comes back.</summary>
    internal void GoOn()
    {
        _isHeldOn = IsRunning;
    }

    /// <summary>From here on the mouse adds to what is there now.</summary>
    private void CountFrom(Vector2 pointer)
    {
        var moved = pointer - _start;
        _outwards = moved.Length() > 1 ? Vector2.Normalize(moved) : _outwards;
        (_since, _start, _angle, _onGround) = (_now, pointer, 0, Vector3.Zero);
        _catch.CountFrom(pointer);
        if (_grabbed is { } held)
        {
            _grabbed = SpatialGizmo.InPlane(new MapView(_camera.View ?? LevelView.Perspective, _camera, _size).RayAt(pointer), held, Vector3.UnitY) ?? held;
        }
    }

    /// <summary>Goes to the next neat numbers. The mouse counts from there, so a hand that shakes does not undo it.</summary>
    private void Scroll(IMapContext context, InputFrame input)
    {
        var (steps, isFine) = (context.Scroll, input.Raw.IsShiftHeld());
        var step = Snapping.ScrollStep(context, isFine);
        _typed.Clear();
        CountFrom(input.Pointer);
        switch (_mode)
        {
            case var _ when _amount is { } amount:
                _since.Number = Limited(amount, Snapping.Next(_since.Number, OffsetOf(amount), step, steps));
                break;
            case MapGizmo.Move:
                if (_axis is { } axis)
                {
                    _way = ((LevelAxis)axis).ToVector() * (_way[axis] < 0 ? -1 : 1);
                    _since.By *= ((LevelAxis)axis).ToVector();
                }
                else if (_way == Vector3.Zero)
                {
                    // Not moved yet: where a typed number goes.
                    _way = context.View.IsFlat ? context.View.Right : Vector3.UnitX;
                }

                _since.By = Snapping.ScrollMove(_box, _since.By, _way, step, steps);
                break;
            case MapGizmo.Rotate:
                _since.Number = Snapping.Next(_since.Number, 0, isFine ? FineAngle : AngleStep, SignOfTurn(context.View) * steps);
                break;
            default:
                var part = isFine ? FineFactor : FactorStep;
                _since.Number = Math.Max(Snapping.Next(_since.Number, 0, part, steps), part);
                break;
        }
    }

    // Along an axis of the world, the point that is moved is on the grid and not the distance.
    private static float OffsetOf(MapAmount amount)
    {
        var along = amount.Along ?? Vector3.Zero;
        for (var axis = 0; axis < 3; axis++)
        {
            if (Math.Abs(along[axis]) > 0.9999f)
            {
                return amount.Origin[axis] * along[axis];
            }
        }

        return 0;
    }

    private static float Limited(MapAmount of, float amount)
    {
        return Math.Min(Math.Max(amount, of.Least?.Invoke() ?? (of.Along == null ? 0 : float.MinValue)), of.Most ?? float.MaxValue);
    }

    private void Apply(IMapContext context, Vector2 pointer)
    {
        var view = context.View;
        _size = view.Size;
        Turn(view, pointer);
        if (context.Document.Revision != _revision)
        {
            // Somebody else has done something. If it was to these objects, their version stays.
            if (!TakeBack(context))
            {
                return;
            }

            // An amount can be of something that is not there before.
            if ((context.SelectionBounds ?? (_amount == null ? null : _box)) is not { } box)
            {
                Cancel(context);
                context.Say("Stopped, because somebody else deleted what was selected.", true);
                return;
            }

            _box = box;
            _applied = null;
        }

        // Half a number, such as "-", is no amount yet.
        var typed = _typed.Value;
        object? request = _mode switch
        {
            _ when _amount is { } amount => Amount(context, pointer, typed, amount),
            MapGizmo.Move => Move(context, pointer, typed),
            MapGizmo.Rotate => Rotate(context, typed),
            _ => Scale(context, pointer, typed)
        };

        if (request == null && _amount != null)
        {
            if (_isRefused && _now.Number == 0)
            {
                context.Say("");
            }

            _isRefused = _now.Number != 0; // It has said why.
        }

        var position = (request, _axis);
        if (!position.Equals(_applied))
        {
            _applied = position;
            if (!TakeBack(context))
            {
                return;
            }

            if (request != null)
            {
                // When it is refused, the line at the bottom says why, and the next position may be fine.
                var isRefused = SelectionRequests.Run(context, request) == null;
                if (_isRefused && !isRefused)
                {
                    context.Say("");
                }

                _isRefused = isRefused;
            }
        }

        _revision = context.Document.Revision;
    }

    /// <summary>Puts the selection back to how it was at the start. False when that is over, because it was changed by somebody else.</summary>
    private bool TakeBack(IMapContext context)
    {
        if (context.Editor.Rollback(context.Session, true).Warnings is not [var kept, ..])
        {
            return true;
        }

        IsRunning = false;
        context.Editor.Rollback(context.Session);
        context.Say($"Stopped. {kept}", true);
        return false;
    }

    // ---------------------------------------------------------------------------------------------------------
    // What the mouse or a number means. Each gives the request to run, or null for "as it was".
    // ---------------------------------------------------------------------------------------------------------

    private object? Move(IMapContext context, Vector2 pointer, float? typed)
    {
        var view = context.View;
        var by = Vector3.Zero;
        if (typed is { } amount)
        {
            // Without an axis a number goes to the right in a flat view, and along x in 3D.
            var axis = _axis ?? (view.IsFlat ? (int)view.Across : 0);
            var isToTheLeft = _axis == null && view.IsFlat && view.Right[axis] < 0;
            by[axis] = isToTheLeft ? -amount : amount;
            _progress = $"{"xyz"[axis]} {(!isToTheLeft ? _typed.Text : _typed.Text.StartsWith('-') ? _typed.Text[1..] : $"-{_typed.Text}")} m";
        }
        else
        {
            if (_axis is { } axis)
            {
                by[axis] = Along(view, _box.Center, ((LevelAxis)axis).ToVector(), pointer - _start) ?? 0;
            }
            else if (view.IsFlat)
            {
                by = view.ToWorld(pointer) - view.ToWorld(_start);
            }
            else if (_grabbed is { } held)
            {
                // Like dragging an object. Above the horizon there is no ground, and it stays where it was.
                _onGround = SpatialGizmo.InPlane(view.RayAt(pointer), held, Vector3.UnitY) is { } there ? (there - held) * new Vector3(1, 0, 1) : _onGround;
                by = _onGround;
            }
            else if (SpatialGizmo.InPlane(view.RayAt(pointer), _box.Center, view.Forward) is { } to
                     && SpatialGizmo.InPlane(view.RayAt(_start), _box.Center, view.Forward) is { } from)
            {
                by = to - from;
            }

            var since = _axis is { } only ? _since.By * ((LevelAxis)only).ToVector() : _since.By;
            var free = _axis is { } way ? ((LevelAxis)way).ToVector() : view.IsFlat ? Vector3.One - view.Depth.ToVector() : _grabbed != null ? new Vector3(1, 0, 1) : Vector3.One;
            var snapped = Snapping.SnapMove(new LevelBounds(_box.Min + since, _box.Max + since), by, context.GridStep);
            by = context is MapController map && _catch.Find(map, pointer, since + by, since + snapped, free) is { } caught ? caught - since : snapped;
            _way = by != Vector3.Zero ? Vector3.Normalize(since + by is var all && all != Vector3.Zero ? all : by) : _way;
            by += since;
            _progress = string.Join("   ", Enumerable.Range(0, 3).Where(i => _axis == i || (_axis == null && by[i] != 0))
                .Select(i => $"{"xyz"[i]} {(by[i] > 0 ? "+" : "")}{Snapping.Metres(by[i])}"));
            _progress = _progress.Length > 0 ? _progress : Snapping.Metres(0);
        }

        _now.By = by;
        return by == Vector3.Zero ? null : SelectionRequests.Move(context, by);
    }

    private object? Amount(IMapContext context, Vector2 pointer, float? typed, MapAmount of)
    {
        var amount = typed ?? _since.Number;
        if (typed == null && !_isUnseen)
        {
            var (view, moved) = (context.View, pointer - _start);
            var perPoint = view.MetresPerPoint(of.Origin);
            // Where the view looks along the direction, up on the screen is more.
            // Without a direction, further away from where it began is more, whichever way that was.
            amount = _since.Number + (of.Along is { } along
                ? Snapping.SnapAlong(of.Origin + along * _since.Number, along, Along(view, of.Origin, along, moved) ?? -moved.Y * perPoint, context.GridStep)
                : Snapping.Snap((_outwards == Vector2.Zero ? moved.Length() : Vector2.Dot(moved, _outwards)) * perPoint, context.GridStep));
            amount = MathF.Round(amount, 3); // Less than a millimetre is nobody's intention.
            if (of.Along is { } line && Along(view, of.Origin, line, moved) != null && Vector2.Distance(pointer, _start) >= SelectTool.DragThreshold && context is MapController map
                && map.Catch(pointer, map.OthersThanSelection() with { Line = (of.Origin, line), Near = of.Origin + line * amount }) is { } caught
                && Vector3.Dot(caught.Point - of.Origin, line) is var exact && Limited(of, exact) == exact)
            {
                (amount, map.Caught) = (exact, caught);
            }
        }

        // What was typed stays as it was typed, unless it is more than there is.
        var isLimited = typed != null && Limited(of, amount) != amount;
        amount = Limited(of, amount);
        _now.Number = amount;
        _progress = of.Text?.Invoke(amount) ?? (typed == null || isLimited ? Snapping.Metres(amount) : $"{_typed.Text} m");
        return amount == 0 && !of.CountsZero ? null : of.Request(amount);
    }

    private object? Rotate(IMapContext context, float? typed)
    {
        var view = context.View;
        var axis = AxisOfTurn(view);
        float degrees;
        if (typed is { } amount)
        {
            degrees = amount;
        }
        else
        {
            // Around an axis that points away from the viewer, the other direction is the positive one.
            degrees = _angle * SignOfTurn(view);
            degrees = _since.Number + MathF.Round(context.GridStep > 0 ? MathF.Round(degrees / AngleStep) * AngleStep : degrees, 1);
        }

        _now.Number = degrees;
        _progress = $"{"xyz"[axis]} {(typed == null ? degrees.ToString("0.#", CultureInfo.InvariantCulture) : _typed.Text)}°";
        return degrees == 0 ? null : SelectionRequests.Rotate(context, (LevelAxis)axis, degrees, _box.Center);
    }

    private object? Scale(IMapContext context, Vector2 pointer, float? typed)
    {
        var view = context.View;
        float factor;
        if (typed is { } amount)
        {
            factor = Math.Abs(amount) < 1e-4f ? 1 : amount; // On the way to 0.5 there is a 0.
        }
        else
        {
            var center = view.ToScreen(_box.Center);
            var (from, to) = (Vector2.Distance(_start, center), Vector2.Distance(pointer, center));
            var before = _since.Number;
            factor = Math.Max(before * (1 + (to - from) / Math.Max(from, LeastReach)), 0.01f);

            // The longest side ends on the grid; the others keep the proportions.
            var longest = _axis ?? Enumerable.Range(0, 3).MaxBy(axis => _box.Size[axis]);
            var (middle, half, step) = (_box.Center[longest], _box.Size[longest] * 0.5f, context.GridStep);
            if (step > 0 && half > 0)
            {
                var side = Snapping.Snap(middle + half * factor, step);
                side = side - middle > 1e-3f ? side : Snapping.Snap(middle + step, step);
                factor = Math.Abs(half * factor - half * before) < step * 0.5f ? before : (side - middle) / half;
            }
        }

        _now.Number = factor;

        _progress = $"{(_axis is { } only ? $"{"xyz"[only]} " : "")}× {(typed == null ? factor.ToString("0.###", CultureInfo.InvariantCulture) : _typed.Text)}";
        var factors = _axis == null ? new Vector3(factor, factor, factor) : Vector3.One;
        factors[_axis ?? 0] = factor;
        return factor == 1 ? null : SelectionRequests.Scale(context, factors, _box.Center);
    }

    /// <summary>In a flat view the axis it looks along; in 3D the upright one, which is what a level is mostly turned around.</summary>
    private int AxisOfTurn(MapView view)
    {
        return _axis ?? (view.IsFlat ? (int)view.Depth : (int)LevelAxis.Y);
    }

    private int SignOfTurn(MapView view)
    {
        var toViewer = view.IsFlat ? -view.Forward : view.Camera.Position - _box.Center;
        return Vector3.Dot(((LevelAxis)AxisOfTurn(view)).ToVector(), toViewer) >= 0 ? 1 : -1;
    }

    /// <summary>Adds up how far the mouse has gone around the middle of the selection, so that more than half a turn is possible.</summary>
    private void Turn(MapView view, Vector2 pointer)
    {
        var center = view.ToScreen(_box.Center);
        var (from, to) = (_last - center, pointer - center);
        _last = pointer;
        if (from.Length() < 1 || to.Length() < 1)
        {
            return;
        }

        // Counter-clockwise on the screen, where y grows downwards.
        _angle += MathF.Atan2(from.Y * to.X - from.X * to.Y, Vector2.Dot(from, to)) * 180 / MathF.PI;
    }

    /// <summary>
    ///     How far in a direction the mouse has gone, in metres: its way measured along the picture of the direction. Null when
    ///     the view looks along it, because then the mouse says nothing about it.
    /// </summary>
    private static float? Along(MapView view, Vector3 origin, Vector3 direction, Vector2 moved)
    {
        var metresPerPoint = view.MetresPerPoint(origin);
        var length = metresPerPoint * LeastReach;
        if (!view.TryToScreen(origin, out var from) || !view.TryToScreen(origin + direction * length, out var to))
        {
            return null;
        }

        var perMetre = (to - from) / length;
        return perMetre.Length() * metresPerPoint < 0.05f ? null : Vector2.Dot(moved, perMetre) / perMetre.LengthSquared();
    }
}
