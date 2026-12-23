//
// LabelPlacer.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;

namespace Fluint.Levels.Rendering;

/// <summary>Writes names into the picture so that they do not cover each other.</summary>
/// <param name="canvas">Where to draw.</param>
/// <param name="left">The part of the canvas that names may use.</param>
internal sealed class LabelPlacer(Canvas canvas, int left, int top, int right, int bottom)
{
    private const int LongestName = 28;
    private const int Padding = 3;

    private readonly List<(int X, int Y, int W, int H)> _taken = [];

    /// <summary>Keeps names away from a spot, for example an entity's marker.</summary>
    public void Reserve(int x, int y, int w, int h)
    {
        _taken.Add((x, y, w, h));
    }

    /// <summary>
    ///     Writes a name at or near a point. When it has to move away, a line leads back to the point.
    /// </summary>
    /// <returns>False when there was no room.</returns>
    public bool Place(string name, int x, int y, Color color, bool beside)
    {
        var text = name.Length > LongestName ? name[..(LongestName - 2)] + ".." : name;
        var w = Canvas.TextWidth(text) + 2 * Padding;
        var h = PixelFont.Height * 2 + 2 * Padding;

        foreach (var (dx, dy) in Offsets(beside, w, h))
        {
            var (boxX, boxY) = (x + dx - w / 2, y + dy - h / 2);
            if (boxX < left || boxY < top || boxX + w > right || boxY + h > bottom || Overlaps(boxX, boxY, w, h))
            {
                continue;
            }

            var isAway = x < boxX - 12 || x > boxX + w + 12 || y < boxY - 12 || y > boxY + h + 12;
            if (isAway)
            {
                canvas.Line(x, y, Math.Clamp(x, boxX, boxX + w), Math.Clamp(y, boxY, boxY + h), color);
                canvas.Fill(x - 2, y - 2, 5, 5, color);
            }

            canvas.Fill(boxX, boxY, w, h, Color.White, 0.85f);
            canvas.Text(boxX + Padding, boxY + Padding, text, color);
            _taken.Add((boxX - 1, boxY - 1, w + 2, h + 2));
            return true;
        }

        return false;
    }

    // The spot itself, then around it in growing rings.
    private static IEnumerable<(int X, int Y)> Offsets(bool beside, int w, int h)
    {
        if (beside)
        {
            yield return (0, h / 2 + 11);
            yield return (0, -h / 2 - 11);
            yield return (w / 2 + 13, 0);
            yield return (-w / 2 - 13, 0);
        }
        else
        {
            yield return (0, 0);
        }

        for (var ring = 1; ring <= 10; ring++)
        {
            for (var step = 0; step < 16; step++)
            {
                var (sin, cos) = Math.SinCos(step * Math.PI / 8);
                yield return ((int)(cos * (ring * 14 + w / 2)), (int)(-sin * ring * (h + 3)));
            }
        }
    }

    private bool Overlaps(int x, int y, int w, int h)
    {
        foreach (var other in _taken)
        {
            if (x < other.X + other.W && other.X < x + w && y < other.Y + other.H && other.Y < y + h)
            {
                return true;
            }
        }

        return false;
    }
}
