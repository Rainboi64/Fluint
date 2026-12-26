//
// MapPainter.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Panels;

/// <summary>A canvas that also knows which view of the level it shows. Everything flat is the canvas itself.</summary>
internal sealed class MapPainter(ICanvas canvas, MapView view) : IMapPainter
{
    public MapView View => view;

    public Vector2 Size => canvas.Size;

    public Vector2? Pointer => canvas.Pointer;

    public bool IsHeld => canvas.IsHeld;

    public Vector2 Position => canvas.Position;

    public Vector2 Scale => canvas.Scale;

    public void Line(Vector3 from, Vector3 to, CanvasColor color, float width = 1.5f)
    {
        if (view.ClipToFront(ref from, ref to))
        {
            canvas.Line(view.ToScreen(from), view.ToScreen(to), color, width);
        }
    }

    public void Line(Vector2 from, Vector2 to, CanvasColor color, float width = 1.5f)
    {
        canvas.Line(from, to, color, width);
    }

    public void Curve(Vector2 from, Vector2 towards, Vector2 comingFrom, Vector2 to, CanvasColor color, float width = 1.5f)
    {
        canvas.Curve(from, towards, comingFrom, to, color, width);
    }

    public void Circle(Vector2 center, float radius, CanvasColor color, float width = 1.5f)
    {
        canvas.Circle(center, radius, color, width);
    }

    public void Area(ReadOnlySpan<Vector2> corners, CanvasColor color)
    {
        canvas.Area(corners, color);
    }

    public void Rectangle(Vector2 from, Vector2 to, CanvasColor color, bool dashed = false)
    {
        canvas.Rectangle(from, to, color, dashed);
    }

    public void Triangle(Vector2 a, Vector2 b, Vector2 c, CanvasColor color)
    {
        canvas.Triangle(a, b, c, color);
    }

    public void Handle(Vector2 center, CanvasColor color, bool isHot, bool round = false)
    {
        canvas.Handle(center, color, isHot, round);
    }

    public void Label(Vector2 center, string text, CanvasColor color)
    {
        canvas.Label(center, text, color);
    }

    public void Fill(Vector2 from, Vector2 to, CanvasColor color, float opacity = 1, float rounding = 0)
    {
        canvas.Fill(from, to, color, opacity, rounding);
    }

    public void Text(Vector2 at, string text, CanvasColor color, float size = 13)
    {
        canvas.Text(at, text, color, size);
    }

    public void TurnedText(Vector2 middle, string text, CanvasColor color, float angle, float size = 13)
    {
        canvas.TurnedText(middle, text, color, angle, size);
    }

    public float WidthOf(string text, float size = 13)
    {
        return canvas.WidthOf(text, size);
    }

    public void Image(TextureView picture, Vector2 from, Vector2 to)
    {
        canvas.Image(picture, from, to);
    }
}
