//
// MeasuringIcons.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Linq;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI.Panels;

namespace Fluint.Measuring.Editor;

internal static class MeasuringIcons
{
    /// <summary>A line between two ends, with the slanted ticks of a drawing.</summary>
    public static readonly PanelIcon Measure = new("measure", [Line((-7, -5), (-7, 5)), Line((7, -5), (7, 5)), Line((-7, 0), (7, 0)), Line((-9, 2), (-5, -2)), Line((5, 2), (9, -2))]);

    /// <summary>A line of dashes.</summary>
    public static readonly PanelIcon Guide = new("guide-line", [Line((-8, 5), (-4.5f, 2.8f)), Line((-1.75f, 1.1f), (1.75f, -1.1f)), Line((4.5f, -2.8f), (8, -5))]);

    // From -10 to 10, with the middle of the icon at 0.
    private static Vector2[] Line(params (float X, float Y)[] points)
    {
        return [.. points.Select(point => new Vector2(0.5f + point.X / 20, 0.5f + point.Y / 20))];
    }
}
