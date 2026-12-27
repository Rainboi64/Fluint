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
public class RepeatTool(ILocalizationManager? texts = null) : IMapTool, IToolSettings
{
    public const string ToolId = "repeat";


    // After scrolling the mouse counts again when it has gone this far, in points. A hand that shakes does not.
    private const float Shake = 8;

    private const float AngleStep = 15;

    // As close as this to the middle of the block, in points, is in the middle.
    private const float Near = 12;

    private readonly TypedNumber _count = new();
    private readonly TypedNumber _typed = new();

    private int? _axis;
    private SetRepeatRequest? _change;
    private LevelBounds _first;
    // What the mouse has caught, in the space of the source.
    private Vector3? _caught;
    private Source _source = new(default, Pose.Identity, LevelAxis.Y);
    private bool _isFixed, _isHeldOn;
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

    public virtual string Id => ToolId;

    public virtual string Title => texts.Text("tool.repeat", "Repeat");

    public PanelIcon Icon => Icons.Repeat;

    public Key Shortcut => Key.M;

    public virtual int Order => 15;

    public virtual bool IsForElements => false;

    /// <summary>The operation that it does. Its choices are kept under this name in <see cref="MapState.ShapeOptions" />.</summary>
    protected virtual string Operation => "repeat";

    /// <summary>What it does when nobody has chosen anything yet.</summary>
    protected virtual RepeatChoice Usual => new();

    /// <summary>What was accepted last, in the space of the source.</summary>
    protected RepeatRequest? LastMade => _made;

    /// <summary>What it says while there is nothing to repeat yet.</summary>
    protected virtual string ChooseHint => texts.Text("repeat.hint.choose", "Click what you want to repeat");

    /// <summary>Whether something follows the mouse now.</summary>
    internal bool IsRunning
    {
        get;
        private set;
    }

    public bool LeavesView(IMapContext context)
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
            return ChooseHint + "   " + texts.Text("repeat.hint.next", "{0}: another arrangement", keys.NameOf(MapKeys.ToolAction(Id)));
        }

        var kind = ChoiceOf(context).Kind;
        var end = texts.Text("repeat.hint.end", "Click or {0}: done   Right click or {1}: take it back", keys.NameOf(MapKeys.Build), keys.NameOf(MapKeys.Cancel));
        var next = _isFixed ? "" : texts.Text("repeat.hint.next", "{0}: another arrangement", keys.NameOf(MapKeys.ToolAction(Id))) + "   ";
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

    /// <summary>Takes the tool with one arrangement.</summary>
    internal void Begin(IMapContext context, RepeatKind kind)
    {
        Set(context, ChoiceOf(context) with { Kind = kind });
        context.State.Tool = Id;
    }

    public IReadOnlyList<PanelAction> ActionsOf(IMapContext context)
    {
        var all = new List<PanelAction>();
        if (!_isFixed)
        {
            all.Add(ToolKeys.Of(context, "next_kind", texts.Text("now.next_kind", "The next of row, grid, around and mirror"), MapKeys.ToolAction(Id), texts.Text("now.next_kind.short", "Next kind")));
        }

        if (!IsRunning)
        {
            return all;
        }

        all.AddRange([ToolKeys.GiveUp(context, texts, texts.Text("now.escape.take_back", "Take it back")), ToolKeys.Done(context, texts), ToolKeys.Counts(context, texts)]);
        all.AddRange(_isFixed ? [] : ToolKeys.Along(context, texts));
        all.AddRange(_counts == Counting.No ? _typed.Actions(texts, texts.Text("now.distance", "Exact distance"), texts.Text("now.distance.short", "Distance"))
            : _count.Actions(texts, texts.Text("now.number", "How many of them"), texts.Text("now.number.short", "Number"), _counts != Counting.Angle));
        return all;
    }

    public IReadOnlyList<WheelSlice> WheelOf(IMapContext context)
    {
        var choice = ChoiceOf(context);
        var slices = new List<WheelSlice>
        {
            Kind(RepeatKind.Row, texts.Text("wheel.row", "Row"), Key.R, WheelPlace.Up), Kind(RepeatKind.Grid, texts.Text("wheel.rows", "Grid"), Key.G, WheelPlace.UpRight),
            Kind(RepeatKind.Around, texts.Text("wheel.around", "Around"), Key.A, WheelPlace.Right), Kind(RepeatKind.Mirror, texts.Text("wheel.mirror", "Mirror"), Key.M, WheelPlace.DownRight)
        };
        if (choice.Kind != RepeatKind.Mirror)
        {
            var isAround = choice.Kind == RepeatKind.Around;
            slices.Add(WheelWords.Count(texts));
            slices.AddRange(WheelChoices.Of(WheelWords.CountId, [2, 3, 4, 5, 6, 8, 10, 12], isAround ? choice.Around : choice.Count, count =>
            {
                Set(context, isAround ? choice with { Around = count } : choice with { Count = count });
                _count.Clear();
                Hold(context);
            }));
        }

        if (!IsRunning)
        {
            return slices;
        }

        slices.Add(WheelWords.Done(texts, () => Finish(context)));
        if (!_isFixed)
        {
            slices.AddRange(WheelWords.Direction(texts, _axis, axis => _axis = _axis == axis ? null : axis));
        }

        return slices;

        WheelSlice Kind(RepeatKind kind, string title, Key letter, WheelPlace place)
        {
            return new WheelSlice($"repeat.{kind.ToString().ToLowerInvariant()}", title, letter, () => Choose(context, kind))
            {
                Place = place, IsSet = choice.Kind == kind,
                Problem = _isFixed && choice.Kind != kind ? texts.Text("repeat.fixed", "What is there keeps its arrangement. Only the number changes.")
                    : kind == RepeatKind.Grid && IsRunning && !_source.HasGrid ? texts.Text("repeat.no_grid", "This cannot be a grid.") : null
            };
        }
    }

    private void Choose(IMapContext context, RepeatKind kind)
    {
        Set(context, ChoiceOf(context) with { Kind = kind });
        (_counts, _scrolled, _axis) = (_isFixed ? _counts : Counting.No, null, null);
        _typed.Clear();
        _count.Clear();
    }

    // The hand goes to the wheel and comes back somewhere else. How far apart they are stays until it moves on from there.
    private void Hold(IMapContext context)
    {
        if (IsRunning && !_isFixed && ChoiceOf(context).Kind != RepeatKind.Around)
        {
            (_scrolled, _isHeldOn) = (_scrolled ?? Math.Abs(DistanceNow(context)), true);
        }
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
                Leave(context);
                input.ConsumeAll();
                return;
            }

            if (keys.IsPressed(input, MapKeys.ToolAction(Id)))
            {
                Choose(context, NextKind(context)); // Before there is anything to see it only changes the panel.
                input.ConsumeKeyboard();
            }

            if (!context.HasPointer)
            {
                return;
            }

            if (!HasChosen(context))
            {
                Choose(context, input);
            }

            if (!HasChosen(context) || !Begin(context, input.Pointer))
            {
                return;
            }

            input.ConsumeAll();
            Apply(context);
            return;
        }

        _pointer = input.Pointer;
        (_scrolledAt, _isHeldOn) = (_isHeldOn ? _pointer : _scrolledAt, false);
        if (keys.IsPressed(input, MapKeys.Cancel, true))
        {
            Cancel(context);
            Leave(context);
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

    /// <summary>Back to the first tool.</summary>
    protected virtual void Leave(IMapContext context)
    {
        context.State.Tool = SelectTool.ToolId;
    }

    /// <summary>Whether it is clear what will be repeated.</summary>
    protected virtual bool HasChosen(IMapContext context)
    {
        return !context.Session.Selection.Objects.IsEmpty;
    }

    /// <summary>What will be repeated, or null when that cannot be. Then it has said why.</summary>
    protected virtual Source? SourceOf(IMapContext context)
    {
        var bounds = context.Session.Selection.Objects.Aggregate((LevelBounds?)null,
            (box, id) => context.Document.Registry.TryGetEntity(id, out var entity) ? LevelBounds.Union(box, context.Document.BoundsOf(entity)) : box);
        return bounds is { } first ? new Source(first, Pose.Identity, LevelAxis.Y) : null;
    }

    /// <summary>One frame in which nothing is chosen yet.</summary>
    protected virtual void Choose(IMapContext context, InputFrame input)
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
        if (SourceOf(context) is not { } source)
        {
            Leave(context);
            return false;
        }

        if (!DragStart.Begin(context, isFixed ? "set_repeat" : Operation))
        {
            Leave(context);
            return false;
        }

        context.Say(""); // So that the line at the bottom shows the keys.
        (IsRunning, _isFixed, _objects, _first, _view) = (true, isFixed, chosen, source.First, context.View.Id);
        _source = source;
        (_repeat, _made, _tried, _change, _axis, _counts, _scrolled) = (StableId.None, null, null, null, null, Counting.No, null);
        (_pointer, _point, _scrolledAt, _revision) = (pointer, source.First.Center, pointer, document.Revision);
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

        if (!source.HasGrid && ChoiceOf(context).Kind == RepeatKind.Grid)
        {
            Set(context, ChoiceOf(context) with { Kind = RepeatKind.Row });
        }

        return true;
    }

    private void Finish(IMapContext context)
    {
        // What was refused cannot be finished, and the line at the bottom says why.
        if ((!_isFixed && _made == null) || !TakeBack(context))
        {
            return;
        }

        // Once more in one go, so that the undo step is one operation with all its numbers.
        EditResult? result = null;
        if (_isFixed ? _change != null : _made != null)
        {
            result = context.Execute(_isFixed ? _change! : Final(context, _made!));
        }

        if (result is not { Ok: true })
        {
            context.Editor.Rollback(context.Session);
            IsRunning = false;
            return;
        }

        IsRunning = false;
        context.Editor.Commit(context.Session);
        if (!_isFixed)
        {
            Finished(context, result);
        }

        Leave(context);
    }

    /// <summary>The one operation that is left as the undo step.</summary>
    protected virtual object Final(IMapContext context, RepeatRequest request)
    {
        return request;
    }

    /// <summary>It is done and committed.</summary>
    protected virtual void Finished(IMapContext context, EditResult result)
    {
        if (result.Created.FirstOrDefault(info => info.Kind == LevelObjectKind.Repeat) is { } made)
        {
            context.Session.Selection = LevelSelection.Of(made.Id);
        }
    }

    public bool GiveUp(IMapContext context)
    {
        if (!IsRunning)
        {
            return false;
        }

        Cancel(context);
        Leave(context);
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
    protected bool TakeBack(IMapContext context)
    {
        if (context.Editor.Rollback(context.Session, true).Warnings is not [var kept, ..])
        {
            return true;
        }

        IsRunning = false;
        context.Editor.Rollback(context.Session);
        Leave(context);
        context.Say(texts.Text("repeat.stopped", "Stopped. {0}", kept), true);
        return false;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Keys, scrolling and digits
    // ---------------------------------------------------------------------------------------------------------

    private void Keys(IMapContext context, InputFrame input, MapKeys keys)
    {
        if (keys.IsPressed(input, MapKeys.ToolAction(Id)) && !_isFixed)
        {
            Choose(context, NextKind(context));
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

    private RepeatKind NextKind(IMapContext context)
    {
        var next = (RepeatKind)(((int)ChoiceOf(context).Kind + 1) % Enum.GetValues<RepeatKind>().Length);
        return next == RepeatKind.Grid && IsRunning && !_source.HasGrid ? RepeatKind.Around : next;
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
                if (Make(context, request) is { Ok: true } result)
                {
                    _made = request;
                    context.Say(result.Warnings.FirstOrDefault() ?? "");
                }
                else if (_repeat.IsNone)
                {
                    _made = null;
                }
            }
        }

        _revision = context.Document.Revision;
    }

    /// <summary>Makes it so in the open transaction, whatever it was before.</summary>
    protected virtual EditResult? Make(IMapContext context, RepeatRequest request)
    {
        // The same one goes on, so that whoever draws it need not begin anew.
        var isNew = _repeat.IsNone;
        var result = context.Execute(isNew ? request : ChangeFor(request));
        if (isNew && result is { Ok: true })
        {
            _repeat = result.Created.First(info => info.Kind == LevelObjectKind.Repeat).Id;
        }

        return result;
    }

    /// <summary>What the mouse, the numbers and the choices say together, in the space of the source.</summary>
    private RepeatRequest RequestOf(IMapContext context)
    {
        var (choice, center) = (ChoiceOf(context), _first.Center);
        var view = context.View;
        _view = view.Id;
        var step = context.GridStep;
        Catch(context, view, choice.Kind);
        var request = new RepeatRequest { Objects = Names(), Kind = choice.Kind };
        switch (choice.Kind)
        {
            case RepeatKind.Row:
                return request with { Count = choice.Count, Step = Row(view, step) };
            case RepeatKind.Grid:
                var (across, along) = Sides(view);
                var by = Point(view, IsFlat(view) ? null : _source.Up) - center;
                var distances = Vector3.Zero;
                foreach (var axis in (ReadOnlySpan<int>)[across, along])
                {
                    distances[axis] = Distance(by[axis], _first.Size[axis], step);
                }

                return request with { Count = across == 0 ? choice.Count : 1, CountY = along == 1 ? choice.Rows : 1, CountZ = across == 2 ? choice.Count : along == 2 ? choice.Rows : 1, Step = distances };
            case RepeatKind.Around:
                var about = _axis is { } own ? (LevelAxis)own : IsFlat(view) ? view.Depth : _source.Up;
                var axisWay = about.ToVector() * (IsFlat(view) && Vector3.Dot(about.ToVector(), view.Forward) > 0.5f ? -1 : 1);
                var middle = Point(view, about);
                for (var axis = 0; axis < 3; axis++)
                {
                    middle[axis] = axis == (int)about ? center[axis] : _caught is { } caught ? caught[axis] : IsAtMiddle(view, about, out var exact) ? exact[axis] : Neat(Snapping.Snap(middle[axis], step));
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
        var row = way * Distance(distance, size, step);
        return _caught != null ? row : Neat(row);
    }

    private (Vector3 Way, Vector3 At) Mirror(MapView view, float step)
    {
        var way = Way(view, out var distance);
        var half = (Math.Abs(way.X) * _first.Size.X + Math.Abs(way.Y) * _first.Size.Y + Math.Abs(way.Z) * _first.Size.Z) * 0.5f;
        var sign = Vector3.Dot(way, Vector3.One) < 0 ? -1 : 1;
        // Along an axis the mirror itself is on the grid.
        var along = _first.Center.X * way.X + _first.Center.Y * way.Y + _first.Center.Z * way.Z;
        var from = _typed.Value is { } typed ? half + typed : _scrolled is { } scrolled ? half + scrolled : _caught != null ? distance : Snapping.Snap((along + distance) * sign, step) * sign - along;
        return (way, _caught != null ? _first.Center + way * from : Neat(_first.Center + way * from));
    }

    // Corners, centres and lines of other things. What somebody has scrolled or typed counts more, but it says nothing about an axis.
    private void Catch(IMapContext context, MapView view, RepeatKind kind)
    {
        _caught = null;
        if (kind != RepeatKind.Around && (_scrolled != null || _typed.Value != null))
        {
            return;
        }

        // Wherever it is: how high it is above the plane of the mouse does not matter.
        if (context.Catch(_pointer, new CatchOptions { Except = _objects.Append(_repeat).Where(id => !id.IsNone).ToHashSet() }) is { } caught)
        {
            context.Caught = caught;
            _caught = _source.Space.ToLocal(caught.Point).ToVector3();
        }
    }

    // A turned space has no flat views: in all of them the mouse is a line that meets a plane.
    private bool IsFlat(MapView view)
    {
        return view.IsFlat && !_source.IsTurned;
    }

    private MapRay RayAt(MapView view)
    {
        // A flat view has no eye. So the line begins far enough in front of what is repeated.
        var at = view.ToWorld(_pointer);
        var middle = _source.Space.ToWorld(_first.Center).ToVector3();
        var ray = view.IsFlat ? new MapRay(at + view.Forward * (Vector3.Dot(middle - at, view.Forward) - 1000), view.Forward) : view.RayAt(_pointer);
        return _source.IsTurned ? new MapRay(_source.Space.ToLocal(ray.Origin).ToVector3(), _source.Space.DirectionToLocal(ray.Direction).ToVector3()) : ray;
    }

    // An axis that is nearly in the middle of the block is meant to be there.
    private bool IsAtMiddle(MapView view, LevelAxis about, out Vector3 middle)
    {
        middle = _source.Middle ?? default;
        middle[(int)about] = _first.Center[(int)about];
        return _source.Middle != null && view.TryToScreen(_source.Space.ToWorld(middle).ToVector3(), out var at) && Vector2.Distance(at, _pointer) < Near;
    }

    // The axis that the mouse is most along, seen from the middle of the first.
    private Vector3 Way(MapView view, out float distance)
    {
        var by = _axis is { } only ? OnLine(view, only) : Point(view, IsFlat(view) ? null : _source.Up) - _first.Center;
        var main = _axis ?? Enumerable.Range(0, 3).MaxBy(axis => Math.Abs(by[axis]));
        if (_axis == null && Math.Abs(by[main]) < 1e-4f)
        {
            main = Sides(view).Across;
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

        if (_caught != null && Math.Abs(byMouse) > 1e-3f)
        {
            return byMouse;
        }

        var length = _scrolled ?? Snapping.Snap(Math.Abs(byMouse), step);
        return Neat((length < 1e-3f ? touching : length) * sign);
    }

    private (int Across, int Along) Sides(MapView view)
    {
        if (!IsFlat(view))
        {
            return _source.Up switch { LevelAxis.X => (2, 1), LevelAxis.Y => (0, 2), _ => (0, 1) };
        }

        return view.Across == LevelAxis.X ? (0, (int)view.Along) : (2, (int)view.Along);
    }

    /// <summary>Where the mouse is, in the plane through the middle of the first. In a flat view that is the plane of the picture.</summary>
    private Vector3 Point(MapView view, LevelAxis? normal)
    {
        if (_caught is { } caught)
        {
            return _point = caught;
        }

        if (IsFlat(view) && (normal == null || normal == view.Depth))
        {
            _point = view.ToWorld(_pointer);
            _point[(int)view.Depth] = _first.Center[(int)view.Depth];
            return _point;
        }

        // Above the horizon there is no ground, and it stays where it was.
        return _point = SpatialGizmo.InPlane(RayAt(view), _first.Center, (normal ?? _source.Up).ToVector()) ?? _point;
    }

    // How far along a line through the middle of the first the mouse is: where the line comes closest to what is under it.
    private Vector3 OnLine(MapView view, int axis)
    {
        if (_caught is { } caught)
        {
            return ((LevelAxis)axis).ToVector() * (caught - _first.Center)[axis];
        }

        var (way, center) = (((LevelAxis)axis).ToVector(), _first.Center);
        var ray = RayAt(view);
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
        if (!IsRunning)
        {
            return;
        }

        if (context.Document.Registry.TryGetEntity(_repeat, out var entity))
        {
            RepeatMarks.Draw(painter, context.Document, entity, ThemeColor.Accent);
        }
        else if (_tried != null)
        {
            DrawMarks(painter, _tried);
        }

        if (painter.View.Id == _view)
        {
            painter.Label(_pointer + new Vector2(0, 34), Label(context), _counts == Counting.No ? ThemeColor.Accent : ThemeColor.Pending);
        }
    }

    /// <summary>What is drawn while there is no repeat in the level to draw it for.</summary>
    protected virtual void DrawMarks(IMapPainter painter, RepeatRequest request)
    {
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

    private RepeatChoice ChoiceOf(IMapContext context)
    {
        var values = DescribedValues.Of(typeof(RepeatChoice));
        var choice = Usual;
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

    private void Set(IMapContext context, RepeatChoice choice)
    {
        var values = DescribedValues.Of(typeof(RepeatChoice));
        var known = context.State.ShapeOptions.GetValueOrDefault(Operation, PropertyMap.Empty);
        context.State.ShapeOptions[Operation] = values.Values.Aggregate(known, (all, info) => values.Get(choice, info.Name) is { } json ? all.With(info.Name, json) : all);
    }

    /// <summary>Which settings mean something for an arrangement.</summary>
    protected virtual bool Fits(string name, RepeatKind kind)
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

    /// <summary>What is repeated.</summary>
    /// <param name="First">The box around it, in its space.</param>
    /// <param name="Space">Where the mouse and the numbers count: usually the world, and for a hole in a turned block the directions of the block.</param>
    /// <param name="Up">In the 3D view the mouse is in the plane across this direction.</param>
    /// <param name="Middle">Where an axis is likely to be, or null.</param>
    /// <param name="HasGrid">Whether it can be repeated in a grid.</param>
    protected readonly record struct Source(LevelBounds First, Pose Space, LevelAxis Up, Vector3? Middle = null, bool HasGrid = true)
    {
        public bool IsTurned => Space != Pose.Identity;
    }
}
