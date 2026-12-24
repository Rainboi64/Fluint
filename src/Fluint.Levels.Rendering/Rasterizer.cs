//
// Rasterizer.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using Fluint.Layer.Levels.Geometry;

namespace Fluint.Levels.Rendering;

/// <summary>
///     Draws triangles and lines in the right order without sorting them: for every pixel it remembers how near the
///     thing drawn there is, and only draws over it what is nearer (a <i>z-buffer</i>).
/// </summary>
internal sealed class Rasterizer
{
    public const int Nobody = -1;

    private readonly Camera _camera;
    private readonly double[] _nearness;
    private readonly int[] _owners;

    public Rasterizer(Camera camera, Canvas canvas)
    {
        (_camera, Canvas) = (camera, canvas);
        _nearness = new double[canvas.Width * canvas.Height];
        _owners = new int[_nearness.Length];
        Array.Fill(_nearness, double.NegativeInfinity);
        Array.Fill(_owners, Nobody);
    }

    public Canvas Canvas { get; }

    /// <summary>Whose surface is seen at a pixel, or <see cref="Nobody" />.</summary>
    public int OwnerAt(int x, int y)
    {
        return _owners[y * Canvas.Width + x];
    }

    /// <param name="polygon">What to draw. Its image is used when it has one.</param>
    /// <param name="finish">Makes the colour of the picture from that of the material, for example darker.</param>
    public void Fill(ScenePolygon polygon, Func<Color, Color> finish)
    {
        var color = finish(polygon.Color);
        for (var i = 0; i < polygon.Triangles.Length; i += 3)
        {
            var corners = new List<ViewCorner>(4);
            for (var j = 0; j < 3; j++)
            {
                var corner = polygon.Triangles[i + j];
                var (u, v) = polygon.Skin?.Coordinates[corner] ?? default;
                corners.Add(new ViewCorner(_camera.ToView(polygon.Corners[corner]), u, v));
            }

            if (_camera.IsPerspective)
            {
                corners = ClipNear(corners);
            }

            // Cutting off a corner leaves four corners: two triangles.
            for (var j = 2; j < corners.Count; j++)
            {
                FillTriangle(corners[0], corners[j - 1], corners[j], color, polygon.Skin, finish, polygon.Owner);
            }
        }
    }

    /// <summary>
    ///     Draws the parts of a line that nothing is in front of, or with <paramref name="hidden" /> exactly the
    ///     other parts.
    /// </summary>
    public void Line(Double3 a, Double3 b, Color color, float opacity, bool hidden = false, int thickness = 2)
    {
        var (from, to) = (_camera.ToView(a), _camera.ToView(b));
        if (_camera.IsPerspective)
        {
            if (from.Z < Camera.Near && to.Z < Camera.Near)
            {
                return;
            }

            if (from.Z < Camera.Near)
            {
                from += (to - from) * ((Camera.Near - from.Z) / (to.Z - from.Z));
            }
            else if (to.Z < Camera.Near)
            {
                to += (from - to) * ((Camera.Near - to.Z) / (from.Z - to.Z));
            }
        }

        var (start, end) = (_camera.ToScreen(from), _camera.ToScreen(to));
        if (!ClipToCanvas(ref start, ref end))
        {
            return;
        }

        var steps = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(end.X - start.X), Math.Abs(end.Y - start.Y))));
        var mostlyHorizontal = Math.Abs(end.X - start.X) >= Math.Abs(end.Y - start.Y);
        for (var i = 0; i <= steps; i++)
        {
            var t = (double)i / steps;
            var x = (int)Math.Floor(start.X + (end.X - start.X) * t);
            var y = (int)Math.Floor(start.Y + (end.Y - start.Y) * t);
            if (IsVisible(x, y, start.Nearness + (end.Nearness - start.Nearness) * t) == hidden)
            {
                continue;
            }

            for (var k = 0; k < thickness; k++)
            {
                Canvas.Blend(mostlyHorizontal ? x : x - k, mostlyHorizontal ? y - k : y, color, opacity);
            }
        }
    }

    /// <summary>Whether a point in the world is in front of everything drawn so far.</summary>
    public bool IsVisible(Double3 world)
    {
        var at = _camera.ToScreen(_camera.ToView(world));
        return at.X >= 0 && at.X < Canvas.Width && at.Y >= 0 && at.Y < Canvas.Height && IsVisible((int)at.X, (int)at.Y, at.Nearness);
    }

    // A line lies in the surfaces it borders, so it must not count as hidden by them. A pixel's surface is
    // measured at the middle of the pixel; looking at the neighbours too makes up for the difference.
    private bool IsVisible(int x, int y, double nearness)
    {
        var limit = nearness + (_camera.IsPerspective ? nearness * 0.003 : 0.01);
        for (var row = Math.Max(0, y - 1); row <= Math.Min(Canvas.Height - 1, y + 1); row++)
        {
            for (var column = Math.Max(0, x - 1); column <= Math.Min(Canvas.Width - 1, x + 1); column++)
            {
                if (_nearness[row * Canvas.Width + column] <= limit)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private void FillTriangle(ViewCorner first, ViewCorner second, ViewCorner third, Color color, SceneSkin? skin, Func<Color, Color> finish, int owner)
    {
        var (a, b, c) = (_camera.ToScreen(first.At), _camera.ToScreen(second.At), _camera.ToScreen(third.At));
        var area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        if (Math.Abs(area) < 1e-9)
        {
            return;
        }

        var top = (int)Math.Max(0, Math.Floor(Math.Min(a.Y, Math.Min(b.Y, c.Y))));
        var bottom = (int)Math.Min(Canvas.Height - 1, Math.Ceiling(Math.Max(a.Y, Math.Max(b.Y, c.Y))));
        var left = (int)Math.Max(0, Math.Floor(Math.Min(a.X, Math.Min(b.X, c.X))));
        var right = (int)Math.Min(Canvas.Width - 1, Math.Ceiling(Math.Max(a.X, Math.Max(b.X, c.X))));
        for (var y = top; y <= bottom; y++)
        {
            for (var x = left; x <= right; x++)
            {
                // How much of each corner is in this pixel ("barycentric coordinates"). Negative means outside.
                var (px, py) = (x + 0.5, y + 0.5);
                var wc = ((b.X - a.X) * (py - a.Y) - (b.Y - a.Y) * (px - a.X)) / area;
                var wb = ((px - a.X) * (c.Y - a.Y) - (py - a.Y) * (c.X - a.X)) / area;
                var wa = 1 - wb - wc;
                if (wa < -1e-9 || wb < -1e-9 || wc < -1e-9)
                {
                    continue;
                }

                var nearness = wa * a.Nearness + wb * b.Nearness + wc * c.Nearness;
                var i = y * Canvas.Width + x;
                if (nearness > _nearness[i])
                {
                    _nearness[i] = nearness;
                    _owners[i] = owner;
                    Canvas.Blend(x, y, skin == null ? color : finish(ColorAt(px, py)));
                }
            }
        }

        return;

        Color ColorAt(double px, double py)
        {
            var (u, v) = CoordinateAt(px, py);
            var (uRight, vRight) = CoordinateAt(px + 1, py);
            var (uDown, vDown) = CoordinateAt(px, py + 1);
            return skin!.Texture.At(u, v, (uRight - u, vRight - v), (uDown - u, vDown - v)).Times(skin.Tint);
        }

        (double U, double V) CoordinateAt(double px, double py)
        {
            var wc = ((b.X - a.X) * (py - a.Y) - (b.Y - a.Y) * (px - a.X)) / area;
            var wb = ((px - a.X) * (c.Y - a.Y) - (py - a.Y) * (c.X - a.X)) / area;
            var wa = 1 - wb - wc;
            if (_camera.IsPerspective)
            {
                // What is farther away is smaller in the picture, so equal steps there are not equal steps on the wall.
                (wa, wb, wc) = (wa * a.Nearness, wb * b.Nearness, wc * c.Nearness);
                var sum = Math.Max(wa + wb + wc, 1e-9);
                (wa, wb, wc) = (wa / sum, wb / sum, wc / sum);
            }

            return (wa * first.U + wb * second.U + wc * third.U, wa * first.V + wb * second.V + wc * third.V);
        }
    }

    private static List<ViewCorner> ClipNear(List<ViewCorner> corners)
    {
        var kept = new List<ViewCorner>(4);
        for (var i = 0; i < corners.Count; i++)
        {
            var (a, b) = (corners[i], corners[(i + 1) % corners.Count]);
            if (a.At.Z >= Camera.Near)
            {
                kept.Add(a);
            }

            if (a.At.Z >= Camera.Near != b.At.Z >= Camera.Near)
            {
                var t = (Camera.Near - a.At.Z) / (b.At.Z - a.At.Z);
                kept.Add(new ViewCorner(a.At + (b.At - a.At) * t, a.U + (b.U - a.U) * t, a.V + (b.V - a.V) * t));
            }
        }

        return kept;
    }

    // Liang-Barsky: narrows the part of the line, from t0 to t1, side by side.
    private bool ClipToCanvas(ref ScreenPoint a, ref ScreenPoint b)
    {
        var (t0, t1) = (0.0, 1.0);
        var (dx, dy) = (b.X - a.X, b.Y - a.Y);
        if (!Side(-dx, a.X) || !Side(dx, Canvas.Width - 1e-6 - a.X) || !Side(-dy, a.Y) || !Side(dy, Canvas.Height - 1e-6 - a.Y))
        {
            return false;
        }

        (a, b) = (At(a, b, t0), At(a, b, t1));
        return true;

        bool Side(double direction, double distance)
        {
            if (direction == 0)
            {
                return distance >= 0;
            }

            var t = distance / direction;
            if (direction < 0)
            {
                t0 = Math.Max(t0, t);
            }
            else
            {
                t1 = Math.Min(t1, t);
            }

            return t0 <= t1;
        }

        static ScreenPoint At(ScreenPoint a, ScreenPoint b, double t)
        {
            return new ScreenPoint(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Nearness + (b.Nearness - a.Nearness) * t);
        }
    }

    /// <summary>A corner as the camera sees it, and the place in the image that belongs there.</summary>
    private readonly record struct ViewCorner(Double3 At, double U, double V);
}
