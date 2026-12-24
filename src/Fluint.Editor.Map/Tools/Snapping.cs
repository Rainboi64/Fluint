//
// Snapping.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Globalization;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Map;
using Fluint.Layer.Mathematics;

namespace Fluint.Editor.Map.Tools;

/// <summary>Small calculations that all tools share.</summary>
internal static class Snapping
{
    /// <param name="value">In metres.</param>
    /// <param name="step">See <c>IMapContext.GridStep</c>; 0 leaves the value alone.</param>
    public static float Snap(float value, float step)
    {
        return new LevelGrid(step, true).SnapValue(value);
    }

    public static Vector3 Snap(Vector3 point, float step)
    {
        return new LevelGrid(step, true).SnapPoint(point);
    }

    /// <summary>
    ///     How far to move a box so that its lower corner lands on the grid. Along an axis where the mouse has moved less
    ///     than half a step it stays exactly where it is, even when it is not on the grid.
    /// </summary>
    public static Vector3 SnapMove(LevelBounds box, Vector3 by, float step)
    {
        var result = by;
        for (var axis = 0; axis < 3 && step > 0; axis++)
        {
            result[axis] = Math.Abs(by[axis]) < step * 0.5f ? 0 : Snap(box.Min[axis] + by[axis], step) - box.Min[axis];
        }

        return result;
    }

    /// <summary>
    ///     How far to move a point in a direction so that it lands on the grid. In a direction that is not an axis there is no
    ///     grid to land on, and the distance itself is a multiple of the step.
    /// </summary>
    public static float SnapAlong(Vector3 origin, Vector3 direction, float distance, float step)
    {
        for (var axis = 0; axis < 3; axis++)
        {
            if (Math.Abs(direction[axis]) > 0.9999f)
            {
                var by = Vector3.Zero;
                by[axis] = distance * direction[axis];
                return SnapMove(new LevelBounds(origin, origin), by, step)[axis] * direction[axis];
            }
        }

        return Snap(distance, step);
    }

    /// <summary>The next multiples of a step from a value, upwards or downwards. A value between two of them goes to the nearest in that direction first.</summary>
    /// <param name="offset">What is on the multiples is the value plus this.</param>
    public static float Next(float value, float offset, float step, int count)
    {
        var place = (value + offset) / step;
        // What is on a multiple already, apart from rounding, goes a whole step.
        var next = count > 0 ? MathF.Floor(place + 1e-3f) + count : count < 0 ? MathF.Ceiling(place - 1e-3f) + count : place;
        return MathF.Round(next * step - offset, 4);
    }

    /// <summary>How far one step of scrolling goes: a grid step, also while snapping is off, and with <paramref name="isFine" /> a quarter of it.</summary>
    public static float ScrollStep(IMapContext context, bool isFine)
    {
        return Math.Max(context.Session.Grid.Size, 0.001f) * (isFine ? 0.25f : 1);
    }

    /// <summary>How far a box has to be moved after scrolling: further in the direction it was going, or back.</summary>
    public static Vector3 ScrollMove(LevelBounds box, Vector3 by, Vector3 way, float step, int count)
    {
        for (var axis = 0; axis < 3; axis++)
        {
            if (Math.Abs(way[axis]) > 0.9999f)
            {
                // Along an axis the box lands on the grid, as it does with the mouse.
                by[axis] = Next(by[axis], box.Min[axis], step, way[axis] > 0 ? count : -count);
                return by;
            }
        }

        return way * Next(Vector3.Dot(by, way), 0, step, count);
    }

    /// <summary>The box with one side moved, but never through the opposite one.</summary>
    /// <param name="sign">1 for the side with the larger coordinate, -1 for the other, 0 for none.</param>
    public static LevelBounds MoveSide(LevelBounds box, int axis, int sign, float by, float step)
    {
        var (min, max) = (box.Min, box.Max);
        var least = step > 0 ? step : 0.01f;
        if (sign > 0)
        {
            max[axis] = Math.Max(Snap(max[axis] + by, step), min[axis] + least);
        }
        else if (sign < 0)
        {
            min[axis] = Math.Min(Snap(min[axis] + by, step), max[axis] - least);
        }

        return new LevelBounds(min, max);
    }

    public static bool IsShiftHeld(this IInputManager input)
    {
        return input.IsKeyHeld(Key.LeftShift) || input.IsKeyHeld(Key.RightShift);
    }

    public static bool IsAltHeld(this IInputManager input)
    {
        return input.IsKeyHeld(Key.LeftAlt) || input.IsKeyHeld(Key.RightAlt);
    }

    /// <summary>Ctrl, or Cmd on a Mac.</summary>
    public static bool IsCommandHeld(this IInputManager input)
    {
        return input.IsKeyHeld(Key.LeftControl) || input.IsKeyHeld(Key.RightControl)
                                                || input.IsKeyHeld(Key.LeftSuper) || input.IsKeyHeld(Key.RightSuper);
    }

    /// <summary>A length for people: <c>2.5 m</c>.</summary>
    public static string Metres(float value)
    {
        return value.ToString("0.###", CultureInfo.InvariantCulture) + " m";
    }

    /// <summary>A size for people: <c>2 × 3 × 0.5 m</c>.</summary>
    public static string Metres(Vector3 size)
    {
        return $"{Number(size.X)} × {Number(size.Y)} × {Number(size.Z)} m";
    }

    /// <summary>A length without the unit.</summary>
    public static string Number(float value)
    {
        // -0 is a leftover of rounding and looks like a mistake.
        return (MathF.Round(value, 3) + 0f).ToString("0.###", CultureInfo.InvariantCulture);
    }
}
