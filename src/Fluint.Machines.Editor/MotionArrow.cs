//
// MotionArrow.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Machines.Editor;

/// <summary>An arrow around or along the axis of a part: the way it will go. The tools draw it before the click, and the card after it.</summary>
internal static class MotionArrow
{
    /// <param name="painter">Draws in the view.</param>
    /// <param name="kind">A slider goes along the axis, anything else around it.</param>
    /// <param name="at">A point on the axis.</param>
    /// <param name="axis">Counter-clockwise when it points at you, as a motor turns.</param>
    /// <param name="reach">How far the part goes from the axis, or along it, in metres. The arrow is outside of that.</param>
    /// <param name="isBothWays">What moves freely goes both ways.</param>
    /// <param name="color">What it is drawn with.</param>
    public static void Draw(IMapPainter painter, JointKind kind, Double3 at, Double3 axis, double reach, bool isBothWays, ThemeColor color)
    {
        var perPoint = painter.View.MetresPerPoint(at.ToVector3());
        if (kind == JointKind.Slider)
        {
            DrawStraight(painter, at, axis * Math.Max(reach + 14 * perPoint, 36 * perPoint), isBothWays, color);
        }
        else
        {
            DrawBent(painter, at, axis, Math.Max(reach + 10 * perPoint, 20 * perPoint), isBothWays, color);
        }
    }

    /// <summary>How far a point is from the axis, or along it for a slider.</summary>
    public static double Away(JointKind kind, Double3 at, Double3 axis, Double3 point)
    {
        return kind == JointKind.Slider ? Math.Abs(Double3.Dot(point - at, axis)) : Double3.Cross(point - at, axis).Length;
    }

    private static void DrawBent(IMapPainter painter, Double3 at, Double3 axis, double radius, bool isBothWays, ThemeColor color)
    {
        const int sides = 18;
        const double bend = 1.9;
        var (u, v) = PolygonMath.PlaneAxes(axis);
        var half = axis * (24 * painter.View.MetresPerPoint(at.ToVector3()));
        painter.Line((at - half).ToVector3(), (at + half).ToVector3(), color, 1.5f);
        for (var i = 0; i < sides; i++)
        {
            painter.Line(On(i), On(i + 1), color, 2.5f);
        }

        DrawTip(painter, On(sides - 1), On(sides), color);
        if (isBothWays)
        {
            DrawTip(painter, On(1), On(0), color);
        }

        Vector3 On(int side)
        {
            var (sin, cos) = Math.SinCos(0.6 + side * bend / sides);
            return (at + (u * cos + v * sin) * radius).ToVector3();
        }
    }

    private static void DrawStraight(IMapPainter painter, Double3 at, Double3 half, bool isBothWays, ThemeColor color)
    {
        var (from, to) = ((at - half).ToVector3(), (at + half).ToVector3());
        painter.Line(from, to, color, 2.5f);
        DrawTip(painter, from, to, color);
        if (isBothWays)
        {
            DrawTip(painter, to, from, color);
        }
    }

    private static void DrawTip(IMapPainter painter, Vector3 from, Vector3 to, ThemeColor color)
    {
        if (!painter.View.TryToScreen(from, out var back) || !painter.View.TryToScreen(to, out var tip) || Vector2.Distance(back, tip) < 0.5f)
        {
            return;
        }

        var way = Vector2.Normalize(tip - back);
        var side = new Vector2(-way.Y, way.X);
        painter.Triangle(tip + way * 8, tip - way * 2 + side * 5, tip - way * 2 - side * 5, color);
    }
}
