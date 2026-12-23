//
// ImGuiCanvas.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;
using ImGuiNET;
using Native = System.Numerics.Vector2;
using Vector2 = Fluint.Layer.Mathematics.Vector2;

namespace Fluint.UI.Base.Panels;

/// <summary>The marks look the same as those of the tools in the map views.</summary>
internal sealed class ImGuiCanvas(ImDrawListPtr list, ThemeValues theme, Native origin, Native size, Native? pointer, bool isHeld) : ICanvas
{
    private const float Dash = 5;

    public Vector2 Size => new(size.X, size.Y);

    public Vector2? Pointer => pointer is { } at ? new Vector2(at.X, at.Y) : null;

    public bool IsHeld => isHeld;

    public void Line(Vector2 from, Vector2 to, CanvasColor color, float width = 1.5f)
    {
        list.AddLine(Place(from), Place(to), Color(color), width);
    }

    public void Rectangle(Vector2 from, Vector2 to, CanvasColor color, bool dashed = false)
    {
        // Far outside there is nothing to see, and a dashed line would be millions of dashes.
        var (low, high) = (new Vector2(-Dash * 2, -Dash * 2), new Vector2(size.X + Dash * 2, size.Y + Dash * 2));
        var min = Vector2.Clamp(Vector2.Min(from, to), low, high);
        var max = Vector2.Clamp(Vector2.Max(from, to), low, high);
        list.AddRectFilled(Place(min), Place(max), Color(color, 0.06f));
        if (!dashed)
        {
            list.AddRect(Place(min), Place(max), Color(color, 0.8f));
            return;
        }

        for (var x = min.X; x < max.X; x += Dash * 2)
        {
            var end = Math.Min(x + Dash, max.X);
            list.AddLine(Place(new Vector2(x, min.Y)), Place(new Vector2(end, min.Y)), Color(color, 0.55f));
            list.AddLine(Place(new Vector2(x, max.Y)), Place(new Vector2(end, max.Y)), Color(color, 0.55f));
        }

        for (var y = min.Y; y < max.Y; y += Dash * 2)
        {
            var end = Math.Min(y + Dash, max.Y);
            list.AddLine(Place(new Vector2(min.X, y)), Place(new Vector2(min.X, end)), Color(color, 0.55f));
            list.AddLine(Place(new Vector2(max.X, y)), Place(new Vector2(max.X, end)), Color(color, 0.55f));
        }
    }

    public void Triangle(Vector2 a, Vector2 b, Vector2 c, CanvasColor color)
    {
        list.AddTriangleFilled(Place(a), Place(b), Place(c), Color(color));
    }

    public void Handle(Vector2 center, CanvasColor color, bool isHot, bool round = false)
    {
        var (at, radius) = (Place(center), isHot ? 6.5f : 4.5f);
        var (front, back) = (Color(isHot ? ThemeColor.Text : color), Color(ThemeColor.Backdrop, 0.9f));
        if (round)
        {
            list.AddCircleFilled(at, radius + 1.5f, back, 20);
            list.AddCircleFilled(at, radius, front, 20);
            return;
        }

        var (inner, outer) = (new Native(radius, radius), new Native(radius + 1.5f, radius + 1.5f));
        list.AddRectFilled(at - outer, at + outer, back, 2);
        list.AddRectFilled(at - inner, at + inner, front, 1.5f);
    }

    public void Label(Vector2 center, string text, CanvasColor color)
    {
        var plate = ImGui.CalcTextSize(text) + new Native(12, 6);
        // Kept inside: a number that cannot be read is no use.
        var min = Native.Clamp(new Native(center.X, center.Y) - plate / 2, Native.Zero, Native.Max(size - plate, Native.Zero));
        list.AddRectFilled(origin + min, origin + min + plate, Color(ThemeColor.Backdrop, 0.88f), 4);
        list.AddText(origin + min + new Native(6, 3), Color(color), text);
    }

    private Native Place(Vector2 point)
    {
        return new Native(origin.X + point.X, origin.Y + point.Y);
    }

    private uint Color(CanvasColor color, float opacity = 1)
    {
        var rgb = color.In(theme);
        return ImGui.ColorConvertFloat4ToU32(new System.Numerics.Vector4((rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255, opacity * 255) / 255);
    }
}
