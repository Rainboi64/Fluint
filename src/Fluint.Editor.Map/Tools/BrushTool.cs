//
// BrushTool.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;
using Fluint.Editor.Map.Panels;
using Fluint.Editor.Map.Scene;
using Fluint.Layer.Ecs;
using Fluint.Layer.Editor.Tools;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using Fluint.Layer.Values;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Editor.Map.Tools;

/// <summary>Paints with a script, on whatever is under the mouse: a click, a line, an area, or an area that is pulled up.</summary>
/// <remarks>
///     It only knows the stroke. What becomes of that is the matter of <see cref="IStrokes" />, which it asks for the preview, and of
///     the operation <c>paint</c>, which it runs at the end. The level is not touched before.
/// </remarks>
/// <param name="strokes">Null when no loaded module plans strokes.</param>
/// <param name="calculator">Knows what a script takes. Null when no loaded module does.</param>
/// <param name="project">Where the scripts are.</param>
/// <param name="runner">Starts a script that is held.</param>
/// <param name="player">Tells it where it is held.</param>
/// <param name="scripts">The same while the level plays.</param>
/// <param name="texts">The translations.</param>
public sealed class BrushTool(IStrokes? strokes = null, IGrowthCalculator? calculator = null, IVirtualFileSystem? project = null, IScriptRunner? runner = null, IRunPlayer? player = null,
    ILevelScripts? scripts = null, ILocalizationManager? texts = null) : IMapTool, IToolSettings
{
    public const string ToolId = "brush";

    // How far the hand has to go before it is no click any more, and between two points of a stroke, in points of the screen.
    private const float ClickReach = 4, PointReach = 3;

    // A line drawn by hand may be out by this much, in points of the screen, when points that add nothing are left out.
    private const float Smoothness = 1.5f;

    // The largest width and spacing there is.
    private const float MostMetres = 1000;

    private static readonly (string, string, Key, float)[] Strengths = [("quarter", "25 %", Key.D2, 0.25f), ("half", "50 %", Key.D5, 0.5f), ("full", "100 %", Key.D1, 1)];

    private readonly List<Vector3> _hand = [];
    private readonly HeldScript _held = new(runner, player, scripts);
    private MapHit _first;
    private (long Project, IReadOnlyList<string> Names, HashSet<string> Held) _known = (-1, [], []);
    private MapHit? _hover;
    private bool _isDown, _isStraight;
    private Vector2 _pressed, _last;
    private ImmutableArray<Planted> _plan = [];
    private (Brush? Brush, long Level, ImmutableArray<Vector3> Points) _planOf;
    private ImmutableArray<Vector3> _points = [];
    private string? _problem;
    private LevelUndoStep? _pulledAfter;
    private bool _isPulling;

    public string Id => ToolId;

    public string Title => "Brush";

    public PanelIcon Icon => Icons.Brush;

    public Key Shortcut => Key.P;

    public int Order => 20;

    public string Hint(IMapContext context)
    {
        var brush = context.State.Brush;
        if (brush.Script.Length == 0)
        {
            return "Choose a script in the panel Details";
        }

        var keys = MapKeys.Of(context);
        if (IsHeld(brush.Script))
        {
            return _isDown ? $"Let go to end   {keys.NameOf(MapKeys.Cancel)}: give up" : $"Hold the button down to use {ScriptFiles.NameOf(brush.Script)}   Scroll: size {Snapping.Metres(brush.Width)}";
        }

        var (name, cancel) = (ScriptFiles.TitleOf(brush.Script), keys.NameOf(MapKeys.Cancel));
        return _isDown ? _problem ?? $"{(brush.Kind == StrokeKind.Point && _points.Length > 0 ? $"{_plan.Length} × {name}   Scroll: {(brush.Width > 0 ? "width" : "distance")} {Snapping.Metres(brush.Width > 0 ? brush.Width : brush.Spacing)}   " : "")}Shift: straight   {cancel}: give up"
            : brush.Kind switch
            {
                StrokeKind.Point => $"Click or drag to plant {name}   Shift: straight   {MapKeys.Command}: no snapping",
                StrokeKind.Line => $"Drag the line of {name}   Shift: straight   {MapKeys.Command}: no snapping",
                StrokeKind.Area => $"Drag around the area of {name}   Shift: rectangle   {MapKeys.Command}: no snapping",
                _ => $"Drag around the area of {name}, then pull it up   Shift: rectangle   {MapKeys.Command}: no snapping"
            };
    }

    public void Update(IMapContext context, InputFrame input)
    {
        if (_isPulling)
        {
            // The tool gets no input until the pulling is over, so now it is.
            _isPulling = false;
            SelectPainted(context, _pulledAfter);
            _pulledAfter = null;
        }

        var keys = MapKeys.Of(context);
        if (keys.IsPressed(input, MapKeys.Cancel, true))
        {
            // The second Esc leaves the tool.
            if (!_isDown)
            {
                context.State.Tool = SelectTool.ToolId;
            }

            Forget();
            input.ConsumeAll();
            return;
        }

        var brush = context.State.Brush;
        _hover = context.HasPointer && (input.MouseAvailable || _isDown) && brush.Script.Length > 0 ? Surface(context, input.Pointer, brush) : null;
        if (IsHeld(brush.Script))
        {
            UpdateHeld(context, input, brush);
            return;
        }

        if (!_isDown)
        {
            if (context.HasPointer && input.IsMouseButtonJustPressed(MouseButton.Left))
            {
                Press(context, input.Pointer);
                input.ConsumeMouse();
            }

            return;
        }

        if (context.Scroll != 0)
        {
            // A wide stroke gets wider, a thin one gets its things further apart. Shift means straight here, so there are no finer steps.
            var step = Snapping.ScrollStep(context, false);
            context.State.Brush = brush.Width > 0
                ? brush with { Width = Math.Clamp(Snapping.Next(brush.Width, 0, step, context.Scroll), step, MostMetres) }
                : brush with { Spacing = Math.Clamp(Snapping.Next(brush.Spacing, 0, step, context.Scroll), step, MostMetres) };
        }

        Follow(context, input);
        Plan(context);
        if (!input.Raw.IsMouseButtonHeld(MouseButton.Left))
        {
            Finish(context, input.Pointer);
        }

        input.ConsumeMouse();
    }

    public void Draw(IMapContext context, IMapPainter painter)
    {
        var brush = context.State.Brush;
        if (!_isDown || IsHeld(brush.Script))
        {
            DrawHover(painter, brush);
            return;
        }

        var color = _problem == null ? ThemeColor.Pending : ThemeColor.Problem;
        var isClosed = brush.Kind is StrokeKind.Area or StrokeKind.Volume;
        for (var i = 0; i + (isClosed ? 0 : 1) < _points.Length; i++)
        {
            painter.Line(_points[i], _points[(i + 1) % _points.Length], color, 2);
        }

        foreach (var (pose, _, _, _) in _plan)
        {
            DrawPlanted(painter, pose.Position, pose.DirectionToWorld(new Layer.Levels.Geometry.Double3(0, 1, 0)).ToVector3(), color);
        }
    }

    public string? OtherWords => texts.Text("tool.brush.words", "paint plant scatter");

    public IReadOnlyList<WheelSlice> WheelOf(IMapContext context)
    {
        var brush = context.State.Brush;
        var (isHeld, takes) = (IsHeld(brush.Script), IsHeld(brush.Script) ? [] : TakesOf(brush.Script));
        var slices = new List<WheelSlice> { new("script", texts.Text("wheel.script", "What"), Key.S, null) { Place = WheelPlace.Down, Problem = Scripts().Count > 0 ? null : ProblemOf(context) } };
        var letters = WheelChoices.LettersOf(Scripts());
        slices.AddRange(WheelChoices.Of("script", Scripts().Select((name, index) => (name, ScriptFiles.TitleOf(name), letters[index], name)), name => name == ScriptFiles.NameOf(brush.Script), name => Set("script", name)));
        if (takes.Length > 1)
        {
            AddKind(StrokeKind.Point, texts.Text("wheel.plant", "Plant"), Key.P, WheelPlace.Up);
            AddKind(StrokeKind.Line, texts.Text("wheel.line", "Line"), Key.L, WheelPlace.UpRight);
            AddKind(StrokeKind.Area, texts.Text("wheel.area", "Area"), Key.A, WheelPlace.Right);
            AddKind(StrokeKind.Volume, texts.Text("wheel.volume", "Pull up"), Key.U, WheelPlace.DownRight);
        }

        if (isHeld)
        {
            AddMetres("width", texts.Text("wheel.width", "Width"), Key.W, WheelPlace.DownLeft, brush.Width, 1, 2, 5, 10, 20);
            slices.Add(new WheelSlice("strength", texts.Text("wheel.strength", "Strength"), Key.F, null) { Place = WheelPlace.Left });
            slices.AddRange(WheelChoices.Of("strength", Strengths, value => value == brush.Strength, value => Set("strength", value)));
        }
        else if (brush.Kind == StrokeKind.Point && takes.Length > 0)
        {
            AddMetres("width", texts.Text("wheel.width", "Width"), Key.W, WheelPlace.DownLeft, brush.Width, 0, 1, 2, 5, 10, 20);
            AddMetres("spacing", texts.Text("wheel.spacing", "Distance"), Key.D, WheelPlace.Left, brush.Spacing, 0.5f, 1, 2, 5, 10);
        }

        return slices;

        void AddKind(StrokeKind kind, string title, Key letter, WheelPlace place)
        {
            if (takes.Contains(kind))
            {
                slices.Add(new WheelSlice($"stroke.{kind.ToString().ToLowerInvariant()}", title, letter, () => context.State.Brush = context.State.Brush with { Kind = kind }) { Place = place, IsSet = brush.Kind == kind });
            }
        }

        void AddMetres(string name, string title, Key letter, WheelPlace place, float now, params float[] values)
        {
            slices.Add(new WheelSlice(name, title, letter, null) { Place = place });
            var keys = WheelChoices.LettersOf(values.Select(value => Snapping.Metres(value).TrimStart('0', '.')));
            slices.AddRange(WheelChoices.Of(name, values.Select((value, index) => (Snapping.Number(value), Snapping.Metres(value), keys[index], value)), value => value == now, value => Set(name, value)));
        }

        void Set<T>(string name, T value)
        {
            if (this.Set(context, name, JsonSerializer.Serialize(value)) is { } problem)
            {
                context.Say(problem, true);
            }
        }
    }

    public bool TakesScroll(IMapContext context)
    {
        return IsHeld(context.State.Brush.Script) || (_isDown && context.State.Brush.Kind == StrokeKind.Point);
    }

    public void Cancel(IMapContext context)
    {
        Forget();
    }

    // ---------------------------------------------------------------------------------------------------------
    // The stroke
    // ---------------------------------------------------------------------------------------------------------

    private void Press(IMapContext context, Vector2 pointer)
    {
        var brush = context.State.Brush;
        if (brush.Script.Length == 0 || strokes == null)
        {
            context.Say(strokes == null ? "Nothing can be painted, because the module that plans strokes is not loaded." : "Choose a script in the panel Details first.", true);
            return;
        }

        _first = Snapped(context, pointer, brush);
        _hand.Clear();
        _hand.Add(Surface(context, pointer, brush).Point);
        (_isDown, _isStraight, _pressed, _last, _points) = (true, false, pointer, pointer, [_first.Point]);
        Plan(context);
    }

    // A script does what it does while the button is down, wherever the mouse is, also when it does not move.
    private void UpdateHeld(IMapContext context, InputFrame input, Brush brush)
    {
        if (context.Scroll != 0)
        {
            var step = Snapping.ScrollStep(context, false);
            context.State.Brush = brush = brush with { Width = Math.Clamp(Snapping.Next(brush.Width, 0, step, context.Scroll), step, MostMetres) };
        }

        if (!_isDown)
        {
            if (!context.HasPointer || !input.IsMouseButtonJustPressed(MouseButton.Left))
            {
                return;
            }

            input.ConsumeMouse();
            _isDown = _held.Begin(context, brush.Script);
            if (!_isDown)
            {
                return;
            }
        }

        if (!input.Raw.IsMouseButtonHeld(MouseButton.Left) || (_hover is { } hover && !_held.Hold(context, brush, hover)))
        {
            _held.End();
            Forget();
        }

        input.ConsumeMouse();
    }

    private void Follow(IMapContext context, InputFrame input)
    {
        var brush = context.State.Brush;
        var pointer = input.Pointer;
        if (Vector2.Distance(pointer, _last) >= PointReach && _hand.Count < Stroke.MostPoints)
        {
            _hand.Add(Surface(context, pointer, brush).Point);
            _last = pointer;
        }

        _isStraight = input.Raw.IsShiftHeld();
        if (_isStraight)
        {
            var end = Snapped(context, pointer, brush).Point;
            _points = brush.Kind is StrokeKind.Area or StrokeKind.Volume ? Rectangle(context, end, brush) : [_first.Point, end];
        }
        else if (_hand.Count > 1 && Vector2.Distance(pointer, _pressed) >= ClickReach || _points.Length > 1)
        {
            var most = brush.Kind == StrokeKind.Point ? Stroke.MostPoints : GrownFrom.MostPoints;
            _points = Simplified(_hand, context.View.MetresPerPoint(_first.Point) * Smoothness, most);
        }
    }

    private void Finish(IMapContext context, Vector2 pointer)
    {
        var (brush, points, problem, plan) = (context.State.Brush, _points, _problem, _plan);
        Forget();
        if (brush.Kind != StrokeKind.Point && points.Length < 2)
        {
            context.Say(brush.Kind == StrokeKind.Line ? "Keep the button down and drag to draw the line." : "Keep the button down and drag around the area.");
            return;
        }

        if (problem != null)
        {
            context.Say(problem, true);
            return;
        }

        var before = context.Session.History.Undo.LastOrDefault();
        if (brush.Kind != StrokeKind.Volume)
        {
            if (context.ExecuteJson(Request(brush, points, 0)) != null)
            {
                SelectPainted(context, before);
            }

            return;
        }

        // What is selected has nothing to do with it, and would be held for as long as this takes.
        context.Session.Selection = LevelSelection.Empty;
        var place = plan[0].Pose;
        (_isPulling, _pulledAfter) = (true, before);
        context.BeginAmount(new MapAmount
        {
            Label = "paint",
            Origin = place.Position,
            Along = place.DirectionToWorld(new Layer.Levels.Geometry.Double3(0, 1, 0)).ToVector3(),
            Request = height => Request(brush, points, Math.Abs(height))
        }, pointer);
    }

    private static string Request(Brush brush, ImmutableArray<Vector3> points, float height)
    {
        return LevelJson.Serialize(new
        {
            op = "paint", script = brush.Script, points, kind = brush.Kind, height, spacing = brush.Spacing, width = brush.Width, chance = brush.Chance, upright = brush.Upright
        });
    }

    private static void SelectPainted(IMapContext context, LevelUndoStep? before)
    {
        if (context.Session.History.Undo.LastOrDefault() is { } step && !ReferenceEquals(step, before))
        {
            context.Session.Selection = SelectTool.Outermost(context, step.Changes.Where(change => change.Kind == ChangeKind.EntityCreated).Select(change => change.EntityId));
        }
    }

    private void Forget()
    {
        _held.End(false); // One that was finished has ended already.
        (_isDown, _points, _plan, _problem, _hover) = (false, [], [], null, null);
        _planOf = default;
        _hand.Clear();
    }

    private void Plan(IMapContext context)
    {
        var now = (context.State.Brush, context.Document.ContentRevision, _points);
        if (_planOf.Brush == now.Brush && _planOf.Level == now.ContentRevision && _planOf.Points == now._points)
        {
            return;
        }

        _planOf = now;
        (_plan, _problem) = ([], null);
        if (now.Brush.Kind != StrokeKind.Point && _points.Length < 3 && !(now.Brush.Kind == StrokeKind.Line && _points.Length == 2))
        {
            return; // It has only begun.
        }

        try
        {
            // How high it will be is asked later.
            _plan = strokes!.Plan(context.Document, new Stroke(now.Brush, _points) { Height = 1 });
        }
        catch (LevelEditException exception)
        {
            _problem = exception.Hint == null ? exception.Message : $"{exception.Message} {exception.Hint}";
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Places
    // ---------------------------------------------------------------------------------------------------------

    private MapHit Surface(IMapContext context, Vector2 pointer, Brush brush)
    {
        return context.PickSurface(pointer, thing => IsHeld(brush.Script) || strokes?.CanPaintOn(context.Document, thing, brush.Script) != false);
    }

    // On the grid, but still on the surface. Something smaller than the grid is hit where the mouse is.
    private MapHit Snapped(IMapContext context, Vector2 pointer, Brush brush)
    {
        var hit = Surface(context, pointer, brush);
        if (context.Catch(pointer) is { } caught && Math.Abs(Vector3.Dot(caught.Point - hit.Point, hit.Direction)) < 1e-3f)
        {
            context.Caught = caught;
            return hit with { Point = caught.Point };
        }

        if (context.GridStep <= 0)
        {
            return hit;
        }

        var snapped = Snapping.Snap(hit.Point, context.GridStep);
        snapped += hit.Direction * Vector3.Dot(hit.Point - snapped, hit.Direction);
        if (hit.Id != StableId.None)
        {
            var again = strokes!.SurfaceFor(context.Document, brush.Script).Find(snapped);
            if (again is not { } found || (found.Position - snapped).Length() > 0.001f)
            {
                return hit;
            }
        }

        return hit with { Point = snapped };
    }

    private ImmutableArray<Vector3> Rectangle(IMapContext context, Vector3 end, Brush brush)
    {
        var (from, up) = (_first.Point, _first.Direction);
        // Along the walls of the world, as far as the surface allows. On a wall, one side is up.
        var side = Math.Abs(up.Y) < 0.7071f ? Vector3.Cross(Vector3.UnitY, up) : Vector3.UnitX - up * up.X;
        side = Vector3.Normalize(side);
        var other = Vector3.Cross(side, up);
        var by = end - from;
        var (a, b) = (side * Vector3.Dot(by, side), other * Vector3.Dot(by, other));
        var isOnSomething = _first.Id != StableId.None;
        var surface = isOnSomething ? strokes!.SurfaceFor(context.Document, brush.Script) : null;
        return [from, Onto(from + a), end, Onto(from + b)];

        Vector3 Onto(Vector3 corner)
        {
            return surface?.Find(corner, up) is { } found && (found.Position - corner).Length() <= by.Length() + 1 ? found.Position : corner;
        }
    }

    // Leaves out points that are nearly on the line between their neighbours (Ramer, Douglas and Peucker).
    private static ImmutableArray<Vector3> Simplified(List<Vector3> points, float tolerance, int most)
    {
        while (true)
        {
            var isKept = new bool[points.Count];
            isKept[0] = isKept[^1] = true;
            var waiting = new Stack<(int From, int To)>([(0, points.Count - 1)]);
            while (waiting.TryPop(out var part))
            {
                var (farthest, distance) = (-1, tolerance);
                for (var i = part.From + 1; i < part.To; i++)
                {
                    var line = points[part.To] - points[part.From];
                    var length = line.LengthSquared();
                    var along = length > 0 ? Math.Clamp(Vector3.Dot(points[i] - points[part.From], line) / length, 0, 1) : 0;
                    var away = (points[i] - points[part.From] - line * along).Length();
                    if (away > distance)
                    {
                        (farthest, distance) = (i, away);
                    }
                }

                if (farthest >= 0)
                {
                    isKept[farthest] = true;
                    waiting.Push((part.From, farthest));
                    waiting.Push((farthest, part.To));
                }
            }

            if (isKept.Count(kept => kept) <= most)
            {
                return [.. points.Where((_, i) => isKept[i])];
            }

            tolerance *= 1.5f;
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // The picture
    // ---------------------------------------------------------------------------------------------------------

    private void DrawHover(IMapPainter painter, Brush brush)
    {
        if (_hover is not { } hover)
        {
            return;
        }

        DrawPlanted(painter, hover.Point, brush.Upright ? Vector3.UnitY : hover.Direction, ThemeColor.Pending);
        if ((brush.Kind != StrokeKind.Point && !IsHeld(brush.Script)) || brush.Width <= 0)
        {
            return;
        }

        // As wide as the stroke, lying on the surface.
        const int parts = 32;
        var up = hover.Direction;
        var side = Vector3.Normalize(Vector3.Cross(up, Math.Abs(up.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
        var other = Vector3.Cross(up, side);
        Vector3 At(int i)
        {
            var (sin, cos) = MathF.SinCos(i * MathF.Tau / parts);
            return hover.Point + (side * cos + other * sin) * (brush.Width * 0.5f);
        }

        for (var i = 0; i < parts; i++)
        {
            painter.Line(At(i), At(i + 1), ThemeColor.Pending);
        }
    }

    // A pin: where it stands and which way is up. As large on the screen wherever it is, so that far ones can be seen.
    private static void DrawPlanted(IMapPainter painter, Vector3 at, Vector3 up, ThemeColor color)
    {
        const float height = 14;
        painter.Line(at, at + up * (height * painter.View.MetresPerPoint(at)), color, 2);
        if (painter.View.TryToScreen(at, out var foot))
        {
            var half = new Vector2(2, 2);
            painter.Fill(foot - half, foot + half, color);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // The settings
    // ---------------------------------------------------------------------------------------------------------

    public IReadOnlyList<ToolSetting> SettingsOf(IMapContext context)
    {
        var brush = context.State.Brush;
        ImmutableArray<StrokeKind> takes = IsHeld(brush.Script) ? [] : TakesOf(brush.Script);
        var values = DescribedValues.Of(typeof(Brush), source => source == "script" ? Scripts() : null);
        var found = new List<ToolSetting>();
        foreach (var info in values.Values)
        {
            switch (info.Name)
            {
                case "script":
                    found.Add(new ToolSetting(info, JsonSerializer.Serialize(ScriptFiles.NameOf(brush.Script))));
                    break;
                case "width" or "upright" or "strength" when IsHeld(brush.Script):
                    found.Add(new ToolSetting(info, values.Get(brush, info.Name)));
                    break;
                case "kind" when takes.Length > 1:
                    // Only what fits the script.
                    found.Add(new ToolSetting(info with { Choices = [.. takes.Select(kind => JsonNamingPolicy.SnakeCaseLower.ConvertName(kind.ToString()))] }, values.Get(brush, info.Name)));
                    break;
                case "spacing" or "width" or "chance" when brush.Kind == StrokeKind.Point && takes.Length > 0:
                case "upright" when takes.Length > 0:
                    found.Add(new ToolSetting(info, values.Get(brush, info.Name)));
                    break;
            }
        }

        return found;
    }

    public string? Set(IMapContext context, string name, string json)
    {
        var values = DescribedValues.Of(typeof(Brush), source => source == "script" ? Scripts() : null);
        using var value = JsonDocument.Parse(json);
        var brush = context.State.Brush with { };
        if (values.Set(brush, name, value.RootElement) is { } problem)
        {
            return problem;
        }

        if (name == "script")
        {
            brush = brush with { Script = ScriptFiles.PathFor(brush.Script) };
            if (IsHeld(brush.Script))
            {
                context.State.Brush = brush with { Width = brush.Width > 0 ? brush.Width : 2 };
                return null;
            }

            var takes = TakesOf(brush.Script);
            brush = takes.Length == 0 || takes.Contains(brush.Kind) ? brush : brush with { Kind = takes[0] };
        }

        context.State.Brush = brush;
        return null;
    }

    public string? ProblemOf(IMapContext context)
    {
        var script = context.State.Brush.Script;
        if (script.Length == 0)
        {
            return Scripts().Count > 0 ? null : "There is no script yet that grows something or has the event \"held\".";
        }

        if (IsHeld(script))
        {
            return null;
        }

        try
        {
            calculator?.TakesOf(script);
            return null;
        }
        catch (LevelEditException exception)
        {
            return exception.Code == "script_grows_nothing" ? $"{script} cannot be a brush. It needs the event \"held\", or one that grows something, such as \"grow-from-point\"."
                : exception.Hint == null ? exception.Message : $"{exception.Message} {exception.Hint}";
        }
    }

    private ImmutableArray<StrokeKind> TakesOf(string script)
    {
        try
        {
            return script.Length == 0 || calculator == null ? [] : calculator.TakesOf(script);
        }
        catch (LevelEditException)
        {
            return []; // ProblemOf says why.
        }
    }

    /// <summary>Whether a script says itself what happens while the button is down. All others grow something from the stroke.</summary>
    private bool IsHeld(string script)
    {
        Scripts();
        return _known.Held.Contains(script);
    }

    // Asked for on every frame, and it looks into folders.
    private IReadOnlyList<string> Scripts()
    {
        if (project != null && _known.Project != project.Revision)
        {
            var held = (scripts?.ThatHear(ScriptSignal.Held) ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);
            _known = (project.Revision, [.. ScriptFiles.In(project).Select(file => file.Path).Where(path => held.Contains(path) || TakesOf(path).Length > 0).Select(ScriptFiles.NameOf).Order(StringComparer.OrdinalIgnoreCase)], held);
        }

        return _known.Names;
    }
}
