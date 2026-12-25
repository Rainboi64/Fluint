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
    private static readonly PanelIcon Hinge = new("hinge", [Circle(6)]) { Areas = [Circle(1.8f)] };
    private static readonly PanelIcon Slider = new("slider", [Line((-8, 0), (8, 0)), Line((-5, -3), (-8, 0), (-5, 3)), Line((5, -3), (8, 0), (5, 3))]);
    private static readonly PanelIcon Fixed = new("fixed", [Line((-5, -5), (5, -5), (5, 5), (-5, 5), (-5, -5)), Line((-5, -5), (5, 5)), Line((-5, 5), (5, -5))]);
    private static readonly PanelIcon Gears = new("gears", [Circle(3.5f, -4.5f), Circle(4.5f, 3.5f)]);
    private static readonly PanelIcon Cable = new("cable", [Circle(3.5f, -4), Line((-0.5f, 0), (-0.5f, 8))]);

    public static PanelIcon Of(JointKind kind)
    {
        return kind switch
        {
            JointKind.Hinge => Hinge,
            JointKind.Slider => Slider,
            JointKind.Fixed => Fixed,
            JointKind.Gears => Gears,
            _ => Cable
        };
    }

    // Round and round, with a tip.
    private static readonly PanelIcon Motor = new("motor", [Arc(6.5f, 30, 330), Line((9, -7), (5.8f, -3.2f), (1.2f, -4.6f))]) { Areas = [Circle(1.8f)] };
    private static readonly PanelIcon Spring = new("spring", [Line((-8, 0), (-5.5f, 0), (-4, -5), (-1.5f, 5), (1.5f, -5), (4, 5), (5.5f, 0), (8, 0))]);
    private static readonly PanelIcon Loose = new("loose", [Line((-4, -8), (4, -8), (4, 0), (-4, 0), (-4, -8)), Line((0, 2.5f), (0, 8)), Line((-3, 5), (0, 8), (3, 5))]);

    public static PanelIcon Of(MachineVerb verb)
    {
        return verb switch
        {
            MachineVerb.Motor => Motor,
            MachineVerb.Hinge => Hinge,
            MachineVerb.Slider => Slider,
            MachineVerb.Spring => Spring,
            MachineVerb.Loose => Loose,
            MachineVerb.Cable => Cable,
            MachineVerb.Gears => Gears,
            _ => Fixed
        };
    }

    private static Vector2[] Arc(float radius, float from, float to)
    {
        return Line([.. Enumerable.Range(0, 17).Select(i => (from + (to - from) * i / 16) * System.MathF.PI / 180).Select(angle => (radius * System.MathF.Cos(angle), radius * System.MathF.Sin(angle)))]);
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
