//
// RepeatTool.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Fluint.Editor.Map.Panels;
using Fluint.Layer.Ecs;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using Fluint.Layer.Values;

namespace Fluint.Editor.Map.Tools;

/// <summary>What the next repeat will be. It is remembered from one to the next.</summary>
public sealed record RepeatChoice
{
    [Value("Row: one after the other. Grid: rows beside each other. Around: around an axis. Mirror: once more on the other side of a plane.")]
    public RepeatKind Kind { get; init; } = RepeatKind.Row;

    [Value("How many there are, with the first.", Min = 1, Max = Repeat.Most, Step = 0.1)]
    public int Count { get; init; } = 3;

    [Value("How many rows there are.", Min = 1, Max = Repeat.Most, Step = 0.1)]
    public int Rows { get; init; } = 3;

    [Value("How many there are around the axis, with the first.", Min = 1, Max = Repeat.Most, Step = 0.1)]
    public int Around { get; init; } = 6;

    [Value("From the first to the last. 360 is a full circle.", Min = -Repeat.MostDegrees, Max = Repeat.MostDegrees, Step = 1, Unit = "°")]
    public float Angle { get; init; } = 360;

    [Value("How much higher each is than the one before, as in a spiral staircase.", Step = 0.01, Unit = "m")]
    public float Rise { get; init; }

    [Value("They are only put there and not turned, like the cabins of a Ferris wheel.")]
    public bool Upright { get; init; }
}

/// <summary>Shows the selection several times. What it will be is there at once and follows the mouse, until a click or Enter.</summary>
/// <remarks>
///     <para>
///         The mouse says where: how far apart and in which direction, the axis, or the mirror. One number is for scrolling and digits; N gives them
///         another one. The key of the tool goes on to the next arrangement.
///     </para>
///     <para>
///         It is one transaction. At the end it is taken back and done once more with one request that has every number in it, so the undo step says
///         all there is to know.
///     </para>
/// </remarks>
public sealed class RepeatTool(ILocalizationManager? texts = null) : IMapTool, IToolSettings
{
    public const string ToolId = "repeat";

    /// <summary>Where the choices are kept in <see cref="MapState.ShapeOptions" />.</summary>
    internal const string Operation = "repeat";

    // After scrolling the mouse counts again when it has gone this far, in points. A hand that shakes does not.
    private const float Shake = 8;

    private const float AngleStep = 15;

    private readonly TypedNumber _count = new();
    private readonly TypedNumber _typed = new();

    private int? _axis;
    private SetRepeatRequest? _change;
    private LevelBounds _first;
    private bool _isFixed;
    private Counting _counts;
    private RepeatRequest? _made;
    private StableId[] _objects = [];
    private Vector3 _point;
    private float? _scrolled;
    private Vector2 _scrolledAt, _pointer;

    // The repeat as it is now, or none while it could not be made.
    private StableId _repeat;
    private string[]? _repeatOf;
    private long _revision;
    private bool _startsFixed;
    private RepeatRequest? _tried; // Also one that was refused, so that it is not tried again for every picture.
    private string _view = "";

    /// <summary>What scrolling and digits change.</summary>
    private enum Counting
    {
        /// <summary>The one number that the mouse gives as well.</summary>
        No,
        Count,
        Rows,
        Angle
    }

    public string Id => ToolId;

    public string Title => texts.Text("tool.repeat", "Repeat");

    public PanelIcon Icon => Icons.Repeat;

    public Key Shortcut => Key.M;

    public int Order => 15;

    /// <summary>Whether something follows the mouse now.</summary>
    internal bool IsRunning
    {
        get;
        private set;
    }

    public bool FollowsMouse(IMapContext context)
    {
        return IsRunning;
    }

    public bool TakesScroll(IMapContext context)
    {
        return IsRunning;
    }

    public string Hint(IMapContext context)
    {
        var keys = MapKeys.Of(context);
        if (!IsRunning)
        {
            return texts.Text("repeat.hint.choose", "Click what you want to repeat   {0}: another arrangement", keys.NameOf(MapKeys.ToolAction(ToolId)));
        }

        var kind = ChoiceOf(context).Kind;
        var end = texts.Text("repeat.hint.end", "Click or {0}: done   Right click or {1}: take it back", keys.NameOf(MapKeys.Build), keys.NameOf(MapKeys.Cancel));
        var next = _isFixed ? "" : texts.Text("repeat.hint.next", "{0}: another arrangement", keys.NameOf(MapKeys.ToolAction(ToolId))) + "   ";
        var change = _counts switch
        {
            Counting.Count => texts.Text("repeat.hint.count", "Scroll or digits: how many"),
            Counting.Rows => texts.Text("repeat.hint.rows", "Scroll or digits: how many rows"),
            Counting.Angle => texts.Text("repeat.hint.angle", "Scroll or digits: the angle from the first to the last"),
            _ when kind == RepeatKind.Mirror => texts.Text("repeat.hint.mirror", "Scroll or digits: how far away the mirror is"),
            _ => texts.Text("repeat.hint.distance", "Scroll or digits: how far apart")
        };
        var counts = kind == RepeatKind.Mirror || Next(kind) == _counts ? "" : texts.Text("repeat.hint.counts", "{0}: {1}", keys.NameOf(MapKeys.Counts), Next(kind) switch
        {
            Counting.Count => texts.Text("repeat.hint.how_many", "how many"),
            Counting.Rows => texts.Text("repeat.hint.how_many_rows", "how many rows"),
            Counting.Angle => texts.Text("repeat.hint.the_angle", "the angle"),
            _ => texts.Text("repeat.hint.the_distance", "the distance")
        }) + "   ";
        var axes = _isFixed ? "" : texts.Text("repeat.hint.axes", "{0}, {1}, {2}: one direction", keys.NameOf(MapKeys.AxisX), keys.NameOf(MapKeys.AxisY), keys.NameOf(MapKeys.AxisZ)) + "   ";
        return $"{change}   {counts}{next}{axes}{end}";
    }

    /// <summary>Begins at once, with the number of the repeat that is selected. The mouse moves nothing.</summary>
    internal void CountSelected()
    {
        _startsFixed = true;
    }

    public void Update(IMapContext context, InputFrame input)
    {
        if (!input.KeyboardAvailable)
        {
            return; // A dialog is open.
        }

        var keys = MapKeys.Of(context);
        if (!IsRunning)
        {
            if (keys.IsPressed(input, MapKeys.Cancel, true))
            {
                context.State.Tool = SelectTool.ToolId;
                input.ConsumeAll();
                return;
            }

            if (keys.IsPressed(input, MapKeys.ToolAction(ToolId)))
            {
                NextKind(context); // Before there is anything to see it only changes the panel.
                input.ConsumeKeyboard();
            }

            if (!context.HasPointer)
            {
                return;
            }

            if (context.Session.Selection.Objects.IsEmpty)
            {
                Choose(context, input);
            }

            if (context.Session.Selection.Objects.IsEmpty || !Begin(context, input.Pointer))
            {
                return;
            }

            input.ConsumeAll();
            Apply(context);
            return;
        }

        _pointer = input.Pointer;
        if (keys.IsPressed(input, MapKeys.Cancel, true))
        {
            Cancel(context);
            context.State.Tool = SelectTool.ToolId;
            input.ConsumeAll();
            return;
        }

        Keys(context, input, keys);
        if (_scrolled != null && !_isFixed && Vector2.Distance(_pointer, _scrolledAt) > Shake)
        {
            _scrolled = null;
        }

        Apply(context);
        if (IsRunning && (keys.IsPressed(input, MapKeys.Build, true) || (context.HasPointer && input.IsMouseButtonJustPressed(MouseButton.Left))))
        {
            Finish(context);
        }

        input.ConsumeAll();
    }

    // ---------------------------------------------------------------------------------------------------------
    // The beginning and the end
    // ---------------------------------------------------------------------------------------------------------

    private static void Choose(IMapContext context, InputFrame input)
    {
        if (!input.MouseAvailable)
        {
            return;
        }

        var over = SelectTool.Choices(context, context.Pick(input.Pointer), false).FirstOrDefault();
        context.Hovered = over;
        if (!over.IsNone && input.IsMouseButtonJustPressed(MouseButton.Left))
        {
            context.Session.Selection = LevelSelection.Of(over);
        }
    }

    private bool Begin(IMapContext context, Vector2 pointer)
    {
        var (document, chosen) = (context.Document, context.Session.Selection.Objects.Where(id => context.Document.Registry.TryGetEntity(id, out _)).ToArray());
        var isFixed = _startsFixed;
        _startsFixed = false;
        var bounds = chosen.Aggregate((LevelBounds?)null, (box, id) => document.Registry.TryGetEntity(id, out var entity) ? LevelBounds.Union(box, document.BoundsOf(entity)) : box);
        if (bounds is not { } first)
        {
            context.State.Tool = SelectTool.ToolId;
            return false;
        }

        if (!DragStart.Begin(context, isFixed ? "set_repeat" : Operation))
        {
            context.State.Tool = SelectTool.ToolId;
            return false;
        }

        context.Say(""); // So that the line at the bottom shows the keys.
        (IsRunning, _isFixed, _objects, _first, _view) = (true, isFixed, chosen, first, context.View.Id);
        (_repeat, _made, _tried, _change, _axis, _counts, _scrolled) = (StableId.None, null, null, null, null, Counting.No, null);
        (_pointer, _point, _scrolledAt, _revision) = (pointer, first.Center, pointer, document.Revision);
        _typed.Clear();
        _count.Clear();
        if (isFixed && document.Registry.TryGetEntity(chosen[0], out var repeat) && document.Registry.TryGet<Repeat>(repeat, out var numbers))
        {
            _repeat = chosen[0];
            _counts = Counting.Count;
            Set(context, numbers.Kind switch
            {
                RepeatKind.Around => ChoiceOf(context) with { Kind = numbers.Kind, Around = numbers.Count, Angle = numbers.Angle, Rise = numbers.Rise, Upright = numbers.Upright },
                RepeatKind.Grid => ChoiceOf(context) with { Kind = numbers.Kind, Count = numbers.Count, Rows = numbers.CountZ > 1 || numbers.CountY == 1 ? numbers.CountZ : numbers.CountY },
                _ => ChoiceOf(context) with { Kind = numbers.Kind, Count = numbers.Count }
            });
        }

        return true;
    }

    private void Finish(IMapContext context)
    {
        if (!TakeBack(context))
        {
            return;
        }

        // Once more in one go, so that the undo step is one operation with all its numbers.
        EditResult? result = null;
        if (_isFixed ? _change != null : _made != null)
        {
            result = context.Execute(_isFixed ? _change! : _made!);
        }

        if (result is not { Ok: true })
        {
            context.Editor.Rollback(context.Session);
            IsRunning = false;
            return;
        }

        IsRunning = false;
        context.Editor.Commit(context.Session);
        if (!_isFixed && result.Created.FirstOrDefault(info => info.Kind == LevelObjectKind.Repeat) is { } made)
        {
            context.Session.Selection = LevelSelection.Of(made.Id);
        }

        context.State.Tool = SelectTool.ToolId;
    }

    public bool GiveUp(IMapContext context)
    {
        if (!IsRunning)
        {
            return false;
        }

        Cancel(context);
        context.State.Tool = SelectTool.ToolId;
        return true;
    }

    public void Cancel(IMapContext context)
    {
        if (!IsRunning)
        {
            return;
        }

        IsRunning = false;
        if (context.Session.History.Transaction != null && context.Editor.Rollback(context.Session).Warnings is [var kept, ..])
        {
            context.Say(kept, true);
        }
    }

    // Back to how it was at the start. False when that is over, because somebody else has changed it.
    private bool TakeBack(IMapContext context)
    {
        if (context.Editor.Rollback(context.Session, true).Warnings is not [var kept, ..])
        {
            return true;
        }

        IsRunning = false;
        context.Editor.Rollback(context.Session);
        context.State.Tool = SelectTool.ToolId;
        context.Say(texts.Text("repeat.stopped", "Stopped. {0}", kept), true);
        return false;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Keys, scrolling and digits
    // ---------------------------------------------------------------------------------------------------------

    private void Keys(IMapContext context, InputFrame input, MapKeys keys)
    {
        if (keys.IsPressed(input, MapKeys.ToolAction(ToolId)) && !_isFixed)
        {
            NextKind(context);
            (_counts, _scrolled, _axis) = (Counting.No, null, null);
            _typed.Clear();
            _count.Clear();
        }

        var kind = ChoiceOf(context).Kind;
        _counts = kind == RepeatKind.Around && _counts == Counting.No ? Counting.Count : _counts;
        if (keys.IsPressed(input, MapKeys.Counts))
        {
            _counts = Next(kind);
            _count.Clear();
            context.Say("");
        }

        foreach (var (action, axis) in ((string, int)[])[(MapKeys.AxisX, 0), (MapKeys.AxisY, 1), (MapKeys.AxisZ, 2)])
        {
            if (!_isFixed && keys.IsPressed(input, action, true))
            {
                _axis = _axis == axis ? null : axis;
            }
        }

        var steps = context.Scroll;
        if (_counts == Counting.No)
        {
            if (_typed.Take(input))
            {
                _scrolled = null;
            }

            if (steps != 0)
            {
                var step = Snapping.ScrollStep(context, input.Raw.IsShiftHeld());
                _scrolled = Math.Max(Snapping.Next(Math.Abs(DistanceNow(context)), 0, step, steps), kind == RepeatKind.Mirror ? 0 : step);
                _scrolledAt = input.Pointer;
                _typed.Clear();
            }

            return;
        }

        var choice = ChoiceOf(context);
        if (_count.Take(input, _counts != Counting.Angle) && _count.Value is { } typed)
        {
            Change(typed);
        }

        if (steps != 0)
        {
            _count.Clear();
            Change(_counts switch
            {
                Counting.Angle => Snapping.Next(choice.Angle, 0, input.Raw.IsShiftHeld() ? 1 : AngleStep, steps),
                Counting.Rows => choice.Rows + steps,
                _ => (choice.Kind == RepeatKind.Around ? choice.Around : choice.Count) + steps
            });
        }

        void Change(float to)
        {
            var whole = (int)Math.Clamp(to, 1, Repeat.Most);
            Set(context, _counts switch
            {
                Counting.Angle => choice with { Angle = choice.Rise == 0 ? Math.Clamp(to, -360, 360) : Math.Clamp(to, -Repeat.MostDegrees, Repeat.MostDegrees) },
                Counting.Rows => choice with { Rows = whole },
                _ => choice.Kind == RepeatKind.Around ? choice with { Around = whole } : choice with { Count = whole }
            });
        }
    }

    // What N gives scrolling and digits to next.
    private Counting Next(RepeatKind kind)
    {
        return (kind, _counts) switch
        {
            (RepeatKind.Mirror, _) => Counting.No,
            (RepeatKind.Around, Counting.Count) => Counting.Angle,
            (RepeatKind.Around, _) => Counting.Count,
            (RepeatKind.Grid, Counting.Count) => Counting.Rows,
            (_, Counting.No) => Counting.Count,
            (RepeatKind.Row, _) when _isFixed => Counting.Count,
            (RepeatKind.Grid, _) when _isFixed => Counting.Count,
            _ => Counting.No
        };
    }

    private static void NextKind(IMapContext context)
    {
        var choice = ChoiceOf(context);
        Set(context, choice with { Kind = (RepeatKind)(((int)choice.Kind + 1) % Enum.GetValues<RepeatKind>().Length) });
    }

    // ---------------------------------------------------------------------------------------------------------
    // What the mouse means
    // ---------------------------------------------------------------------------------------------------------

    private void Apply(IMapContext context)
    {
        if (context.Document.Revision != _revision && (_made != null || _change != null))
        {
            // Somebody else has done something. If it was to these objects, their version stays.
            if (!TakeBack(context))
            {
                return;
            }

            (_repeat, _made, _tried, _change) = (_isFixed ? _repeat : StableId.None, null, null, null);
        }

        if (_isFixed)
        {
            var change = ChangeOf(context);
            if (change != _change)
            {
                _change = change;
                context.Execute(change);
            }
        }
        else
        {
            var request = RequestOf(context);
            if (request != _tried)
            {
                _tried = request;
                var isNew = _repeat.IsNone;
                // The same one goes on, so that whoever draws it need not begin anew.
                var result = context.Execute(isNew ? request : ChangeFor(request));
                if (result is { Ok: true })
                {
                    _made = request;
                    _repeat = isNew ? result.Created.First(info => info.Kind == LevelObjectKind.Repeat).Id : _repeat;
                    context.Say("");
                }
            }
        }

        _revision = context.Document.Revision;
    }

    private RepeatRequest RequestOf(IMapContext context)
    {
        var (choice, center) = (ChoiceOf(context), _first.Center);
        var view = context.View;
        _view = view.Id;
        var step = context.GridStep;
        var request = new RepeatRequest { Objects = Names(), Kind = choice.Kind };
        switch (choice.Kind)
        {
            case RepeatKind.Row:
                return request with { Count = choice.Count, Step = Row(view, step) };
            case RepeatKind.Grid:
                var (across, along) = Sides(view);
                var by = Point(view, view.IsFlat ? null : LevelAxis.Y) - center;
                var distances = Vector3.Zero;
                foreach (var axis in (ReadOnlySpan<int>)[across, along])
                {
                    distances[axis] = Distance(by[axis], _first.Size[axis], step);
                }

                return request with { Count = across == 0 ? choice.Count : 1, CountY = along == 1 ? choice.Rows : 1, CountZ = across == 2 ? choice.Count : along == 2 ? choice.Rows : 1, Step = distances };
            case RepeatKind.Around:
                var about = _axis is { } own ? (LevelAxis)own : view.IsFlat ? view.Depth : LevelAxis.Y;
                var axisWay = about.ToVector() * (view.IsFlat && Vector3.Dot(about.ToVector(), view.Forward) > 0.5f ? -1 : 1);
                var middle = Point(view, about);
                for (var axis = 0; axis < 3; axis++)
                {
                    middle[axis] = axis == (int)about ? center[axis] : Neat(Snapping.Snap(middle[axis], step));
                }

                return request with
                {
                    Count = choice.Around, Angle = choice.Angle, Rise = choice.Rise == 0 ? null : choice.Rise, Upright = choice.Upright ? true : null, At = middle, Axis = axisWay
                };
            default:
                var (way, at) = Mirror(view, step);
                return request with { At = at, Axis = way };
        }
    }

    private string[] Names()
    {
        // The same list as long as it is the same objects, because requests are compared.
        return _repeatOf is { } known && known.Length == _objects.Length && known.Zip(_objects).All(pair => pair.First == pair.Second.ToString()) ? known
            : _repeatOf = [.. _objects.Select(id => id.ToString())];
    }

    private Vector3 Row(MapView view, float step)
    {
        var way = Way(view, out var distance);
        var size = Math.Abs(way.X) * _first.Size.X + Math.Abs(way.Y) * _first.Size.Y + Math.Abs(way.Z) * _first.Size.Z;
        return Neat(way * Distance(distance, size, step));
    }

    private (Vector3 Way, Vector3 At) Mirror(MapView view, float step)
    {
        var way = Way(view, out var distance);
        var half = (Math.Abs(way.X) * _first.Size.X + Math.Abs(way.Y) * _first.Size.Y + Math.Abs(way.Z) * _first.Size.Z) * 0.5f;
        var sign = Vector3.Dot(way, Vector3.One) < 0 ? -1 : 1;
        // Along an axis the mirror itself is on the grid.
        var along = _first.Center.X * way.X + _first.Center.Y * way.Y + _first.Center.Z * way.Z;
        var from = _typed.Value is { } typed ? half + typed : _scrolled is { } scrolled ? half + scrolled : Snapping.Snap((along + distance) * sign, step) * sign - along;
        return (way, Neat(_first.Center + way * from));
    }

    // The axis that the mouse is most along, seen from the middle of the first.
    private Vector3 Way(MapView view, out float distance)
    {
        var by = _axis is { } only ? OnLine(view, only) : Point(view, view.IsFlat ? null : LevelAxis.Y) - _first.Center;
        var main = _axis ?? Enumerable.Range(0, 3).MaxBy(axis => Math.Abs(by[axis]));
        if (_axis == null && Math.Abs(by[main]) < 1e-4f)
        {
            main = view.IsFlat ? (int)view.Across : 0;
        }

        distance = Math.Abs(by[main]);
        return ((LevelAxis)main).ToVector() * (by[main] < 0 ? -1 : 1);
    }

    // With no distance they would all be at the same place. So then they touch.
    private float Distance(float byMouse, float size, float step)
    {
        var sign = byMouse < 0 ? -1 : 1;
        var touching = Math.Max(size, 0.05f);
        if (_typed.Value is { } typed)
        {
            return Neat(typed == 0 ? touching * sign : typed * sign);
        }

        var length = _scrolled ?? Snapping.Snap(Math.Abs(byMouse), step);
        return Neat((length < 1e-3f ? touching : length) * sign);
    }

    private static (int Across, int Along) Sides(MapView view)
    {
        if (!view.IsFlat)
        {
            return (0, 2);
        }

        return view.Across == LevelAxis.X ? (0, (int)view.Along) : (2, (int)view.Along);
    }

    /// <summary>Where the mouse is, in the plane through the middle of the first. In a flat view that is the plane of the picture.</summary>
    private Vector3 Point(MapView view, LevelAxis? normal)
    {
        if (view.IsFlat && (normal == null || normal == view.Depth))
        {
            _point = view.ToWorld(_pointer);
            _point[(int)view.Depth] = _first.Center[(int)view.Depth];
            return _point;
        }

        // Above the horizon there is no ground, and it stays where it was.
        var ray = view.IsFlat ? new MapRay(view.ToWorld(_pointer), view.Forward) : view.RayAt(_pointer);
        return _point = SpatialGizmo.InPlane(ray, _first.Center, (normal ?? LevelAxis.Y).ToVector()) ?? _point;
    }

    // How far along a line through the middle of the first the mouse is: where the line comes closest to what is under it.
    private Vector3 OnLine(MapView view, int axis)
    {
        var (way, center) = (((LevelAxis)axis).ToVector(), _first.Center);
        var ray = view.IsFlat ? new MapRay(view.ToWorld(_pointer), view.Forward) : view.RayAt(_pointer);
        var between = Vector3.Dot(way, ray.Direction);
        var apart = 1 - between * between;
        if (apart < 1e-3f)
        {
            return Vector3.Zero; // One looks along it.
        }

        var offset = ray.Origin - center;
        return way * ((Vector3.Dot(offset, way) - Vector3.Dot(offset, ray.Direction) * between) / apart);
    }

    private float DistanceNow(IMapContext context)
    {
        if (_made is not { } made)
        {
            return 0;
        }

        return made.Kind switch
        {
            RepeatKind.Mirror => GapOf(made),
            RepeatKind.Grid => made.Step is { } step ? step[Sides(context.View).Across] : 0,
            _ => made.Step?.Length() ?? 0
        };
    }

    // From the side of the first to the mirror.
    private float GapOf(RepeatRequest made)
    {
        var way = made.Axis!.Value;
        return Vector3.Dot(made.At!.Value - _first.Center, way) - (Math.Abs(way.X) * _first.Size.X + Math.Abs(way.Y) * _first.Size.Y + Math.Abs(way.Z) * _first.Size.Z) * 0.5f;
    }

    private SetRepeatRequest ChangeFor(RepeatRequest request)
    {
        return new SetRepeatRequest
        {
            Object = _repeat.ToString(), Kind = request.Kind, Count = request.Count, CountY = request.CountY, CountZ = request.CountZ, Step = request.Step, Angle = request.Angle,
            Rise = request.Kind == RepeatKind.Around ? request.Rise ?? 0 : null, Upright = request.Kind == RepeatKind.Around ? request.Upright ?? false : null, At = request.At, Axis = request.Axis
        };
    }

    private SetRepeatRequest ChangeOf(IMapContext context)
    {
        var choice = ChoiceOf(context);
        var isUpright = context.Document.Registry.TryGetEntity(_repeat, out var entity) && context.Document.Registry.TryGet<Repeat>(entity, out var numbers) && numbers is { CountY: > 1, CountZ: 1 };
        return new SetRepeatRequest
        {
            Object = _repeat.ToString(), Count = choice.Kind switch { RepeatKind.Mirror => null, RepeatKind.Around => choice.Around, _ => choice.Count },
            CountY = choice.Kind == RepeatKind.Grid && isUpright ? choice.Rows : null, CountZ = choice.Kind == RepeatKind.Grid && !isUpright ? choice.Rows : null,
            Angle = choice.Kind == RepeatKind.Around ? choice.Angle : null
        };
    }

    private static float Neat(float value)
    {
        return MathF.Round(value, 3) + 0f; // Less than a millimetre is nobody's intention.
    }

    private static Vector3 Neat(Vector3 value)
    {
        return new Vector3(Neat(value.X), Neat(value.Y), Neat(value.Z));
    }

    // ---------------------------------------------------------------------------------------------------------
    // Drawing
    // ---------------------------------------------------------------------------------------------------------

    public void Draw(IMapContext context, IMapPainter painter)
    {
        if (!IsRunning || !context.Document.Registry.TryGetEntity(_repeat, out var entity))
        {
            return;
        }

        RepeatMarks.Draw(painter, context.Document, entity, ThemeColor.Accent);
        if (painter.View.Id == _view)
        {
            painter.Label(_pointer + new Vector2(0, 34), Label(context), _counts == Counting.No ? ThemeColor.Accent : ThemeColor.Pending);
        }
    }

    // What scrolling changes comes first.
    private string Label(IMapContext context)
    {
        var choice = ChoiceOf(context);
        var distance = _isFixed || choice.Kind == RepeatKind.Around ? "" : Snapping.Metres(MathF.Abs(DistanceNow(context)));
        var many = choice.Kind switch
        {
            RepeatKind.Mirror => "",
            RepeatKind.Grid => $"{choice.Count} × {choice.Rows}",
            RepeatKind.Around => texts.Text("repeat.times", "{0} times", choice.Around),
            _ => texts.Text("repeat.times", "{0} times", choice.Count)
        };
        var angle = choice.Kind == RepeatKind.Around ? $"{choice.Angle.ToString("0.#", CultureInfo.InvariantCulture)}°" : "";
        string[] parts = _counts switch
        {
            Counting.Angle => [angle, many],
            Counting.Count when choice.Kind == RepeatKind.Around => choice.Angle == 360 ? [many] : [many, angle],
            Counting.No => [distance, many],
            _ => [many, distance]
        };
        return string.Join("   ", parts.Where(part => part.Length > 0));
    }

    // ---------------------------------------------------------------------------------------------------------
    // The settings
    // ---------------------------------------------------------------------------------------------------------

    internal static RepeatChoice ChoiceOf(IMapContext context)
    {
        var values = DescribedValues.Of(typeof(RepeatChoice));
        var choice = new RepeatChoice();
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

    private static void Set(IMapContext context, RepeatChoice choice)
    {
        var values = DescribedValues.Of(typeof(RepeatChoice));
        var known = context.State.ShapeOptions.GetValueOrDefault(Operation, PropertyMap.Empty);
        context.State.ShapeOptions[Operation] = values.Values.Aggregate(known, (all, info) => values.Get(choice, info.Name) is { } json ? all.With(info.Name, json) : all);
    }

    /// <summary>Which settings mean something for an arrangement.</summary>
    internal static bool Fits(string name, RepeatKind kind)
    {
        return name switch
        {
            "kind" => true,
            "count" => kind is RepeatKind.Row or RepeatKind.Grid,
            "rows" => kind == RepeatKind.Grid,
            _ => kind == RepeatKind.Around
        };
    }

    public IReadOnlyList<ToolSetting> SettingsOf(IMapContext context)
    {
        var choice = ChoiceOf(context);
        var values = DescribedValues.Of(typeof(RepeatChoice));
        return [.. values.Values.Where(info => Fits(info.Name, choice.Kind)).Select(info => new ToolSetting(info, values.Get(choice, info.Name)))];
    }

    public string? Set(IMapContext context, string name, string json)
    {
        using var value = JsonDocument.Parse(json);
        if (DescribedValues.Of(typeof(RepeatChoice)).Check(name, value.RootElement) is { } problem)
        {
            return problem;
        }

        context.State.ShapeOptions[Operation] = context.State.ShapeOptions.GetValueOrDefault(Operation, PropertyMap.Empty).With(name, json);
        return null;
    }

    public string? ProblemOf(IMapContext context)
    {
        return null;
    }
}
