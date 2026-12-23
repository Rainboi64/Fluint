//
// ImGuiPainter.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Editor.Map.Rendering;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using ImGuiNET;
using Native = System.Numerics.Vector2;

namespace Fluint.Editor.Map.Ui;

/// <summary>Draws the marks of the tools over a view, with ImGui.</summary>
internal sealed class ImGuiPainter(ImDrawListPtr list, MapView view, Vector2 origin, Theme theme) : IMapPainter
{
    private const float Dash = 5;

    private Palette Palette => theme.Palette;

    public MapView View => view;

    public void Line(Vector3 from, Vector3 to, MapColor color, float width = 1.5f)
    {
        if (view.ClipToFront(ref from, ref to))
        {
            Line(view.ToScreen(from), view.ToScreen(to), color, width);
        }
    }

    public void Line(Vector2 from, Vector2 to, MapColor color, float width = 1.5f)
    {
        // Far outside, a line has coordinates too large to draw exactly; the view is cut off there anyway.
        if (IsNear(from) && IsNear(to))
        {
            list.AddLine(Place(from), Place(to), Color(color), width);
        }
    }

    public void Rectangle(Vector2 from, Vector2 to, MapColor color, bool dashed = false)
    {
        var (min, max) = (Vector2.Min(from, to), Vector2.Max(from, to));
        min = Vector2.Clamp(min, new Vector2(-9000, -9000), new Vector2(9000, 9000));
        max = Vector2.Clamp(max, new Vector2(-9000, -9000), new Vector2(9000, 9000));
        list.AddRectFilled(Place(min), Place(max), Color(color, 0.06f));
        if (!dashed)
        {
            list.AddRect(Place(min), Place(max), Color(color, 0.8f));
            return;
        }

        Dashes(min, new Vector2(max.X, min.Y), color);
        Dashes(new Vector2(min.X, max.Y), max, color);
        Dashes(min, new Vector2(min.X, max.Y), color);
        Dashes(new Vector2(max.X, min.Y), max, color);
    }

    public void Triangle(Vector2 a, Vector2 b, Vector2 c, MapColor color)
    {
        list.AddTriangleFilled(Place(a), Place(b), Place(c), Color(color));
    }

    public void Handle(Vector2 center, MapColor color, bool isHot, bool round = false)
    {
        var (at, radius) = (Place(center), isHot ? 6.5f : 4.5f);
        var back = Theme.Color(Palette.Backdrop, 0.9f);
        if (round)
        {
            list.AddCircleFilled(at, radius + 1.5f, back, 20);
            list.AddCircleFilled(at, radius, Color(isHot ? MapColor.Text : color), 20);
        }
        else
        {
            var (inner, outer) = (new Native(radius, radius), new Native(radius + 1.5f, radius + 1.5f));
            list.AddRectFilled(at - outer, at + outer, back, 2);
            list.AddRectFilled(at - inner, at + inner, Color(isHot ? MapColor.Text : color), 1.5f);
        }
    }

    public void Label(Vector2 center, string text, MapColor color)
    {
        var size = new Vector2(Theme.Width(text, Theme.Small) + 12, Theme.Small + 6);
        // Kept inside the view: a number that cannot be read is no use.
        var half = size * 0.5f + new Vector2(4, 4);
        center = Vector2.Clamp(center, half, Vector2.Max(view.Size - half, half));
        var min = Place(center - size * 0.5f);
        list.AddRectFilled(min, min + new Native(size.X, size.Y), Theme.Color(Palette.Backdrop, 0.88f), 4);
        Theme.Text(list, min + new Native(6, 3), text, Color(color));
    }

    private void Dashes(Vector2 from, Vector2 to, MapColor color)
    {
        // Only the part inside the view: at a high zoom the whole line would be thousands of dashes.
        var direction = to - from;
        var axis = Math.Abs(direction.X) > Math.Abs(direction.Y) ? 0 : 1;
        var (start, end) = (Math.Max(from[axis], -Dash * 2 + from[axis] % (Dash * 2)), Math.Min(to[axis], view.Size[axis] + Dash));
        for (var at = start; at < end; at += Dash * 2)
        {
            var (a, b) = (from, from);
            a[axis] = Math.Max(at, from[axis]);
            b[axis] = Math.Min(at + Dash, to[axis]);
            list.AddLine(Place(a), Place(b), Color(color, 0.55f));
        }
    }

    private static bool IsNear(Vector2 point)
    {
        return Math.Abs(point.X) < 1e5f && Math.Abs(point.Y) < 1e5f;
    }

    private Native Place(Vector2 point)
    {
        return new Native(origin.X + point.X, origin.Y + point.Y);
    }

    private uint Color(MapColor color, float opacity = 1)
    {
        return Theme.Color(Palette.Of(color), opacity);
    }
}
