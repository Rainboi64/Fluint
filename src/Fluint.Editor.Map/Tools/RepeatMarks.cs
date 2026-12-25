//
// RepeatMarks.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;
using Fluint.Layer.UI.Panels;

namespace Fluint.Editor.Map.Tools;

/// <summary>What is drawn of a repeat beside the objects: its rows, its circle and axis, or its mirror.</summary>
internal static class RepeatMarks
{
    /// <summary>The box around the first, or null when there is nothing in it.</summary>
    public static LevelBounds? FirstOf(LevelDocument document, Entity repeat)
    {
        return document.AllMembersOf(repeat).Where(member => document.KindOf(member) is not (LevelObjectKind.Group or LevelObjectKind.Joint)).Select(document.BoundsOf)
            .Aggregate((LevelBounds?)null, LevelBounds.Union);
    }

    /// <summary>Where the middle of one of them is, 0 for the first.</summary>
    public static Vector3 MiddleOf(Repeat numbers, Pose frame, Vector3 first, int number)
    {
        return number == 0 ? first : numbers.PlaceOf(frame, number, first).ToWorld(first).ToVector3();
    }

    public static void Draw(IMapPainter painter, LevelDocument document, Entity repeat, ThemeColor color)
    {
        if (!document.Registry.TryGet<Repeat>(repeat, out var numbers) || FirstOf(document, repeat) is not { } box)
        {
            return;
        }

        Draw(painter, numbers, document.PoseOf(repeat), box, color);
    }

    /// <param name="painter">For one view.</param>
    /// <param name="numbers">How many there are, and how far apart.</param>
    /// <param name="frame">Where the axis or the mirror is, and how a grid is turned.</param>
    /// <param name="box">The box around the first.</param>
    /// <param name="color">Of the lines.</param>
    public static void Draw(IMapPainter painter, Repeat numbers, Pose frame, LevelBounds box, ThemeColor color)
    {
        var middle = box.Center;
        CanvasColor faint = (CanvasColor)color with { Opacity = 0.7f };
        switch (numbers.Kind)
        {
            case RepeatKind.Row:
                painter.Line(middle, MiddleOf(numbers, frame, middle, numbers.Count - 1), faint, 1.5f);
                break;
            case RepeatKind.Grid:
                foreach (var (_, end) in EndsOf(numbers, frame, middle))
                {
                    painter.Line(middle, end, faint, 1.5f);
                }

                break;
            case RepeatKind.Around:
                DrawCircle(painter, numbers, frame, box, faint);
                break;
            default:
                DrawMirror(painter, frame, box, faint);
                break;
        }
    }

    /// <summary>The last ones along the sides of a grid, with the number of the side: 0, 1 and 2 for its own X, Y and Z axis.</summary>
    public static IEnumerable<(int Side, Vector3 End)> EndsOf(Repeat numbers, Pose frame, Vector3 middle)
    {
        var (counts, step) = ((int[])[numbers.Count, numbers.CountY, numbers.CountZ], numbers.Step);
        for (var side = 0; side < 3; side++)
        {
            if (counts[side] > 1)
            {
                var way = Vector3.Zero;
                way[side] = step[side] * (counts[side] - 1);
                yield return (side, middle + frame.DirectionToWorld(way).ToVector3());
            }
        }
    }

    // The way that the middle of the first goes, and the axis.
    private static void DrawCircle(IMapPainter painter, Repeat numbers, Pose frame, LevelBounds box, CanvasColor color)
    {
        const int most = 512;
        const float degreesOfLine = 5;
        var (total, up) = (numbers.IsFullCircle ? 360 : (double)numbers.Angle, frame.DirectionToWorld(new Double3(0, 1, 0)));
        var lines = (int)Math.Clamp(Math.Ceiling(Math.Abs(total) / degreesOfLine), 1, most);
        var rise = (double)numbers.Rise * (numbers.Count - 1);
        var middle = box.Center;
        var before = middle;
        for (var i = 1; i <= lines; i++)
        {
            var turn = Repeat.TurnAbout(frame, total * i / lines);
            var next = (frame.Position + Pose.Rotate(turn, (Double3)middle - frame.Position) + up * (rise * i / lines)).ToVector3();
            painter.Line(before, next, color, 1.5f);
            before = next;
        }

        var axis = AxisOf(numbers, frame, box);
        painter.Line(axis.From, axis.To, color, 2.5f);
    }

    /// <summary>The part of the axis that is shown. It ends beside the first and not at its height, where other handles are.</summary>
    public static (Vector3 From, Vector3 To) AxisOf(Repeat numbers, Pose frame, LevelBounds box)
    {
        var up = frame.DirectionToWorld(new Double3(0, 1, 0));
        var foot = (Double3)frame.Position + up * Double3.Dot((Double3)box.Center - frame.Position, up);
        var reach = box.Corners().Max(corner => Math.Abs(Double3.Dot((Double3)corner - box.Center, up))) * 1.25 + 0.1;
        var rise = (double)numbers.Rise * (numbers.Count - 1);
        return ((foot - up * (reach - Math.Min(rise, 0))).ToVector3(), (foot + up * (reach + Math.Max(rise, 0))).ToVector3());
    }

    private static void DrawMirror(IMapPainter painter, Pose frame, LevelBounds box, CanvasColor color)
    {
        var (east, up, south) = (frame.DirectionToWorld(new Double3(1, 0, 0)), frame.DirectionToWorld(new Double3(0, 1, 0)), frame.DirectionToWorld(new Double3(0, 0, 1)));
        Double3 center = box.Center;
        center -= up * Double3.Dot(center - frame.Position, up);
        var (x, z) = (Reach(east), Reach(south));
        Vector3[] corners = [At(-1, -1), At(1, -1), At(1, 1), At(-1, 1)];
        for (var i = 0; i < 4; i++)
        {
            painter.Line(corners[i], corners[(i + 1) % 4], color, 1.5f);
        }

        painter.Line(corners[0], corners[2], color with { Opacity = 0.25f }, 1);
        painter.Line(corners[1], corners[3], color with { Opacity = 0.25f }, 1);

        // A little more than the thing itself.
        double Reach(Double3 way)
        {
            return box.Corners().Max(corner => Math.Abs(Double3.Dot((Double3)corner - box.Center, way))) * 1.15 + 0.1;
        }

        Vector3 At(int a, int b)
        {
            return (center + east * (x * a) + south * (z * b)).ToVector3();
        }
    }
}
