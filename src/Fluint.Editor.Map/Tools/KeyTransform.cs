//
// KeyTransform.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;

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

    private const int LongestNumber = 12;

    private static readonly (Key Key, char Sign)[] NumberKeys =
    [
        .. Enumerable.Range(0, 10).SelectMany(digit => ((Key, char)[])[(Key.D0 + digit, (char)('0' + digit)), (Key.KeyPad0 + digit, (char)('0' + digit))]),
        (Key.Period, '.'), (Key.Comma, '.'), (Key.KeyPadDecimal, '.'), (Key.Minus, '-'), (Key.KeyPadSubtract, '-'), (Key.Backspace, '\b')
    ];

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
    private Vector3 _onGround;
    private long _revision;
    private Vector2 _start;
    private string _typed = "";

    public bool IsRunning
    {
        get;
        private set;
    }

    /// <summary>The view it began in. The mouse counts there, wherever it goes.</summary>
    public LevelView View
    {
        get;
        private set;
    }

    public string Hint(IMapContext context)
    {
        var keys = MapKeys.Of(context);
        return _amount != null
            ? texts.Text("follow.hint.amount", "Digits: exact amount, - for the other way   {0}: no snapping   Click or {1}: done   Right click or {2}: take it back",
                MapKeys.Command, keys.NameOf(MapKeys.Build), keys.NameOf(MapKeys.Cancel))
            : _grabbed != null
            ? $"{keys.NameOf(MapKeys.AxisX)}, {keys.NameOf(MapKeys.AxisY)}, {keys.NameOf(MapKeys.AxisZ)}: one axis   {MapKeys.Command}: no snapping   {keys.NameOf(MapKeys.Cancel)}: put it back"
            : $"{keys.NameOf(MapKeys.AxisX)}, {keys.NameOf(MapKeys.AxisY)}, {keys.NameOf(MapKeys.AxisZ)}: one axis   Digits: exact amount   "
               + $"{MapKeys.Command}: no snapping   Click or {keys.NameOf(MapKeys.Build)}: done   Right click or {keys.NameOf(MapKeys.Cancel)}: put it back";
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

        // An object that is only a point still looks somewhere, so it can be turned. A corner cannot.
        var editing = context.Session.Selection.Editing;
        if ((mode == MapGizmo.Resize || (mode == MapGizmo.Rotate && editing != null)) && box.Size.Length() <= 0)
        {
            context.Say(mode == MapGizmo.Resize ? texts.Text("follow.point.scale", "This is only a point, so there is nothing to scale.")
                : texts.Text("follow.point.turn", "This is only a point, so there is nothing to turn."));
            return;
        }

        var what = editing is { } kind ? $" {kind.ToString().ToLowerInvariant()}" : "";
        if (Start(context, mode switch { MapGizmo.Move => "move", MapGizmo.Rotate => "rotate", _ => "scale" } + what, box, pointer))
        {
            (_mode, _axis, _grabbed) = (mode, axis, grabbed);
        }
    }

    /// <summary>Starts with one number of an operation instead of the selection as a whole. See <see cref="IMapContext.BeginAmount" />.</summary>
    public void Begin(IMapContext context, MapAmount amount, Vector2 pointer)
    {
        if (!IsRunning && Start(context, amount.Label, context.SelectionBounds ?? new LevelBounds(amount.Origin, amount.Origin), pointer))
        {
            _amount = amount;
        }
    }

    private bool Start(IMapContext context, string label, LevelBounds box, Vector2 pointer)
    {
        if (!DragStart.Begin(context, label))
        {
            return false;
        }

        context.Say(""); // So that the status bar shows the keys.
        (IsRunning, View, _mode, _box) = (true, context.View.Kind, MapGizmo.Move, box);
        (_start, _last, _angle, _axis, _typed, _progress, _applied) = (pointer, pointer, 0, null, "", "", null);
        (_amount, _grabbed, _onGround, _isRefused) = (null, null, Vector3.Zero, false);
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

        foreach (var (action, axis) in ((string, int)[])[(MapKeys.AxisX, 0), (MapKeys.AxisY, 1), (MapKeys.AxisZ, 2)])
        {
            if (_amount == null && keys.IsPressed(input, action, true))
            {
                _axis = _axis == axis ? null : axis;
            }
        }

        foreach (var (key, sign) in NumberKeys)
        {
            if (input.IsKeyJustPressed(key))
            {
                Type(sign);
            }
        }

        Apply(context, input.Pointer);
        if (IsRunning && (keys.IsPressed(input, MapKeys.Build, true)
                          || (_grabbed == null ? input.IsMouseButtonJustPressed(MouseButton.Left) : !input.Raw.IsMouseButtonHeld(MouseButton.Left))))
        {
            IsRunning = false;
            context.Editor.Commit(context.Session);
        }

        input.ConsumeAll();
    }

    public void Draw(IMapContext context, IMapPainter painter)
    {
        if ((context.SelectionBounds ?? (_amount == null ? null : _box)) is not { } box)
        {
            return;
        }

        // In Edit mode what is picked is marked by itself.
        if (painter.View.IsFlat && context.Session.Selection.Editing == null)
        {
            var (min, max) = BoxHandles.Rectangle(painter.View, box);
            painter.Rectangle(min, max, ThemeColor.Accent, true);
        }

        if (_mode == MapGizmo.Resize)
        {
            Dimensions.Draw(painter, box, ThemeColor.Accent);
        }

        if (painter.View.Kind == View)
        {
            var at = painter.View.IsFlat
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
    }

    private void Type(char sign)
    {
        _typed = sign switch
        {
            '-' => _typed.StartsWith('-') ? _typed[1..] : "-" + _typed,
            '\b' => _typed.Length > 0 ? _typed[..^1] : "",
            '.' when _typed.Contains('.') => _typed,
            _ => _typed.Length < LongestNumber ? _typed + sign : _typed
        };
    }

    private void Apply(IMapContext context, Vector2 pointer)
    {
        var view = context.View;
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
        float? typed = _typed.Length == 0 ? null
            : float.TryParse(_typed, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : 0;
        object? request = _mode switch
        {
            _ when _amount is { } amount => Amount(context, pointer, typed, amount),
            MapGizmo.Move => Move(context, pointer, typed),
            MapGizmo.Rotate => Rotate(context, typed),
            _ => Scale(context, pointer, typed)
        };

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
                // When it is refused, the status bar says why, and the next position may be fine.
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
            by[axis] = amount;
            _progress = $"{"xyz"[axis]} {_typed} m";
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

            by = Snapping.SnapMove(_box, by, context.GridStep);
            _progress = string.Join("   ", Enumerable.Range(0, 3).Where(i => _axis == i || (_axis == null && by[i] != 0))
                .Select(i => $"{"xyz"[i]} {(by[i] > 0 ? "+" : "")}{Snapping.Metres(by[i])}"));
            _progress = _progress.Length > 0 ? _progress : Snapping.Metres(0);
        }

        return by == Vector3.Zero ? null : SelectionRequests.Move(context, by);
    }

    private object? Amount(IMapContext context, Vector2 pointer, float? typed, MapAmount of)
    {
        var amount = typed ?? 0;
        if (typed == null)
        {
            var (view, moved) = (context.View, pointer - _start);
            var perPoint = view.MetresPerPoint(of.Origin);
            // Where the view looks along the direction, up on the screen is more.
            amount = of.Along is { } along
                ? Snapping.SnapAlong(of.Origin, along, Along(view, of.Origin, along, moved) ?? -moved.Y * perPoint, context.GridStep)
                : Snapping.Snap(moved.Length() * perPoint, context.GridStep);
            amount = MathF.Round(amount, 3); // Less than a millimetre is nobody's intention.
        }

        _progress = typed == null ? Snapping.Metres(amount) : $"{_typed} m";
        return amount == 0 ? null : of.Request(amount);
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
            var direction = ((LevelAxis)axis).ToVector();
            var toViewer = view.IsFlat ? -view.Forward : view.Camera.Position - _box.Center;
            degrees = Vector3.Dot(direction, toViewer) >= 0 ? _angle : -_angle;
            degrees = MathF.Round(context.GridStep > 0 ? MathF.Round(degrees / AngleStep) * AngleStep : degrees, 1);
        }

        _progress = $"{"xyz"[axis]} {(typed == null ? degrees.ToString("0.#", CultureInfo.InvariantCulture) : _typed)}°";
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
            factor = Math.Max(1 + (to - from) / Math.Max(from, LeastReach), 0.01f);

            // The longest side ends on the grid; the others keep the proportions.
            var longest = _axis ?? Enumerable.Range(0, 3).MaxBy(axis => _box.Size[axis]);
            var (middle, half, step) = (_box.Center[longest], _box.Size[longest] * 0.5f, context.GridStep);
            if (step > 0 && half > 0)
            {
                var side = Snapping.Snap(middle + half * factor, step);
                side = side - middle > 1e-3f ? side : Snapping.Snap(middle + step, step);
                factor = Math.Abs(half * factor - half) < step * 0.5f ? 1 : (side - middle) / half;
            }
        }

        _progress = $"{(_axis is { } only ? $"{"xyz"[only]} " : "")}× {(typed == null ? factor.ToString("0.###", CultureInfo.InvariantCulture) : _typed)}";
        var factors = _axis == null ? new Vector3(factor, factor, factor) : Vector3.One;
        factors[_axis ?? 0] = factor;
        return factor == 1 ? null : SelectionRequests.Scale(context, factors, _box.Center);
    }

    /// <summary>In a flat view the axis it looks along; in 3D the upright one, which is what a level is mostly turned around.</summary>
    private int AxisOfTurn(MapView view)
    {
        return _axis ?? (view.IsFlat ? (int)view.Depth : (int)LevelAxis.Y);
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
