//
// BoxHandles.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;
using Fluint.Layer.UI;

namespace Fluint.Editor.Map.Tools;

/// <summary>One of the eight squares around a box in a flat view: -1, 0 or 1 to the right and downwards on the screen.</summary>
internal readonly record struct BoxHandle(int X, int Y);

/// <summary>The rectangle a box is in a flat view, with handles to stretch it. For the selection and for new blocks.</summary>
internal static class BoxHandles
{
    private const float Reach = 7;

    /// <summary>The rectangle on the screen that the handles are on. Never too small to grab.</summary>
    public static (Vector2 Min, Vector2 Max) Rectangle(MapView view, LevelBounds box)
    {
        var (a, b) = (view.ToScreen(box.Min), view.ToScreen(box.Max));
        var (min, max) = (Vector2.Min(a, b), Vector2.Max(a, b));
        const float least = 34;
        var grow = Vector2.Max(new Vector2(least, least) - (max - min), Vector2.Zero) * 0.5f;
        return (min - grow, max + grow);
    }

    /// <summary>The handle under the mouse. Those at the corners win over those between them.</summary>
    public static BoxHandle? At(MapView view, LevelBounds box, Vector2 point)
    {
        BoxHandle? found = null;
        foreach (var handle in All)
        {
            var offset = Position(view, box, handle) - point;
            if (Math.Max(Math.Abs(offset.X), Math.Abs(offset.Y)) <= Reach && (found == null || (handle.X != 0 && handle.Y != 0)))
            {
                found = handle;
            }
        }

        return found;
    }

    public static bool IsInside(MapView view, LevelBounds box, Vector2 point)
    {
        var (min, max) = Rectangle(view, box);
        return point.X >= min.X && point.Y >= min.Y && point.X <= max.X && point.Y <= max.Y;
    }

    /// <summary>The box after dragging one of its handles by a distance in the world.</summary>
    public static LevelBounds Drag(MapView view, LevelBounds box, BoxHandle handle, Vector3 by, float step)
    {
        // To the right on the screen the coordinate gets smaller in some views, and down on the screen it grows in some.
        var (across, along) = ((int)view.Across, (int)view.Along);
        var (right, down) = (handle.X * MathF.Sign(view.Right[across]), -handle.Y * MathF.Sign(view.Up[along]));
        return Snapping.MoveSide(Snapping.MoveSide(box, across, right, by[across], step), along, down, by[along], step);
    }

    /// <summary>The same with what the mouse catches: the side that is dragged then goes exactly there.</summary>
    /// <param name="context">The editor. It is told what was caught.</param>
    /// <param name="box">As it was.</param>
    /// <param name="handle">What is dragged.</param>
    /// <param name="by">How far the mouse has gone.</param>
    /// <param name="pointer">Where it is.</param>
    /// <param name="from">Where it was at the start.</param>
    /// <param name="options">What does not count.</param>
    public static LevelBounds Drag(IMapContext context, LevelBounds box, BoxHandle handle, Vector3 by, Vector2 pointer, Vector2 from, CatchOptions options)
    {
        var view = context.View;
        var (across, along) = ((int)view.Across, (int)view.Along);
        var (right, down) = (handle.X * MathF.Sign(view.Right[across]), -handle.Y * MathF.Sign(view.Up[along]));
        if (handle.X == 0 || handle.Y == 0)
        {
            return handle.X != 0 ? Pull(context, box, across, right, by[across], pointer, from, options) : Pull(context, box, along, down, by[along], pointer, from, options);
        }

        if (Vector2.Distance(pointer, from) < SelectTool.DragThreshold || context.Catch(pointer, options) is not { } caught)
        {
            return Drag(view, box, handle, by, context.GridStep);
        }

        context.Caught = caught;
        by = Vector3.Zero;
        by[across] = caught.Point[across] - (right > 0 ? box.Max : box.Min)[across];
        by[along] = caught.Point[along] - (down > 0 ? box.Max : box.Min)[along];
        return Drag(view, box, handle, by, 0);
    }

    /// <summary>The same for one side of the box.</summary>
    public static LevelBounds Pull(IMapContext context, LevelBounds box, int axis, int sign, float by, Vector2 pointer, Vector2 from, CatchOptions options)
    {
        var side = (sign > 0 ? box.Max : box.Min)[axis];
        var middle = box.Center;
        middle[axis] = side;
        var way = ((LevelAxis)axis).ToVector();
        if (sign == 0 || Vector2.Distance(pointer, from) < SelectTool.DragThreshold
                      || context.Catch(pointer, options with { Line = (middle, way), Near = middle + way * by }) is not { } caught)
        {
            return Snapping.MoveSide(box, axis, sign, by, context.GridStep);
        }

        context.Caught = caught;
        return Snapping.MoveSide(box, axis, sign, caught.Point[axis] - side, 0);
    }

    public static void Draw(IMapPainter painter, LevelBounds box, BoxHandle? hot, ThemeColor color)
    {
        foreach (var handle in All)
        {
            painter.Handle(Position(painter.View, box, handle), color, handle == hot);
        }
    }

    private static readonly BoxHandle[] All =
        [new(-1, -1), new(0, -1), new(1, -1), new(1, 0), new(1, 1), new(0, 1), new(-1, 1), new(-1, 0)];

    private static Vector2 Position(MapView view, LevelBounds box, BoxHandle handle)
    {
        var (min, max) = Rectangle(view, box);
        return (min + max) * 0.5f + new Vector2((max.X - min.X) * 0.5f * handle.X, (max.Y - min.Y) * 0.5f * handle.Y);
    }
}
