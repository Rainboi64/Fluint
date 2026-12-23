//
// IMapPainter.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Levels.Map;

/// <summary>What a mark means. The editor's theme decides how that looks.</summary>
public enum MapColor
{
    Text,
    Muted,

    /// <summary>The selection and what can be grabbed.</summary>
    Accent,

    /// <summary>Something that is not built yet.</summary>
    Pending,

    /// <summary>Something that cannot be done.</summary>
    Problem,
    AxisX,
    AxisY,
    AxisZ
}

/// <summary>
///     Draws a tool's lines, handles and labels over one view. Screen positions and sizes are in points from the view's
///     top-left corner.
/// </summary>
public interface IMapPainter
{
    MapView View
    {
        get;
    }

    /// <summary>A line in the world. Drawn over everything else.</summary>
    void Line(Vector3 from, Vector3 to, MapColor color, float width = 1.5f);

    void Line(Vector2 from, Vector2 to, MapColor color, float width = 1.5f);

    /// <summary>A rectangle with a faint filling.</summary>
    void Rectangle(Vector2 from, Vector2 to, MapColor color, bool dashed = false);

    void Triangle(Vector2 a, Vector2 b, Vector2 c, MapColor color);

    /// <summary>Something to grab with the mouse.</summary>
    void Handle(Vector2 center, MapColor color, bool isHot, bool round = false);

    /// <summary>A short text on a dark plate, centred on a point.</summary>
    void Label(Vector2 center, string text, MapColor color);
}
