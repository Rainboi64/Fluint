//
// ViewPanel.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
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

/// <summary>One view of the level: grid, level, the marks of the tool, the axes and a scale.</summary>
public abstract class ViewPanel(LevelView kind, ModulePacket packet, ILocalizationManager texts) : MapPanel(packet, texts)
{
    private const float LeastSpacing = 9;

    // Over faces that hide the grid it is drawn once more, faintly.
    private const float CoveredGrid = 0.35f;

    public override string Id => IdOf(kind);

    public override bool IsView => true;

    /// <summary>The panel that shows a view.</summary>
    public static string IdOf(LevelView kind)
    {
        return kind == LevelView.Perspective ? "map.3d" : $"map.{kind.ToString().ToLowerInvariant()}";
    }

    internal override void Draw(IPanelUi ui, MapWindow window)
    {
        var map = window.Controller;
        ui.Canvas("view", 0, canvas => Draw(canvas, window), Text("view.description", "A view of the level. The command map-screenshot makes a picture of it."));
        if (ui.Accept(drop => window.Placing.Ask(kind, drop)) != null)
        {
            window.Placing.Drop();
        }

        window.Menu.Show(ui, map.MenuView == kind);
        window.Looks.Show(ui, kind, map.LookMenuView == kind);
    }

    private void Draw(ICanvas canvas, MapWindow window)
    {
        var map = window.Controller;
        var pane = new MapPane(canvas.Position, canvas.Size);
        map.State.Panes[kind] = pane;
        var view = map.ViewOf(kind)!;
        var step = map.Session.Grid.Size;
        canvas.Fill(Vector2.Zero, canvas.Size, ThemeColor.Pane);
        if (view.IsFlat)
        {
            DrawGrid(canvas, view, step);
        }

        canvas.Image(window.Renderer.Draw(view, canvas.Scale, step, map.State.LookOf(kind)), Vector2.Zero, canvas.Size);
        if (view.IsFlat && window.Renderer.IsCovering(kind))
        {
            DrawGrid(canvas, view, step, CoveredGrid);
        }

        if (map.Document.IsPrefab)
        {
            DrawZero(canvas, view);
        }

        map.Draw(new MapPainter(canvas, view));
        DrawAxes(canvas, view);
        window.Looks.Draw(canvas, kind, Title);
        // In Edit mode every view has a frame in the colour of what is picked, so that nobody has to wonder.
        if (map.Edit.IsOn || (map.State.ActiveView == kind && window.HasSeveralViews))
        {
            var color = map.Edit.IsOn ? ThemeColor.Accent : ThemeColor.Faint;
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
            Arrow(origin, new Vector2(1, 0), (int)view.Across);
            // The arrow points to where the coordinate grows: upwards for y, downwards for z in the top view.
            var down = view.Along == LevelAxis.Z;
            Arrow(down ? origin - new Vector2(0, 22) : origin, new Vector2(0, down ? 1 : -1), (int)view.Along);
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

public sealed class TopPanel(ModulePacket packet, ILocalizationManager texts) : ViewPanel(LevelView.Top, packet, texts)
{
    public override string Title => Texts.NameOf(LevelView.Top);
}

public sealed class SpatialPanel(ModulePacket packet, ILocalizationManager texts) : ViewPanel(LevelView.Perspective, packet, texts)
{
    public override string Title => Texts.NameOf(LevelView.Perspective);
}

public sealed class FrontPanel(ModulePacket packet, ILocalizationManager texts) : ViewPanel(LevelView.Front, packet, texts)
{
    public override string Title => Texts.NameOf(LevelView.Front);
}

public sealed class SidePanel(ModulePacket packet, ILocalizationManager texts) : ViewPanel(LevelView.Side, packet, texts)
{
    public override string Title => Texts.NameOf(LevelView.Side);
}
