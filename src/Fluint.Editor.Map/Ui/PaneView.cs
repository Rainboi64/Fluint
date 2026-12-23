//
// PaneView.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Linq;
using Fluint.Editor.Map.Rendering;
using Fluint.Editor.Map.Tools;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using ImGuiNET;
using Native = System.Numerics.Vector2;

namespace Fluint.Editor.Map.Ui;

/// <summary>Draws one of the views: grid, level, the marks of the tool, and what tells the views apart.</summary>
internal sealed class PaneView(MapController map, MapRenderer renderer, Theme theme, bool isImageUpsideDown)
{
    private const float LeastSpacing = 9;

    private Theme Theme => theme;

    private Palette Palette => theme.Palette;

    public void Draw(ImDrawListPtr list, LevelView kind, MapPane pane, Vector2 scale)
    {
        if (map.ViewOf(kind) is not { } view)
        {
            return;
        }

        var (min, max) = (To(pane.Position), To(pane.Position + pane.Size));
        list.PushClipRect(min, max, true);
        list.AddRectFilled(min, max, Theme.Color(Palette.Pane));
        if (view.IsFlat)
        {
            DrawGrid(list, view, pane, scale);
        }

        var picture = renderer.Draw(view, scale, map.Session.Grid.Size);
        var (top, bottom) = isImageUpsideDown ? (1f, 0f) : (0f, 1f);
        list.AddImage(picture.Id, min, max, new Native(0, top), new Native(1, bottom));

        map.ActiveTool?.Draw(map, new ImGuiPainter(list, view, pane.Position, theme));
        DrawLabels(list, view, pane);
        list.PopClipRect();

        if (map.State.ActiveView == kind && map.State.Panes.Count > 1)
        {
            list.AddRect(min, max, Theme.Color(Palette.Faint, 0.55f));
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Grid
    // ---------------------------------------------------------------------------------------------------------

    private void DrawGrid(ImDrawListPtr list, MapView view, MapPane pane, Vector2 scale)
    {
        var levels = GridSteps(map.Session.Grid.Size).Where(step => step / view.Camera.Zoom >= LeastSpacing).Take(3).ToList();
        uint[] colors = [Palette.GridMinor, Palette.GridMajor, Palette.GridCoarse];
        // Zoomed in, the snapping grid is the fine one. Zoomed out, the first that can still be told apart is.
        for (var i = 0; i < levels.Count; i++)
        {
            Lines(levels[i], i + 1 < levels.Count ? levels[i + 1] : float.PositiveInfinity, Theme.Color(colors[i]));
        }

        Axis((int)view.Across, (int)view.Along);
        Axis((int)view.Along, (int)view.Across);
        return;

        void Lines(float step, float skip, uint color)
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
            Across(direction, view.ToScreen(Vector3.Zero)[direction], Theme.Color(Palette.Of(MapColor.AxisX + color), 0.5f), 1);
        }

        // Exactly one row of pixels, never two half ones.
        void Across(int direction, float at, uint color, float pixels)
        {
            var density = direction == 0 ? scale.X : scale.Y;
            var from = MathF.Round((pane.Position[direction] + at) * density) / density;
            var to = from + pixels / density * Math.Max(1, MathF.Floor(density));
            var (min, max) = direction == 0
                ? (new Native(from, pane.Position.Y), new Native(to, pane.Position.Y + pane.Size.Y))
                : (new Native(pane.Position.X, from), new Native(pane.Position.X + pane.Size.X, to));
            list.AddRectFilled(min, max, color);
        }
    }

    // Below a metre the steps double, like the grid sizes do. From there on people count in tens.
    private static System.Collections.Generic.IEnumerable<float> GridSteps(float size)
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

    // ---------------------------------------------------------------------------------------------------------
    // Name, axes, scale
    // ---------------------------------------------------------------------------------------------------------

    private void DrawLabels(ImDrawListPtr list, MapView view, MapPane pane)
    {
        var name = view.Kind switch
        {
            LevelView.Top => "Top",
            LevelView.Front => "Front",
            LevelView.Side => "Side",
            _ => "3D"
        };
        var corner = To(pane.Position);
        var width = Theme.Width(name, 14);
        list.AddRectFilled(corner + new Native(8, 8), corner + new Native(24 + width, 30), Theme.Color(Palette.Backdrop, 0.75f), 4);
        Theme.Text(list, corner + new Native(16, 12), name,
            Theme.Color(map.State.ActiveView == view.Kind ? Palette.Text : Palette.Muted), 14);

        var origin = corner + new Native(26, pane.Size.Y - 26);
        if (view.IsFlat)
        {
            Arrow(origin, new Native(1, 0), (int)view.Across);
            // The arrow points to where the coordinate grows: upwards for y, downwards for z in the top view.
            var down = view.Along == LevelAxis.Z;
            Arrow(down ? origin - new Native(0, 22) : origin, new Native(0, down ? 1 : -1), (int)view.Along);
            DrawScale(list, view, corner + new Native(72, pane.Size.Y - 20));
            return;
        }

        origin += new Native(8, -8);
        for (var axis = 0; axis < 3; axis++)
        {
            var world = ((LevelAxis)axis).ToVector();
            var direction = new Native(Vector3.Dot(world, view.Right), -Vector3.Dot(world, view.Up));
            Arrow(origin, direction, axis);
        }

        return;

        void Arrow(Native from, Native direction, int axis)
        {
            var color = Theme.Color(Palette.Of(MapColor.AxisX + axis));
            var to = from + direction * 22;
            list.AddLine(from, to, color, 1.6f);
            Theme.Text(list, to + direction * 8 - new Native(3, 7), "xyz"[axis].ToString(), color);
        }
    }

    // A bar with a round length between 50 and 125 points.
    private void DrawScale(ImDrawListPtr list, MapView view, Native at)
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

        var (points, color) = (length / view.Camera.Zoom, Theme.Color(Palette.Muted));
        list.AddLine(at, at + new Native(points, 0), color, 1.4f);
        list.AddLine(at - new Native(0, 4), at + new Native(0, 4), color, 1.4f);
        list.AddLine(at + new Native(points, -4), at + new Native(points, 4), color, 1.4f);
        var text = length >= 0.01f ? Snapping.Metres(length) : $"{length * 1000:0.#} mm";
        Theme.Text(list, at + new Native(points + 8, -7), text, color);
    }

    private static Native To(Vector2 point)
    {
        return new Native(point.X, point.Y);
    }
}
