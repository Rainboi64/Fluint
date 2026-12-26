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
    /// <summary>
    ///     What is under the mouse, beside it. Instead of <c>ImGui.SetTooltip</c>, which takes its text as a pattern with any number of values: a page cannot call
    ///     such functions of C, and a percent sign in a hint would be read as one.
    /// </summary>
    public static void Tooltip(string text)
    {
        ImGui.BeginTooltip();
        ImGui.TextUnformatted(text);
        ImGui.EndTooltip();
    }

    /// <summary>A small open arrow: down for what is open or opens a list, and to the right for what is closed.</summary>
    /// <param name="list">What to draw into.</param>
    /// <param name="center">The middle of it.</param>
    /// <param name="half">Half of its longer side, in points.</param>
    /// <param name="isDown">Where it points.</param>
    /// <param name="color">Its colour.</param>
    public static void Chevron(ImDrawListPtr list, Vector2 center, float half, bool isDown, uint color)
    {
        list.PathClear();
        list.PathLineTo(center + (isDown ? new Vector2(-half, -half / 2) : new Vector2(-half / 2, -half)));
        list.PathLineTo(center + (isDown ? new Vector2(0, half / 2) : new Vector2(half / 2, 0)));
        list.PathLineTo(center + (isDown ? new Vector2(half, -half / 2) : new Vector2(-half / 2, half)));
        list.PathStroke(color, ImDrawFlags.None, 1.3f);
    }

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
