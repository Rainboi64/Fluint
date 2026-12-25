//
// JointIcons.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Linq;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI.Panels;

namespace Fluint.Machines.Editor;

internal static class JointIcons
{
    /// <summary>Two bars on one pin.</summary>
    public static readonly PanelIcon Joint = new("joint", [Line((-8, 5), (0, 0), (7, 7)), Circle(3.2f), Line((8, -7), (2.4f, -2.2f))]);

    private static readonly PanelIcon Hinge = new("hinge", [Circle(6)]) { Areas = [Circle(1.8f)] };
    private static readonly PanelIcon Slider = new("slider", [Line((-8, 0), (8, 0)), Line((-5, -3), (-8, 0), (-5, 3)), Line((5, -3), (8, 0), (5, 3))]);
    private static readonly PanelIcon Fixed = new("fixed", [Line((-5, -5), (5, -5), (5, 5), (-5, 5), (-5, -5)), Line((-5, -5), (5, 5)), Line((-5, 5), (5, -5))]);
    private static readonly PanelIcon Gears = new("gears", [Circle(3.5f, -4.5f), Circle(4.5f, 3.5f)]);
    private static readonly PanelIcon Cable = new("cable", [Circle(3.5f, -4), Line((-0.5f, 0), (-0.5f, 8))]);

    // An egg that lifts a bar.
    private static readonly PanelIcon Cam = new("cam", [Line((-7, -7), (7, -7)), Line((0, -7), (3, -5.5f), (4.6f, -1), (5.6f, 3), (4.4f, 6.4f), (0, 8), (-4.4f, 6.4f), (-5.6f, 3), (-4.6f, -1), (-3, -5.5f), (0, -7))]) { Areas = [Circle(1.5f)] };

    public static PanelIcon Of(JointKind kind)
    {
        return kind switch
        {
            JointKind.Hinge => Hinge,
            JointKind.Slider => Slider,
            JointKind.Fixed => Fixed,
            JointKind.Gears => Gears,
            JointKind.Cam => Cam,
            _ => Cable
        };
    }

    // From -10 to 10, with the middle of the icon at 0.
    private static Vector2[] Line(params (float X, float Y)[] points)
    {
        return [.. points.Select(point => new Vector2(0.5f + point.X / 20, 0.5f + point.Y / 20))];
    }

    private static Vector2[] Circle(float radius, float x = 0)
    {
        return Line([.. Enumerable.Range(0, 17).Select(i => (x + radius * System.MathF.Cos(i * System.MathF.Tau / 16), radius * System.MathF.Sin(i * System.MathF.Tau / 16)))]);
    }
}
