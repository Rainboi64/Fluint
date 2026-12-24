//
// PanelDrawing.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Numerics;
using Fluint.Layer.UI.Panels;
using ImGuiNET;

namespace Fluint.UI.Base.Panels;

internal static class PanelDrawing
{
    /// <param name="list">What to draw into.</param>
    /// <param name="icon">The icon.</param>
    /// <param name="center">The middle of it.</param>
    /// <param name="color">Its colour.</param>
    /// <param name="size">The length of its sides, in points.</param>
    public static void Icon(ImDrawListPtr list, PanelIcon icon, Vector2 center, uint color, float size)
    {
        var width = icon.LineWidth ?? MathF.Max(size / 12, 1.3f);
        foreach (var line in icon.Lines)
        {
            Path(line);
            // An end that is a beginning too has no gap in the corner.
            var isClosed = line.Count > 2 && line[0] == line[^1];
            list.PathStroke(color, isClosed ? ImDrawFlags.Closed : ImDrawFlags.None, width);
        }

        foreach (var area in icon.Areas)
        {
            Path(area);
            list.PathFillConvex(color);
        }

        return;

        void Path(IReadOnlyList<Layer.Mathematics.Vector2> points)
        {
            list.PathClear();
            var count = points.Count > 2 && points[0] == points[^1] ? points.Count - 1 : points.Count;
            for (var i = 0; i < count; i++)
            {
                list.PathLineTo(center + new Vector2(points[i].X - 0.5f, points[i].Y - 0.5f) * size);
            }
        }
    }
}
