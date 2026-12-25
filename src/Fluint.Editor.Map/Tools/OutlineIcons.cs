//
// OutlineIcons.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Linq;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Tools;

/// <summary>The icons of the tools that move an outline. The numbers go from -10 to 10, with the middle of the icon at 0.</summary>
internal static class OutlineIcons
{
    /// <summary>A vase around an axis.</summary>
    public static readonly PanelIcon Spin = new("spin",
    [
        Line((0, -9), (0, -6)), Line((0, 7), (0, 9)), Round(0, -5, 4, 1.4f, 0, 360), Line((-4, -5), (-2.5f, -1), (-6, 3), (-4, 6)), Line((4, -5), (2.5f, -1), (6, 3), (4, 6)), Round(0, 6, 4, 1.4f, 0, 180)
    ]);

    /// <summary>A pipe with a bend.</summary>
    public static readonly PanelIcon Follow = new("follow",
        [Line((-8, -7), (1, -7), (5, -5.5f), (7, -2), (7, 6)), Line((-8, -2), (0, -2), (1.5f, -1.2f), (2, 0.5f), (2, 6)), Round(4.5f, 6, 2.5f, 1.6f, 0, 360), Line((-8, -7), (-8, -2))]);

    private static Vector2[] Line(params (float X, float Y)[] points)
    {
        return [.. points.Select(point => new Vector2(point.X / 20 + 0.5f, point.Y / 20 + 0.5f))];
    }

    private static Vector2[] Round(float x, float y, float width, float height, float from, float to)
    {
        return Line([.. Enumerable.Range(0, 13).Select(i => (from + (to - from) * i / 12) * MathF.PI / 180).Select(angle => (x + width * MathF.Cos(angle), y + height * MathF.Sin(angle)))]);
    }
}
