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
using Picture = Fluint.Layer.Graphics.API.TextureView;
using Vector2 = Fluint.Layer.Mathematics.Vector2;

namespace Fluint.UI.Base.Panels;

/// <summary>A canvas is drawn into the window that is open now, and the tools of the map draw into one too.</summary>
internal sealed class ImGuiCanvas(ImDrawListPtr list, ThemeValues theme, Native origin, Native size, Native? pointer, bool isHeld, Func<bool> isUpsideDown,
    Func<CanvasInput>? input = null)
    : ICanvas
{
    private const float Dash = 5;
    private const float Small = 13;

    public Vector2 Size => new(size.X, size.Y);

    public Vector2? Pointer => pointer is { } at ? new Vector2(at.X, at.Y) : null;

    public bool IsHeld => isHeld;

    public Vector2 Position => new(origin.X, origin.Y);

    // A canvas lives for one frame, in which it does not change. A grid asks for it with every line.
    public Vector2 Scale
    {
        get;
    } = ImGui.GetIO().DisplayFramebufferScale is var scale ? new Vector2(Math.Max(scale.X, 0.5f), Math.Max(scale.Y, 0.5f)) : default;

    private CanvasInput? _input;

    /// <summary>Whether what is drawn here wants the keyboard.</summary>
    public bool WantsKeyboard => _input != null;

    public CanvasInput Input => _input ??= input?.Invoke() ?? CanvasInput.None;

    public void Curve(Vector2 from, Vector2 towards, Vector2 comingFrom, Vector2 to, CanvasColor color, float width = 1.5f)
    {
        if (IsNear(from) && IsNear(towards) && IsNear(comingFrom) && IsNear(to))
        {
            Soften();
            list.AddBezierCubic(Place(from), Place(towards), Place(comingFrom), Place(to), Color(color), width);
        }
    }

    public void Line(Vector2 from, Vector2 to, CanvasColor color, float width = 1.5f)
    {
        // Far outside, a line has coordinates too large to draw exactly; the canvas is cut off there anyway.
        if (!IsNear(from) || !IsNear(to))
        {
            return;
        }

        if (Math.Abs(from.X - to.X) < 0.01f || Math.Abs(from.Y - to.Y) < 0.01f)
        {
            Straight(from, to, Color(color), width);
        }
        else
        {
            // ImGui adds half a point to a line, which would put it beside the handles and the picture of the level.
            var half = new Native(0.5f, 0.5f);
            Soften();
            list.AddLine(Place(from) - half, Place(to) - half, Color(color), width);
            // Round ends, so that two lines that meet have no notch between them. One that can be looked through would show them twice.
            if (width * Scale.X >= 2.5f && color.Opacity >= 1)
            {
                list.AddCircleFilled(Place(from), width / 2, Color(color), SidesOf(width / 2));
                list.AddCircleFilled(Place(to), width / 2, Color(color), SidesOf(width / 2));
            }
        }
    }

    public void Circle(Vector2 center, float radius, CanvasColor color, float width = 1.5f)
    {
        if (IsNear(center) && radius is > 0 and < 1e5f)
        {
            Soften();
            list.AddCircle(Place(center), radius, Color(color), SidesOf(radius), width);
        }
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
            var border = Color(color, 0.8f);
            Straight(min, new Vector2(max.X, min.Y), border);
            Straight(new Vector2(min.X, max.Y), max, border);
            Straight(min, new Vector2(min.X, max.Y), border);
            Straight(new Vector2(max.X, min.Y), max, border);
            return;
        }

        for (var x = min.X; x < max.X; x += Dash * 2)
        {
            var end = Math.Min(x + Dash, max.X);
            Straight(new Vector2(x, min.Y), new Vector2(end, min.Y), Color(color, 0.55f));
            Straight(new Vector2(x, max.Y), new Vector2(end, max.Y), Color(color, 0.55f));
        }

        for (var y = min.Y; y < max.Y; y += Dash * 2)
        {
            var end = Math.Min(y + Dash, max.Y);
            Straight(new Vector2(min.X, y), new Vector2(min.X, end), Color(color, 0.55f));
            Straight(new Vector2(max.X, y), new Vector2(max.X, end), Color(color, 0.55f));
        }
    }

    public void Triangle(Vector2 a, Vector2 b, Vector2 c, CanvasColor color)
    {
        Soften();
        list.AddTriangleFilled(Place(a), Place(b), Place(c), Color(color));
    }

    public void Area(ReadOnlySpan<Vector2> corners, CanvasColor color)
    {
        // ImGui smooths the edges only when the corners go around clockwise.
        var twice = 0f;
        for (var i = 0; i < corners.Length; i++)
        {
            var (a, b) = (corners[i], corners[(i + 1) % corners.Length]);
            twice += a.X * b.Y - b.X * a.Y;
        }

        for (var i = 0; i < corners.Length; i++)
        {
            list.PathLineTo(Place(corners[twice >= 0 ? i : corners.Length - 1 - i]));
        }

        Soften();
        list.PathFillConvex(Color(color));
    }

    public void Handle(Vector2 center, CanvasColor color, bool isHot, bool round = false)
    {
        var (at, radius) = (Place(center), isHot ? 6.5f : 4.5f);
        var (front, back) = (Color(isHot ? ThemeColor.Hovered : color), Color(ThemeColor.Backdrop, 0.9f));
        Soften();
        if (round)
        {
            list.AddCircleFilled(at, radius + 1.5f, back, SidesOf(radius + 1.5f));
            list.AddCircleFilled(at, radius, front, SidesOf(radius));
            return;
        }

        var (inner, outer) = (new Native(radius, radius), new Native(radius + 1.5f, radius + 1.5f));
        at = OnPixels(at);
        list.AddRectFilled(at - outer, at + outer, back);
        list.AddRectFilled(at - inner, at + inner, front);
    }

    public void Label(Vector2 center, string text, CanvasColor color)
    {
        var plate = new Native(WidthOf(text) + 12, Small + 6);
        // Kept inside: a number that cannot be read is no use.
        var edge = new Native(4, 4);
        var min = Native.Clamp(new Native(center.X, center.Y) - plate / 2, edge, Native.Max(size - plate - edge, edge));
        var corner = OnPixels(origin + min);
        list.AddRectFilled(corner, OnPixels(corner + plate), Color(ThemeColor.Backdrop, 0.88f), theme[ThemeSize.FrameRounding].X);
        Text(new Vector2(min.X + 6, min.Y + 3), text, color);
    }

    public void Fill(Vector2 from, Vector2 to, CanvasColor color, float opacity = 1, float rounding = 0)
    {
        // ImGui rounds a rectangle a point less than it could, so a small round thing would look square.
        var extent = to - from;
        Soften();
        if (rounding > 0 && Math.Abs(extent.X - extent.Y) < 0.01f && rounding >= extent.X / 2 - 0.01f)
        {
            list.AddCircleFilled(Place((from + to) / 2), extent.X / 2, Color(color, opacity), SidesOf(extent.X / 2));
            return;
        }

        list.AddRectFilled(Place(from), Place(to), Color(color, opacity), rounding);
    }

    public void Text(Vector2 at, string text, CanvasColor color, float size = Small)
    {
        // On whole points, because a letter between two pixels is blurred.
        list.AddText(ImGui.GetFont(), size, new Native(MathF.Round(origin.X + at.X), MathF.Round(origin.Y + at.Y)), Color(color), text);
    }

    public void TurnedText(Vector2 middle, string text, CanvasColor color, float angle, float size = Small)
    {
        var first = list.VtxBuffer.Size;
        var middleInWindow = Place(middle);
        var corner = middleInWindow - new Native(WidthOf(text, size), size) / 2;
        // Level text stays on whole points, where it is sharp. ImGui leaves out what is outside of the clip rectangle, before it is turned.
        corner = angle == 0 ? new Native(MathF.Round(corner.X), MathF.Round(corner.Y)) : corner;
        list.AddText(ImGui.GetFont(), size, corner, Color(color), text);
        if (angle == 0)
        {
            return;
        }

        var (sin, cos) = MathF.SinCos(angle);
        for (var i = first; i < list.VtxBuffer.Size; i++)
        {
            var vertex = list.VtxBuffer[i];
            var from = vertex.pos - middleInWindow;
            vertex.pos = middleInWindow + new Native(from.X * cos - from.Y * sin, from.X * sin + from.Y * cos);
        }
    }

    public float WidthOf(string text, float size = Small)
    {
        return ImGui.CalcTextSize(text).X * size / ImGui.GetFontSize();
    }

    public void Image(Picture picture, Vector2 from, Vector2 to)
    {
        var (top, bottom) = isUpsideDown() ? (1f, 0f) : (0f, 1f);
        list.AddImage(picture.Id, Place(from), Place(to), new Native(0, top), new Native(1, bottom));
    }

    // The soft border of what is drawn is one pixel wide and not one point, which on a sharp screen is two or three pixels and looks blurred.
    private void Soften()
    {
        list._FringeScale = 1 / Math.Max(Scale.X, 1);
    }

    // So many that no side is further than a tenth of a pixel from the circle.
    private int SidesOf(float radius)
    {
        return Math.Clamp((int)MathF.Ceiling(MathF.PI / MathF.Acos(1 - Math.Min(0.1f / Math.Max(radius * Scale.X, 0.2f), 0.5f))), 8, 256);
    }

    // Along the edge of the window: whole pixels, never two half ones.
    private void Straight(Vector2 from, Vector2 to, uint color, float width = 1)
    {
        var (scale, isUpright) = (Scale, Math.Abs(from.X - to.X) < 0.01f);
        var (start, end) = (OnPixels(Place(Vector2.Min(from, to))), OnPixels(Place(Vector2.Max(from, to))));
        var density = isUpright ? scale.X : scale.Y;
        var pixels = Math.Max(MathF.Round(width * density), 1);
        var before = MathF.Floor(pixels / 2) / density;
        if (isUpright)
        {
            start.X -= before;
            end.X = start.X + pixels / density;
        }
        else
        {
            start.Y -= before;
            end.Y = start.Y + pixels / density;
        }

        list.AddRectFilled(start, end, color);
    }

    private Native OnPixels(Native place)
    {
        var scale = Scale;
        return new Native(MathF.Round(place.X * scale.X) / scale.X, MathF.Round(place.Y * scale.Y) / scale.Y);
    }

    private static bool IsNear(Vector2 point)
    {
        return Math.Abs(point.X) < 1e5f && Math.Abs(point.Y) < 1e5f;
    }

    private Native Place(Vector2 point)
    {
        return new Native(origin.X + point.X, origin.Y + point.Y);
    }

    private uint Color(CanvasColor color, float opacity = 1)
    {
        return ImGuiTheme.PackedColorOf(color.In(theme), opacity * color.Opacity);
    }
}
