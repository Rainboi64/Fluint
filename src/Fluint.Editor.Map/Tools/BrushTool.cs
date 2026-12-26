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
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Editor.Map.Tools;

/// <summary>Paints copies of a prefab, on whatever is under the mouse: a click plants one, dragging a line of them.</summary>
/// <remarks>
///     It only knows the stroke. What becomes of that is the matter of <see cref="IStrokes" />, which it asks for the preview, and of
///     the operation <c>paint</c>, which it runs at the end. The level is not touched before.
/// </remarks>
/// <param name="strokes">Null when no loaded module plans strokes.</param>
/// <param name="project">Where the prefabs are.</param>
/// <param name="texts">The translations.</param>
public sealed class BrushTool(IStrokes? strokes = null, IVirtualFileSystem? project = null, ILocalizationManager? texts = null) : IMapTool, IToolSettings
{
    public const string ToolId = "brush";

    // How far the hand has to go before it is no click any more, and between two points of a stroke, in points of the screen.
    private const float ClickReach = 4, PointReach = 3;

    // A line drawn by hand may be out by this much, in points of the screen, when points that add nothing are left out.
    private const float Smoothness = 1.5f;

    // The largest width and spacing there is.
    private const float MostMetres = 1000;

    private readonly List<Vector3> _hand = [];
    private MapHit _first;
    private (long Project, IReadOnlyList<string> Names) _known = (-1, []);
    private MapHit? _hover;
    private bool _isDown;
    private Vector2 _pressed, _last;
    private ImmutableArray<Pose> _plan = [];
    private (Brush? Brush, long Level, ImmutableArray<Vector3> Points) _planOf;
    private ImmutableArray<Vector3> _points = [];
    private string? _problem;

    public string Id => ToolId;

    public string Title => "Brush";

    public PanelIcon Icon => Icons.Brush;

    public Key Shortcut => Key.P;

    public int Order => 20;

    public string Hint(IMapContext context)
    {
        var brush = context.State.Brush;
        if (brush.Prefab.Length == 0)
        {
            return "Choose a prefab in the panel Details";
        }

        var name = LevelFiles.PrefabNameOf(brush.Prefab);
        return _isDown
            ? _problem ?? $"{_plan.Length} × {name}   Scroll: {(brush.Width > 0 ? "width" : "distance")} {Snapping.Metres(brush.Width > 0 ? brush.Width : brush.Spacing)}   Shift: straight   {MapKeys.Of(context).NameOf(MapKeys.Cancel)}: give up"
            : $"Click or drag to plant {name}   Shift: straight   {MapKeys.Command}: no snapping";
    }

    public void Update(IMapContext context, InputFrame input)
    {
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
        _hover = context.HasPointer && (input.MouseAvailable || _isDown) && brush.Prefab.Length > 0 ? Surface(context, input.Pointer, brush) : null;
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
            Finish(context);
        }

        input.ConsumeMouse();
    }

    public void Draw(IMapContext context, IMapPainter painter)
    {
        var brush = context.State.Brush;
        if (!_isDown)
        {
            DrawHover(painter, brush);
            return;
        }

        var color = _problem == null ? ThemeColor.Pending : ThemeColor.Problem;
        for (var i = 0; i + 1 < _points.Length; i++)
        {
            painter.Line(_points[i], _points[i + 1], color, 2);
        }

        foreach (var pose in _plan)
        {
            DrawPlanted(painter, pose.Position, pose.DirectionToWorld(new Layer.Levels.Geometry.Double3(0, 1, 0)).ToVector3(), color);
        }
    }

    public string? OtherWords => texts.Text("tool.brush.words", "paint plant scatter");

    public IReadOnlyList<WheelSlice> WheelOf(IMapContext context)
    {
        var brush = context.State.Brush;
        var slices = new List<WheelSlice> { new("prefab", texts.Text("wheel.prefab", "Prefab"), Key.P, null) { Place = WheelPlace.Down, Problem = ProblemOf(context) } };
        var letters = WheelChoices.LettersOf(Prefabs());
        slices.AddRange(WheelChoices.Of("prefab", Prefabs().Select((name, index) => (name, name, letters[index], name)), name => name == ShortOf(brush.Prefab), name => Set("prefab", name)));
        AddMetres("width", texts.Text("wheel.width", "Width"), Key.W, WheelPlace.DownLeft, brush.Width, 0, 1, 2, 5, 10, 20);
        AddMetres("spacing", texts.Text("wheel.spacing", "Distance"), Key.D, WheelPlace.Left, brush.Spacing, 0.5f, 1, 2, 5, 10);
        return slices;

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
        return _isDown;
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
        if (brush.Prefab.Length == 0 || strokes == null)
        {
            context.Say(strokes == null ? "Nothing can be painted, because the module that plans strokes is not loaded." : "Choose a prefab in the panel Details first.", true);
            return;
        }

        _first = Snapped(context, pointer, brush);
        _hand.Clear();
        _hand.Add(Surface(context, pointer, brush).Point);
        (_isDown, _pressed, _last, _points) = (true, pointer, pointer, [_first.Point]);
        Plan(context);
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

        if (input.Raw.IsShiftHeld())
        {
            _points = [_first.Point, Snapped(context, pointer, brush).Point];
        }
        else if (_hand.Count > 1 && Vector2.Distance(pointer, _pressed) >= ClickReach || _points.Length > 1)
        {
            _points = Simplified(_hand, context.View.MetresPerPoint(_first.Point) * Smoothness);
        }
    }

    private void Finish(IMapContext context)
    {
        var (brush, points, problem) = (context.State.Brush, _points, _problem);
        Forget();
        if (problem != null)
        {
            context.Say(problem, true);
            return;
        }

        var before = context.Session.History.Undo.LastOrDefault();
        if (context.ExecuteJson(Request(brush, points)) != null)
        {
            SelectPainted(context, before);
        }
    }

    private static string Request(Brush brush, ImmutableArray<Vector3> points)
    {
        return LevelJson.Serialize(new
        {
            op = "paint", prefab = brush.Prefab, points, spacing = brush.Spacing, width = brush.Width, chance = brush.Chance, upright = brush.Upright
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
        try
        {
            _plan = strokes!.Plan(context.Document, new Stroke(now.Brush, _points));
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
        return context.PickSurface(pointer, thing => strokes?.CanPaintOn(context.Document, thing, brush.Prefab) != false);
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
            var again = strokes!.SurfaceFor(context.Document, brush.Prefab).Find(snapped);
            if (again is not { } found || (found.Position - snapped).Length() > 0.001f)
            {
                return hit;
            }
        }

        return hit with { Point = snapped };
    }

    // Leaves out points that are nearly on the line between their neighbours (Ramer, Douglas and Peucker).
    private static ImmutableArray<Vector3> Simplified(List<Vector3> points, float tolerance)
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

            if (isKept.Count(kept => kept) <= Stroke.MostPoints)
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
        if (brush.Width <= 0)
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
        var (values, brush) = (Values(), context.State.Brush);
        return [.. values.Values.Select(info => new ToolSetting(info, info.Name == "prefab" ? JsonSerializer.Serialize(ShortOf(brush.Prefab)) : values.Get(brush, info.Name)))];
    }

    public string? Set(IMapContext context, string name, string json)
    {
        using var value = JsonDocument.Parse(json);
        var brush = context.State.Brush with { };
        if (Values().Set(brush, name, value.RootElement) is { } problem)
        {
            return problem;
        }

        context.State.Brush = name == "prefab" ? brush with { Prefab = LevelFiles.PrefabPathFor(brush.Prefab) } : brush;
        return null;
    }

    public string? ProblemOf(IMapContext context)
    {
        return context.State.Brush.Prefab.Length == 0 && Prefabs().Count == 0 ? "There is no prefab in this project yet. Select what should be painted, and make a prefab of it." : null;
    }

    private DescribedValues Values()
    {
        return DescribedValues.Of(typeof(Brush), source => source == "prefab" ? Prefabs() : null);
    }

    // Asked for on every frame, and it looks into folders.
    private IReadOnlyList<string> Prefabs()
    {
        if (project != null && _known.Project != project.Revision)
        {
            _known = (project.Revision, [.. LevelFiles.Everywhere(project).Where(file => LevelFiles.IsPrefab(file.Name)).Select(file => ShortOf(file.Path)).Order(StringComparer.OrdinalIgnoreCase)]);
        }

        return _known.Names;
    }

    // Short where that is enough to find it again.
    private static string ShortOf(string path)
    {
        var name = LevelFiles.PrefabNameOf(path);
        return LevelFiles.PrefabPathFor(name).Equals(path, StringComparison.OrdinalIgnoreCase) ? name : path;
    }
}
