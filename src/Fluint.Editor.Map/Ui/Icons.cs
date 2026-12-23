//
// Icons.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using Fluint.Layer.Levels.Map;
using ImGuiNET;
using Vector2 = System.Numerics.Vector2;

namespace Fluint.Editor.Map.Ui;

internal enum Icon
{
    Select,
    Block,
    Move,
    Rotate,
    Resize,
    Magnet,
    Four,
    One,
    Undo,
    Redo,
    Group,
    Solid,
    Entity,
    Layer,
    Open,
    Hidden,
    Frame
}

/// <summary>The icons, drawn from lines. That keeps them sharp on every display, and no picture files are needed.</summary>
internal static class Icons
{
    /// <summary>Draws an icon in a square around a point.</summary>
    /// <param name="size">The length of its sides, in points.</param>
    public static void Draw(ImDrawListPtr list, Icon icon, Vector2 center, uint color, float size = 18)
    {
        var width = Math.Max(size / 12, 1.3f);
        switch (icon)
        {
            case Icon.Select:
                list.AddTriangleFilled(P(-5, -8), P(-5, 6), P(5, 2.5f), color);
                list.AddLine(P(-1, 2), P(2.5f, 8), color, width * 1.6f);
                break;
            case Icon.Block:
            case Icon.Solid:
                // A cube seen from above a corner.
                Loop((0, -8), (7, -4), (7, 4), (0, 8), (-7, 4), (-7, -4));
                Lines((-7, -4), (0, 0), (7, -4));
                Lines((0, 0), (0, 8));
                break;
            case Icon.Move:
                Lines((-8, 0), (8, 0));
                Lines((0, -8), (0, 8));
                foreach (var (x, y) in ((float, float)[])[(1, 0), (-1, 0), (0, 1), (0, -1)])
                {
                    Lines((x * 5.5f - y * 2.5f, y * 5.5f - x * 2.5f), (x * 8, y * 8), (x * 5.5f + y * 2.5f, y * 5.5f + x * 2.5f));
                }

                break;
            case Icon.Rotate:
                Arc(0, 0, 6.5f, -50, 230);
                list.AddTriangleFilled(P(0.5f, -8.5f), P(7.5f, -7.5f), P(4.5f, -1.5f), color);
                break;
            case Icon.Resize:
                Loop((-7, -1), (1, -1), (1, 7), (-7, 7));
                Lines((2.5f, -2.5f), (7.5f, -7.5f));
                Lines((3, -7.5f), (7.5f, -7.5f), (7.5f, -3));
                break;
            case Icon.Magnet:
                Arc(0, 0, 6, 180, 360);
                Lines((-6, 0), (-6, 6));
                Lines((6, 0), (6, 6));
                list.AddLine(P(-6, 4), P(-6, 7), color, width * 2.4f);
                list.AddLine(P(6, 4), P(6, 7), color, width * 2.4f);
                break;
            case Icon.Four:
                foreach (var (x, y) in ((float, float)[])[(-4, -4), (4, -4), (-4, 4), (4, 4)])
                {
                    Loop((x - 3, y - 3), (x + 3, y - 3), (x + 3, y + 3), (x - 3, y + 3));
                }

                break;
            case Icon.One:
                Loop((-7, -7), (7, -7), (7, 7), (-7, 7));
                break;
            case Icon.Undo:
            case Icon.Redo:
                var turn = icon == Icon.Undo ? 1 : -1;
                Lines((turn * -2.5f, -7), (turn * -6.5f, -3), (turn * -2.5f, 1));
                Lines((turn * -6.5f, -3), (turn * 2, -3), (turn * 5.5f, -1), (turn * 6.5f, 2), (turn * 5.5f, 5), (turn * 2, 7), (turn * -2, 7));
                break;
            case Icon.Group:
                Loop((-7, -5), (-2, -5), (0, -3), (7, -3), (7, 6), (-7, 6));
                break;
            case Icon.Entity:
                Loop((0, -7), (6, 0), (0, 7), (-6, 0));
                list.AddCircleFilled(center, size * 0.09f, color);
                break;
            case Icon.Layer:
                Loop((0, -6), (7, -2.5f), (0, 1), (-7, -2.5f));
                Lines((-7, 2), (0, 5.5f), (7, 2));
                break;
            case Icon.Open:
            case Icon.Hidden:
                list.PathClear();
                list.PathLineTo(P(-7.5f, 0));
                list.PathBezierQuadraticCurveTo(P(0, -8), P(7.5f, 0));
                list.PathBezierQuadraticCurveTo(P(0, 8), P(-7.5f, 0));
                list.PathStroke(color, ImDrawFlags.None, width);
                if (icon == Icon.Open)
                {
                    list.AddCircleFilled(center, size * 0.12f, color);
                }
                else
                {
                    Lines((-6, 6), (6, -6));
                }

                break;
            case Icon.Frame:
                foreach (var (x, y) in ((float, float)[])[(-1, -1), (1, -1), (1, 1), (-1, 1)])
                {
                    Lines((x * 7, y * 3), (x * 7, y * 7), (x * 3, y * 7));
                }

                list.AddCircleFilled(center, size * 0.12f, color);
                break;
        }

        return;

        Vector2 P(float x, float y)
        {
            return center + new Vector2(x, y) * (size / 20);
        }

        void Lines(params ReadOnlySpan<(float X, float Y)> points)
        {
            list.PathClear();
            foreach (var (x, y) in points)
            {
                list.PathLineTo(P(x, y));
            }

            list.PathStroke(color, ImDrawFlags.None, width);
        }

        void Loop(params ReadOnlySpan<(float X, float Y)> points)
        {
            list.PathClear();
            foreach (var (x, y) in points)
            {
                list.PathLineTo(P(x, y));
            }

            list.PathStroke(color, ImDrawFlags.Closed, width);
        }

        void Arc(float x, float y, float radius, float from, float to)
        {
            list.PathClear();
            list.PathArcTo(P(x, y), radius * size / 20, from * MathF.PI / 180, to * MathF.PI / 180, 24);
            list.PathStroke(color, ImDrawFlags.None, width);
        }
    }

    /// <summary>A line drawing that fills a rectangle, for shapes: their icon is the shape itself.</summary>
    public static void DrawLines(ImDrawListPtr list, IReadOnlyList<(Vector2 From, Vector2 To)> lines, Vector2 min, Vector2 max, uint color)
    {
        foreach (var (from, to) in lines)
        {
            list.AddLine(min + from * (max - min), min + to * (max - min), color, 1.2f);
        }
    }

    public static Icon? Of(string tool)
    {
        return tool switch
        {
            Tools.SelectTool.ToolId => Icon.Select,
            Tools.BlockTool.ToolId => Icon.Block,
            _ => null
        };
    }

    public static Icon Of(MapGizmo gizmo)
    {
        return gizmo switch
        {
            MapGizmo.Move => Icon.Move,
            MapGizmo.Rotate => Icon.Rotate,
            _ => Icon.Resize
        };
    }
}
