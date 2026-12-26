//
// ICanvas.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using Fluint.Layer.Graphics.API;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.UI.Panels;

/// <summary>A free area in a panel. Positions and sizes are in points from its top-left corner.</summary>
/// <remarks>
///     A canvas over a view of the level is a <see cref="Levels.Map.IMapPainter" />, which adds the view and lines in the world.
/// </remarks>
public interface ICanvas
{
    Vector2 Size
    {
        get;
    }

    /// <summary>Where the mouse is while it is over the canvas or was pressed on it. Null otherwise, and always for an agent.</summary>
    Vector2? Pointer
    {
        get;
    }

    /// <summary>Whether the left button was pressed on the canvas and is still down.</summary>
    bool IsHeld
    {
        get;
    }

    /// <summary>Where its corner is in the window, in points. The mouse of <see cref="Input.IInputManager" /> is measured from there too.</summary>
    Vector2 Position
    {
        get;
    }

    /// <summary>Pixels per point, for a picture that is as sharp as the display.</summary>
    Vector2 Scale
    {
        get;
    }

    /// <summary>What the person does with the mouse buttons, the touchpad and the keyboard. Asking for it means that the canvas wants the keyboard.</summary>
    CanvasInput Input => CanvasInput.None;

    void Line(Vector2 from, Vector2 to, CanvasColor color, float width = 1.5f);

    /// <summary>A bent line that leaves the first point towards the second one, and comes from the third one to the last (a cubic Bézier curve).</summary>
    void Curve(Vector2 from, Vector2 towards, Vector2 comingFrom, Vector2 to, CanvasColor color, float width = 1.5f)
    {
        const int Parts = 16;
        var before = from;
        for (var i = 1; i <= Parts; i++)
        {
            var next = PointOf(from, towards, comingFrom, to, i / (float)Parts);
            Line(before, next, color, width);
            before = next;
        }
    }

    /// <summary>The line around a circle.</summary>
    void Circle(Vector2 center, float radius, CanvasColor color, float width = 1.5f)
    {
        const int Sides = 32;
        var before = center + new Vector2(radius, 0);
        for (var i = 1; i <= Sides; i++)
        {
            var (sin, cos) = MathF.SinCos(i * MathF.Tau / Sides);
            var next = center + new Vector2(cos, sin) * radius;
            Line(before, next, color, width);
            before = next;
        }
    }

    /// <summary>The point of a <see cref="Curve" /> at a part of its way, from 0 to 1.</summary>
    static Vector2 PointOf(Vector2 from, Vector2 towards, Vector2 comingFrom, Vector2 to, float part)
    {
        var left = 1 - part;
        return from * (left * left * left) + towards * (3 * left * left * part) + comingFrom * (3 * left * part * part) + to * (part * part * part);
    }

    /// <summary>A rectangle with a faint filling.</summary>
    void Rectangle(Vector2 from, Vector2 to, CanvasColor color, bool dashed = false);

    void Triangle(Vector2 a, Vector2 b, Vector2 c, CanvasColor color);

    /// <summary>A filled shape without dents.</summary>
    /// <param name="corners">Three or more, around it.</param>
    /// <param name="color">Its colour.</param>
    void Area(ReadOnlySpan<Vector2> corners, CanvasColor color)
    {
        for (var i = 2; i < corners.Length; i++)
        {
            Triangle(corners[0], corners[i - 1], corners[i], color);
        }
    }

    /// <summary>Something to grab with the mouse.</summary>
    void Handle(Vector2 center, CanvasColor color, bool isHot, bool round = false);

    /// <summary>A short text on a dark plate, centred on a point and kept inside the canvas.</summary>
    void Label(Vector2 center, string text, CanvasColor color);

    /// <summary>A filled rectangle without a border.</summary>
    void Fill(Vector2 from, Vector2 to, CanvasColor color, float opacity = 1, float rounding = 0);

    /// <summary>One line of text that begins at a point.</summary>
    void Text(Vector2 at, string text, CanvasColor color, float size = 13);

    /// <summary>One line of text around a point, turned about it. A canvas that cannot turn text writes it level.</summary>
    /// <param name="middle">The middle of the text.</param>
    /// <param name="text">What to write.</param>
    /// <param name="color">Its colour.</param>
    /// <param name="angle">In radians, clockwise.</param>
    /// <param name="size">Its height in points.</param>
    void TurnedText(Vector2 middle, string text, CanvasColor color, float angle, float size = 13)
    {
        Text(middle - new Vector2(WidthOf(text, size) / 2, size / 2), text, color, size);
    }

    /// <summary>How wide a text will be, in points.</summary>
    float WidthOf(string text, float size = 13);

    /// <summary>A picture from the graphics card, for example a view that was drawn into a render target. Its first row is always at the top.</summary>
    void Image(TextureView picture, Vector2 from, Vector2 to);
}

/// <summary>A colour of the theme: just write <c>ThemeColor.Accent</c>. Or one that is itself what is shown, as in a colour wheel.</summary>
public readonly record struct CanvasColor
{
    private readonly ThemeColor _role;
    private readonly uint? _data;
    private readonly float _missing; // This way round, so that a colour nobody said anything about is a whole one.

    private CanvasColor(ThemeColor role, uint? data)
    {
        (_role, _data) = (role, data);
    }

    /// <summary>A colour that is data. Everything that only has to look right takes a <see cref="ThemeColor" />.</summary>
    /// <param name="rgb">0xRRGGBB.</param>
    public static CanvasColor FromData(uint rgb)
    {
        return new CanvasColor(default, rgb & 0xFFFFFF);
    }

    /// <summary>From 0, which cannot be seen, to 1. It is on top of the opacity that a method of <see cref="ICanvas" /> has itself.</summary>
    public float Opacity
    {
        get => 1 - _missing;
        init => _missing = 1 - Math.Clamp(value, 0, 1);
    }

    /// <summary>The colour as 0xRRGGBB.</summary>
    public uint In(ThemeValues theme)
    {
        return _data ?? theme[_role];
    }

    public static implicit operator CanvasColor(ThemeColor role)
    {
        return new CanvasColor(role, null);
    }
}
