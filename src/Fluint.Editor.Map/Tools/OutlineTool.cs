//
// OutlineTool.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;
using Fluint.Layer.Ecs;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using Fluint.Layer.Values;

namespace Fluint.Editor.Map.Tools;

/// <summary>
///     Makes a block out of an outline and one thing more: an axis to turn around, or a line to go along. The outline is drawn, or is a
///     face of a block that is there. The block is then there at once, and scrolling and digits change its number until a click.
/// </summary>
/// <remarks>
///     As with the <see cref="BlockTool" />, what is adjusted is built already: every change builds it again in place of the first time
///     (<see cref="ILevelEditor.Amend" />). So it is one undo step, and no transaction is open while the person thinks.
/// </remarks>
public abstract class OutlineTool(ILocalizationManager? texts) : IMapTool, IToolSettings
{
    // How a face is handed over from Edit mode, among the choices for the operation. It is taken out at once.
    private const string FromFace = "from_face";

    private readonly TypedNumber _typed = new();

    private string _asked = "";
    private Vector3? _dot;

    // A click could not end it, and why is still written at the bottom.
    private bool _hasRefused;
    private ShapePreview? _preview;
    private string _previewOf = "";
    private string? _problem;
    private Vector2 _pointer, _pressed;
    private double _sinceClick = double.MaxValue;
    private LevelUndoStep? _step;

    public abstract string Id
    {
        get;
    }

    public abstract string Title
    {
        get;
    }

    public abstract PanelIcon Icon
    {
        get;
    }

    PanelIcon? IMapTool.Icon => Icon;

    public abstract Key Shortcut
    {
        get;
    }

    public abstract int Order
    {
        get;
    }

    private protected ILocalizationManager? Texts => texts;

    /// <summary>The lines that are being drawn, or null.</summary>
    private protected LineDrawing? Drawing
    {
        get;
        set;
    }

    /// <summary>What the block is made of, once that is known.</summary>
    private protected OutlineSource? Source
    {
        get;
        set;
    }

    /// <summary>Everything is known, and only the number changes.</summary>
    private protected bool IsAdjusting
    {
        get;
        private set;
    }

    /// <summary>Scrolling and digits are for how many steps or sides there are.</summary>
    private protected bool IsCounting
    {
        get;
        private set;
    }

    /// <summary>What is shown while the block is not there yet.</summary>
    private protected ShapePreview? Preview => _preview;

    // ---------------------------------------------------------------------------------------------------------
    // What a tool says
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Before anything was clicked.</summary>
    private protected abstract string HintAtRest(IMapContext context);

    /// <summary>After the outline and before the number, when nothing is being drawn.</summary>
    private protected virtual string HintBetween(IMapContext context)
    {
        return "";
    }

    /// <summary>What scrolling does while it is adjusted.</summary>
    private protected abstract string HintAtNumber(IMapContext context);

    /// <summary>Whether what is drawn now stays open: a way and not an area.</summary>
    private protected abstract bool DrawsWay(IMapContext context);

    /// <summary>The lines are finished.</summary>
    private protected abstract void Take(IMapContext context, LineDrawing drawing);

    /// <summary>A face was chosen as the outline.</summary>
    private protected abstract void Take(IMapContext context, OutlineSource face);

    /// <summary>One frame between the outline and the number.</summary>
    private protected virtual void UpdateBetween(IMapContext context, InputFrame input)
    {
    }

    private protected virtual void DrawBetween(IMapContext context, IMapPainter painter)
    {
    }

    /// <summary>The operation with everything that is known, or null when that is too little.</summary>
    private protected abstract string? Request(IMapContext context, bool isPreview);

    private protected abstract bool CanCount(IMapContext context);

    /// <summary>One or more steps of scrolling.</summary>
    private protected abstract void Scroll(IMapContext context, int steps, bool isFine);

    /// <summary>A number was typed. It may be only a part of one, and need not make sense yet.</summary>
    private protected abstract void Type(IMapContext context, float number);

    /// <summary>The number, for beside the mouse.</summary>
    private protected abstract string Label(IMapContext context);

    /// <summary>Everything is over; the next one begins from the start.</summary>
    private protected virtual void Reset()
    {
    }

    /// <summary>What the tool itself has on the wheel.</summary>
    private protected abstract IEnumerable<WheelSlice> Slices(IMapContext context);

    public IReadOnlyList<PanelAction> ActionsOf(IMapContext context)
    {
        if (!IsAdjusting)
        {
            return Drawing == null ? [] : [.. Drawing.ActionsOf(context)];
        }

        var all = new List<PanelAction> { ToolKeys.GiveUp(context, texts, texts.Text("now.escape.take_back", "Take it back")), ToolKeys.Done(context, texts) };
        if (CanCount(context))
        {
            all.Add(ToolKeys.Counts(context, texts));
        }

        all.AddRange(IsCounting ? _typed.Actions(texts, texts.Text("now.number", "How many of them"), texts.Text("now.number.short", "Number"))
            : _typed.Actions(texts, texts.Text("now.amount", "Exact amount"), texts.Text("now.amount.short", "Amount")));
        return all;
    }

    public IReadOnlyList<WheelSlice> WheelOf(IMapContext context)
    {
        List<WheelSlice> slices = [.. Slices(context)];
        if (context is MapController map && Source?.Face == null)
        {
            slices.AddRange(map.MaterialMenu.Slices(WheelPlace.Down, name =>
            {
                context.State.Material = name;
                if (IsAdjusting)
                {
                    Put(context);
                }
            }, name => name == context.State.Material));
        }

        if (IsAdjusting)
        {
            slices.Add(WheelWords.Done(texts, () => End(context)));
        }

        return slices;
    }

    /// <summary>Values of one setting to choose from, behind a slice.</summary>
    private protected IEnumerable<WheelSlice> Values<T>(IMapContext context, string behind, string setting, T now, params IEnumerable<(string Title, Key Letter, T Value)> values)
    {
        return WheelChoices.Of(behind, values.Select(value => (LevelJson.Serialize(value.Value!), value.Title, value.Letter, value.Value)), value => Equals(value, now),
            value => Set(context, setting, LevelJson.Serialize(value!)));
    }

    public virtual string? OtherWords => null;

    public abstract IReadOnlyList<ToolSetting> SettingsOf(IMapContext context);

    /// <returns>Null, or why not.</returns>
    private protected abstract string? SetValue(IMapContext context, string name, string json);

    // ---------------------------------------------------------------------------------------------------------
    // For everybody
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Asks a tool to use a face of a block as its outline, and makes it the active one. Edit mode ends.</summary>
    internal static void Begin(IMapContext context, string tool, StableId block, int face)
    {
        var state = context.State;
        state.ShapeOptions[tool] = state.ShapeOptions.GetValueOrDefault(tool, PropertyMap.Empty).WithText(FromFace, $"{block} {face}");
        (state.Tool, state.ElementTool) = (tool, ElementTool.ToolId);
        context.Session.Selection = LevelSelection.Of(block);
    }

    public string Hint(IMapContext context)
    {
        var keys = MapKeys.Of(context);
        if (IsAdjusting)
        {
            var next = !CanCount(context) ? "" : IsCounting ? Text("outline.hint.back", "{0}: back", keys.NameOf(MapKeys.Counts)) + "   " : CountHint(keys.NameOf(MapKeys.Counts)) + "   ";
            // What is wrong needs the room of the keys.
            return _problem ?? $"{HintAtNumber(context)}   {next}"
                + Text("outline.hint.end", "Click or {0}: done   Right click or {1}: take it back", keys.NameOf(MapKeys.Build), keys.NameOf(MapKeys.Cancel));
        }

        return Drawing != null ? _preview?.Problem ?? Drawing.Hint(context) : Source != null ? HintBetween(context) : HintAtRest(context);
    }

    private protected abstract string CountHint(string key);

    public string? ProblemOf(IMapContext context)
    {
        return IsAdjusting ? _problem : null;
    }

    public string? Set(IMapContext context, string name, string json)
    {
        if (SetValue(context, name, json) is { } problem)
        {
            return problem;
        }

        if (IsAdjusting)
        {
            _typed.Clear();
            Put(context);
        }

        return null;
    }

    public bool TakesScroll(IMapContext context)
    {
        return IsAdjusting || (Drawing != null && context.View.Id == Drawing.View);
    }

    public bool GiveUp(IMapContext context)
    {
        if (!IsAdjusting && Drawing == null && Source == null)
        {
            return false;
        }

        TakeBack(context);
        return true;
    }

    public void Cancel(IMapContext context)
    {
        Forget(); // What is built stays, as with the block tool.
    }

    public void Update(IMapContext context, InputFrame input)
    {
        _sinceClick += input.Time;
        _dot = null;
        TakeHandedOver(context);
        if (IsAdjusting)
        {
            Adjust(context, input);
            return;
        }

        if (Drawing != null)
        {
            Draw(context, input);
            return;
        }

        if (MapKeys.Of(context).IsPressed(input, MapKeys.Cancel, true))
        {
            if (Source == null)
            {
                context.State.Tool = SelectTool.ToolId;
            }

            Forget();
            input.ConsumeAll();
            return;
        }

        if (Source != null)
        {
            UpdateBetween(context, input);
            return;
        }

        if (!context.HasPointer || !input.MouseAvailable)
        {
            return;
        }

        var plane = SketchPlane.Under(context, input.Pointer);
        if (plane.FirstPoint(context, input.Pointer, true) is not { } first)
        {
            return;
        }

        _dot = plane.ToWorld(first);
        if (input.IsMouseButtonJustPressed(MouseButton.Left))
        {
            input.ConsumeMouse();
            BeginLines(context, plane, first, input.Pointer);
        }
    }

    public void Draw(IMapContext context, IMapPainter painter)
    {
        var isHere = painter.View.Id == context.View.Id;
        if (_dot is { } dot && isHere)
        {
            LineDrawing.Dot(painter, dot, 2.5f, ThemeColor.Pending);
        }

        if (IsAdjusting)
        {
            foreach (var (from, to) in _step == null ? Marks() : [])
            {
                painter.Line(from, to, ThemeColor.Problem, 2);
            }

            if (isHere)
            {
                painter.Label(_pointer + new Vector2(0, 34), Label(context), _problem == null ? ThemeColor.Accent : ThemeColor.Problem);
            }

            return;
        }

        CanvasColor faint = (CanvasColor)ThemeColor.Pending with { Opacity = 0.45f };
        foreach (var (from, to) in _preview is { Problem: null } preview ? preview.Lines : [])
        {
            painter.Line(from, to, faint, 1);
        }

        foreach (var (from, to) in Source?.Lines() ?? [])
        {
            painter.Line(from, to, ThemeColor.Pending, 2);
        }

        Drawing?.Draw(painter, _preview?.Problem != null);
        if (Drawing == null && Source != null)
        {
            DrawBetween(context, painter);
        }
    }

    /// <summary>What to show in place of a block that cannot be built with this number.</summary>
    private protected virtual IEnumerable<(Vector3 From, Vector3 To)> Marks()
    {
        return Source?.Lines() ?? [];
    }

    /// <summary>Begins with lines at a point.</summary>
    private protected void BeginLines(IMapContext context, SketchPlane plane, Vector2 first, Vector2 pointer, int? axis = null)
    {
        Drawing = new LineDrawing(texts, plane, first, context.View.Id, pointer, DrawsWay(context), axis);
        (_pressed, _sinceClick, _pointer) = (pointer, 0, pointer);
        context.Session.Selection = LevelSelection.Empty; // Its marks would lie on top of the lines.
        context.Say(""); // So that the line at the bottom shows the keys.
    }

    /// <summary>Tries out what would be built, and shows it. Null shows nothing.</summary>
    private protected void Try(IMapContext context, string? request)
    {
        if (request != _previewOf)
        {
            (_previewOf, _preview) = (request ?? "", request == null ? null : ShapePreview.Of(context.Documents, context.Editor, request));
        }
    }

    /// <summary>Why something that was drawn is no outline, or null when it is one.</summary>
    private protected string? ProblemWith(IMapContext context, ImmutableArray<Vector3> points, SketchPlane plane)
    {
        // The operation that pulls up an outline knows best, and says so in words.
        return points.Length < 3 ? Text("block.too_few", "A shape needs at least three points, or a line that is bent.")
            : ShapePreview.Of(context.Documents, context.Editor, LevelJson.Serialize(new { op = "create_prism", points, by = plane.Normal })).Problem;
    }

    /// <summary>What is drawn is made of the chosen material. A face keeps its own.</summary>
    private protected void AddMaterial(IMapContext context, Dictionary<string, object> request)
    {
        if (context.State.Material.Length > 0 && Source?.Face == null)
        {
            request["material"] = context.State.Material;
        }
    }

    /// <summary>Everything is known: builds the block, and lets its number be changed.</summary>
    /// <param name="mustFit">Goes on only when it can be built. Otherwise a smaller number may help.</param>
    private protected bool BeginNumber(IMapContext context, bool mustFit)
    {
        Drawing = null;
        Try(context, null);
        (IsAdjusting, IsCounting, _step, _asked) = (true, false, null, "");
        _typed.Clear();
        context.Say("");
        Put(context);
        if (_problem == null || !mustFit)
        {
            return true;
        }

        context.Say(_problem, true);
        (IsAdjusting, _problem) = (false, null);
        return false;
    }

    private protected string Text(string name, string english, params ReadOnlySpan<object> values)
    {
        return texts.Text(name, english, values);
    }

    // ---------------------------------------------------------------------------------------------------------

    private void TakeHandedOver(IMapContext context)
    {
        var options = context.State.ShapeOptions.GetValueOrDefault(Id, PropertyMap.Empty);
        if (options[FromFace] is not { } json)
        {
            return;
        }

        context.State.ShapeOptions[Id] = options.Without(FromFace);
        Forget();
        if (JsonSerializer.Deserialize<string>(json)?.Split(' ') is [var block, var face] && StableId.TryParse(block, out var id) && int.TryParse(face, out var number)
            && OutlineSource.OfFace(context, id, number) is { } source)
        {
            Take(context, source);
        }
    }

    private void Draw(IMapContext context, InputFrame input)
    {
        var drawing = Drawing!;
        // Twice at the same place on a block means the face, as with the block tool.
        if (drawing.Lines == 0 && Source == null && context.HasPointer && !context.View.IsFlat && drawing.Plane is { Face: { } face } plane && plane.Block != StableId.None
            && input.IsMouseButtonJustPressed(MouseButton.Left) && _sinceClick <= LineDrawing.DoubleClick && Vector2.Distance(_pressed, input.Pointer) <= LineDrawing.DoubleClickReach)
        {
            input.ConsumeMouse();
            Drawing = null;
            if (OutlineSource.OfFace(context, plane.Block, face) is { } source)
            {
                Take(context, source);
            }

            return;
        }

        switch (drawing.Update(context, input))
        {
            case DrawingState.GivenUp:
                Forget();
                break;
            case DrawingState.Done:
                Take(context, drawing);
                break;
            default:
                Try(context, DrawsWay(context) ? Request(context, true) : null);
                break;
        }

        _pointer = context.HasPointer ? input.Pointer : _pointer;
    }

    private void Adjust(IMapContext context, InputFrame input)
    {
        var keys = MapKeys.Of(context);
        if (_step != null && !IsNewest(context))
        {
            Forget(); // Undone, or something else was done to the level.
            return;
        }

        _pointer = context.HasPointer ? input.Pointer : _pointer;
        if (keys.IsPressed(input, MapKeys.Cancel, true))
        {
            TakeBack(context);
            input.ConsumeAll();
            return;
        }

        if (CanCount(context) && keys.IsPressed(input, MapKeys.Counts))
        {
            IsCounting = !IsCounting;
            _typed.Clear();
            input.ConsumeKeyboard();
        }

        if (context.Scroll != 0)
        {
            _typed.Clear();
            Scroll(context, context.Scroll, input.Raw.IsShiftHeld());
            Put(context);
        }
        else if (_typed.Take(input))
        {
            input.ConsumeKeyboard();
            if (_typed.Value is { } number)
            {
                Type(context, number);
                Put(context);
            }
        }

        var isClicked = context.HasPointer && input.IsMouseButtonJustPressed(MouseButton.Left);
        if (!isClicked && !keys.IsPressed(input, MapKeys.Build, true))
        {
            return;
        }

        input.ConsumeAll();
        End(context);
    }

    private void End(IMapContext context)
    {
        if (_problem != null)
        {
            _hasRefused = true;
            context.Say(_problem, true); // Never something else than what the number says.
            return;
        }

        Forget();
    }

    private bool IsNewest(IMapContext context)
    {
        return ReferenceEquals(context.Session.History.Undo.LastOrDefault(), _step);
    }

    /// <summary>Builds it, or builds it again. When that cannot be done, what is there stays, and the number is shown as wrong.</summary>
    private void Put(IMapContext context)
    {
        if (Request(context, false) is not { } request || request == _asked)
        {
            return;
        }

        _asked = request;
        var session = context.Session;
        var isNew = _step == null;
        var result = isNew ? context.Editor.ExecuteJson(session, request) : context.Editor.Amend(session, request);
        _problem = result.Ok ? null : result.Error is { } error ? $"{error.Message} {error.Hint}".TrimEnd() : Text("outline.no", "It cannot be built.");
        if (!result.Ok)
        {
            return;
        }

        if (_hasRefused)
        {
            _hasRefused = false;
            context.Say(""); // It fits now.
        }

        _step = session.History.Undo[^1];
        session.Selection = SelectTool.Outermost(context, _step.Changes.Where(change => change.Kind == ChangeKind.EntityCreated).Select(change => change.EntityId));
    }

    private void TakeBack(IMapContext context)
    {
        if (_step != null && IsNewest(context))
        {
            context.Editor.Undo(context.Session);
        }

        Forget();
    }

    private void Forget()
    {
        (Drawing, Source, IsAdjusting, IsCounting, _step, _asked, _problem, _dot) = (null, null, false, false, null, "", null, null);
        (_preview, _previewOf, _hasRefused) = (null, "", false);
        _typed.Clear();
        Reset();
    }
}
