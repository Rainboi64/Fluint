//
// ICanvas.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using Fluint.Layer.Mathematics;

namespace Fluint.Layer.UI.Panels;

/// <summary>A free area in a panel. Positions and sizes are in points from its top-left corner.</summary>
/// <remarks>
///     These are the flat marks of <see cref="Levels.Map.IMapPainter" />, with the same names and parameters. When the map views become
///     panels, that interface can extend this one and keep only what it adds: the view, and lines in the world.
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

    void Line(Vector2 from, Vector2 to, CanvasColor color, float width = 1.5f);

    /// <summary>A rectangle with a faint filling.</summary>
    void Rectangle(Vector2 from, Vector2 to, CanvasColor color, bool dashed = false);

    void Triangle(Vector2 a, Vector2 b, Vector2 c, CanvasColor color);

    /// <summary>Something to grab with the mouse.</summary>
    void Handle(Vector2 center, CanvasColor color, bool isHot, bool round = false);

    /// <summary>A short text on a dark plate, centred on a point and kept inside the canvas.</summary>
    void Label(Vector2 center, string text, CanvasColor color);
}

/// <summary>A colour of the theme: just write <c>ThemeColor.Accent</c>. Or one that is itself what is shown, as in a colour wheel.</summary>
public readonly record struct CanvasColor
{
    private readonly ThemeColor _role;
    private readonly uint? _data;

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
