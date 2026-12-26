//
// ViewPanel.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Fluint.Editor.Map.Tools;
using Fluint.Editor.Map.Ui;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Localization;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Panels;

/// <summary>A view of the level: grid, level, the marks of the tool, the axes and a scale. It can be open as often as somebody likes.</summary>
/// <remarks>
///     The direction and the look of a view are the state of its copy, so they are part of the layout, and the layout undoes them. The
///     camera is its note, see <see cref="OpenViews" />.
/// </remarks>
public sealed class ViewPanel(ModulePacket packet, ILocalizationManager texts) : MapPanel(packet, texts), IEditorPanel
{
    private const float LeastSpacing = 9;

    // Over faces that hide the grid it is drawn once more, faintly.
    private const float CoveredGrid = 0.2f;

    // From before a view could look in any direction. The numbers are those of the workspaces.
    private readonly Dictionary<string, string> _former = new()
    {
        ["map.top"] = "map.view#1:top", ["map.3d"] = "map.view#2:3d", ["map.front"] = "map.view#3:front", ["map.side"] = "map.view#4:left"
    };

    private readonly JsonElement[] _states = [.. LevelViews.All.Select(view => MapViews.StateOf(new MapViewInfo(view)))];

    private PanelVariant[] _variants = [];

    public override string Id => MapViews.Panel;

    public override string Title => Text("view.title", "View");

    public override bool IsView => true;

    public bool AllowsCopies => true;

    public IReadOnlyDictionary<string, string> FormerIds => _former;

    // Asked for on every frame, for every copy. New ones only when the language has changed, and one title is enough to see that.
    public IReadOnlyList<PanelVariant> Variants
    {
        get
        {
            if (_variants.Length == 0 || _variants[0].Title != TitleOf(LevelViews.All[0]))
            {
                _variants = [.. LevelViews.All.Select((view, i) => new PanelVariant(LevelViews.NameOf(view), TitleOf(view), _states[i]))];
            }

            return _variants;
        }
    }

    public string TitleOf(JsonElement state)
    {
        return TitleOf(MapViews.From(state).Direction);
    }

    public IReadOnlyList<WheelSlice> WheelOf(string panel)
    {
        return Window is { } window && MapViews.ViewIn(panel) is { } view ? window.Controller.WheelOf(view) : [];
    }

    private string TitleOf(LevelView view)
    {
        return Texts.NameOf(view);
    }

    internal override void Draw(IPanelUi ui, MapWindow window)
    {
        var map = window.Controller;
        if (MapViews.ViewIn(ui.Panel) is not { } id)
        {
            return;
        }

        ui.Canvas("view", 0, canvas => Draw(canvas, window, id), Text("view.description", "A view of the level. The command map-screenshot makes a picture of it."));
        if (map.ActiveTool is { } tool && tool.Carried(map) is { } carried && map.Document.Registry.TryGetEntity(carried, out var entity)
            && ui.Offer(new PanelDrag(PanelDrag.Item, carried.ToString(), map.Document.NameOf(entity)), true))
        {
            tool.Cancel(map);
        }

        if (ui.Accept(drop => window.Placing.Ask(id, drop)) != null)
        {
            window.Placing.Drop();
        }

        window.Menu.Show(ui, map.MenuView == id);
        map.MaterialMenu.Show(ui, id);
        window.Looks.Show(ui, id, map.LookMenuView == id);
    }

    private static void Draw(ICanvas canvas, MapWindow window, string id)
    {
        var map = window.Controller;
        var pane = new MapPane(canvas.Position, canvas.Size);
        map.State.Panes[id] = pane;
        var view = map.ViewOf(id)!;
        var step = map.Session.Grid.Size;
        canvas.Fill(Vector2.Zero, canvas.Size, ThemeColor.Pane);
        var (isFinished, isActive) = (map.IsFinished(id), map.State.ActiveView == id || !window.HasSeveralViews);
        if (view.IsFlat && !isFinished)
        {
            DrawGrid(canvas, view, step);
        }

        canvas.Image(window.Renderer.Draw(view, canvas.Scale, step, map.State.LookOf(id), map.State.Views.GetValueOrDefault(id)?.ShowsHidden == true), Vector2.Zero, canvas.Size);
        if (isFinished)
        {
            map.Draw(new MapPainter(canvas, view));
            window.Looks.Draw(canvas, id, window.TitleOf(view.Direction), isActive);
            return;
        }

        if (view.IsFlat && window.Renderer.IsCovering(id))
        {
            DrawGrid(canvas, view, step, CoveredGrid);
        }

        if (map.Document.IsPrefab)
        {
            DrawZero(canvas, view);
        }

        map.Draw(new MapPainter(canvas, view));
        DrawAxes(canvas, view);
        window.Looks.Draw(canvas, id, window.TitleOf(view.Direction), isActive);
        // In Edit mode every view has a frame in the colour of what is picked, so that nobody has to wonder.
        if (map.Edit.IsOn)
        {
            const ThemeColor color = ThemeColor.Accent;
            var (across, down) = (new Vector2(canvas.Size.X, 1), new Vector2(1, canvas.Size.Y));
            canvas.Fill(Vector2.Zero, across, color);
            canvas.Fill(Vector2.Zero, down, color);
            canvas.Fill(canvas.Size - across, canvas.Size, color);
            canvas.Fill(canvas.Size - down, canvas.Size, color);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Grid
    // ---------------------------------------------------------------------------------------------------------

    private static void DrawGrid(ICanvas canvas, MapView view, float size, float strength = 1)
    {
        var levels = GridSteps(size).Where(step => step / view.Camera.Zoom >= LeastSpacing).Take(3).ToList();
        ReadOnlySpan<ThemeColor> colors = [ThemeColor.GridMinor, ThemeColor.GridMajor, ThemeColor.GridCoarse];
        // Zoomed in, the snapping grid is the fine one. Zoomed out, the first that can still be told apart is.
        for (var i = 0; i < levels.Count; i++)
        {
            Lines(levels[i], i + 1 < levels.Count ? levels[i + 1] : float.PositiveInfinity, colors[i]);
        }

        Axis((int)view.Across, (int)view.Along);
        Axis((int)view.Along, (int)view.Across);
        return;

        void Lines(float step, float skip, ThemeColor color)
        {
            for (var direction = 0; direction < 2; direction++)
            {
                var axis = direction == 0 ? (int)view.Across : (int)view.Along;
                var (a, b) = (view.ToWorld(Vector2.Zero)[axis], view.ToWorld(view.Size)[axis]);
                var (low, high) = (Math.Min(a, b), Math.Max(a, b));
                for (var n = MathF.Ceiling(low / step); n * step <= high; n++)
                {
                    // The coarser grid draws its own lines; twice on the same spot would be too bright.
                    var part = n * step / skip;
                    if (float.IsFinite(skip) && Math.Abs(part - MathF.Round(part)) < 1e-3f)
                    {
                        continue;
                    }

                    var world = Vector3.Zero;
                    world[axis] = n * step;
                    Across(direction, view.ToScreen(world)[direction], color, 1);
                }
            }
        }

        // The line where one coordinate is 0 is the other axis, in its colour.
        void Axis(int zero, int color)
        {
            var direction = zero == (int)view.Across ? 0 : 1;
            Across(direction, view.ToScreen(Vector3.Zero)[direction], ThemeColor.AxisX + color, 0.5f);
        }

        // Exactly one row of pixels, never two half ones.
        void Across(int direction, float at, ThemeColor color, float opacity)
        {
            var density = canvas.Scale[direction];
            var from = MathF.Round((canvas.Position[direction] + at) * density) / density - canvas.Position[direction];
            var to = from + Math.Max(1, MathF.Floor(density)) / density;
            var (min, max) = (Vector2.Zero, canvas.Size);
            (min[direction], max[direction]) = (from, to);
            canvas.Fill(min, max, color, opacity * strength);
        }
    }

    // Below a metre the steps double, like the grid sizes do. From there on people count in tens.
    private static IEnumerable<float> GridSteps(float size)
    {
        for (var step = size; step < 1; step *= 2)
        {
            yield return step;
        }

        for (var step = Math.Max(size, 1); step < 1e6f; step *= size > 1 ? 8 : 10)
        {
            yield return step;
        }
    }

    // In a prefab the zero point is where a copy is placed: a ring around it, below what the tools draw.
    private static void DrawZero(ICanvas canvas, MapView view)
    {
        const int sides = 20;
        const float radius = 6;
        if (!view.TryToScreen(Vector3.Zero, out var center))
        {
            return;
        }

        for (var i = 0; i < sides; i++)
        {
            canvas.Line(On(i), On(i + 1), ThemeColor.Text, 1.4f);
        }

        canvas.Fill(center - new Vector2(1.5f, 1.5f), center + new Vector2(1.5f, 1.5f), ThemeColor.Text, 1, 1.5f);
        return;

        Vector2 On(int side)
        {
            var angle = side * MathF.Tau / sides;
            return center + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * radius;
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Axes, scale
    // ---------------------------------------------------------------------------------------------------------

    private static void DrawAxes(ICanvas canvas, MapView view)
    {
        var origin = new Vector2(26, canvas.Size.Y - 26);
        if (view.IsFlat)
        {
            // The arrows point to where the coordinates grow: downwards for z in the top view, to the left for x from the back.
            var direction = new Vector2(view.Right[(int)view.Across], -view.Up[(int)view.Along]);
            var start = origin + new Vector2(direction.X < 0 ? 22 : 0, direction.Y > 0 ? -22 : 0);
            Arrow(start with { Y = origin.Y }, new Vector2(direction.X, 0), (int)view.Across);
            Arrow(start with { X = origin.X }, new Vector2(0, direction.Y), (int)view.Along);
            DrawScale(canvas, view, new Vector2(72, canvas.Size.Y - 20));
            return;
        }

        origin += new Vector2(8, -8);
        for (var axis = 0; axis < 3; axis++)
        {
            var world = ((LevelAxis)axis).ToVector();
            Arrow(origin, new Vector2(Vector3.Dot(world, view.Right), -Vector3.Dot(world, view.Up)), axis);
        }

        return;

        void Arrow(Vector2 from, Vector2 direction, int axis)
        {
            var color = ThemeColor.AxisX + axis;
            var to = from + direction * 22;
            canvas.Line(from, to, color, 1.6f);
            canvas.Text(to + direction * 8 - new Vector2(3, 7), "xyz"[axis].ToString(), color);
        }
    }

    // A bar with a round length between 50 and 125 points.
    private static void DrawScale(ICanvas canvas, MapView view, Vector2 at)
    {
        var length = MathF.Pow(10, MathF.Floor(MathF.Log10(125 * view.Camera.Zoom)));
        foreach (var factor in (ReadOnlySpan<float>)[5, 2])
        {
            if (length * factor / view.Camera.Zoom <= 125)
            {
                length *= factor;
                break;
            }
        }

        var points = length / view.Camera.Zoom;
        canvas.Line(at, at + new Vector2(points, 0), ThemeColor.Muted, 1.4f);
        canvas.Line(at - new Vector2(0, 4), at + new Vector2(0, 4), ThemeColor.Muted, 1.4f);
        canvas.Line(at + new Vector2(points, -4), at + new Vector2(points, 4), ThemeColor.Muted, 1.4f);
        canvas.Text(at + new Vector2(points + 8, -7), length >= 0.01f ? Snapping.Metres(length) : $"{length * 1000:0.#} mm", ThemeColor.Muted);
    }
}
