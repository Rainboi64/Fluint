//
// Canvas.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;

namespace Fluint.Levels.Rendering;

/// <summary>A colour with channels from 0 to 1.</summary>
internal readonly record struct Color(float R, float G, float B)
{
    public static Color White => new(1, 1, 1);

    public static Color Gray(float value)
    {
        return new Color(value, value, value);
    }

    public Color Mix(Color other, float amount)
    {
        return new Color(R + (other.R - R) * amount, G + (other.G - G) * amount, B + (other.B - B) * amount);
    }

    public Color Times(Color other)
    {
        return new Color(R * other.R, G * other.G, B * other.B);
    }

    public Color Shade(float light)
    {
        return new Color(R * light, G * light, B * light);
    }
}

/// <summary>Pixels to draw flat things on: lines, boxes and text.</summary>
internal sealed class Canvas(int width, int height)
{
    private readonly byte[] _pixels = new byte[width * height * 4];

    public int Width => width;

    public int Height => height;

    public byte[] Pixels => _pixels;

    public void Blend(int x, int y, Color color, float opacity = 1)
    {
        if (x < 0 || y < 0 || x >= width || y >= height)
        {
            return;
        }

        var i = (y * width + x) * 4;
        _pixels[i] = Mix(_pixels[i], color.R);
        _pixels[i + 1] = Mix(_pixels[i + 1], color.G);
        _pixels[i + 2] = Mix(_pixels[i + 2], color.B);
        _pixels[i + 3] = 255;

        byte Mix(byte below, float above)
        {
            return (byte)(below + (above * 255 - below) * opacity + 0.5f);
        }
    }

    public void Clear()
    {
        _pixels.AsSpan().Fill(255);
    }

    /// <summary>A canvas of a fraction of the size, in which every pixel is the average of those it replaces.</summary>
    public Canvas ScaleDown(int factor)
    {
        var small = new Canvas(width / factor, height / factor);
        for (var y = 0; y < small.Height; y++)
        {
            for (var i = 0; i < small.Width * 4; i++)
            {
                var sum = factor * factor / 2;
                for (var row = 0; row < factor; row++)
                {
                    for (var column = 0; column < factor; column++)
                    {
                        sum += _pixels[((y * factor + row) * width + i / 4 * factor + column) * 4 + i % 4];
                    }
                }

                small._pixels[y * small.Width * 4 + i] = (byte)(sum / (factor * factor));
            }
        }

        return small;
    }

    public void Fill(int x, int y, int w, int h, Color color, float opacity = 1)
    {
        for (var row = Math.Max(y, 0); row < Math.Min(y + h, height); row++)
        {
            for (var column = Math.Max(x, 0); column < Math.Min(x + w, width); column++)
            {
                Blend(column, row, color, opacity);
            }
        }
    }

    public void Line(double x0, double y0, double x1, double y1, Color color)
    {
        var steps = (int)Math.Ceiling(Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0)));
        for (var i = 0; i <= steps; i++)
        {
            var t = steps == 0 ? 0 : (double)i / steps;
            Blend((int)Math.Floor(x0 + (x1 - x0) * t), (int)Math.Floor(y0 + (y1 - y0) * t), color);
        }
    }

    public static int TextWidth(string text, int scale = 2)
    {
        return Math.Max(0, text.Length * (PixelFont.Width + 1) * scale - scale);
    }

    public void Text(int x, int y, string text, Color color, int scale = 2)
    {
        foreach (var letter in text)
        {
            for (var column = 0; column < PixelFont.Width; column++)
            {
                for (var row = 0; row < PixelFont.Height; row++)
                {
                    if (PixelFont.IsSet(letter, column, row))
                    {
                        Fill(x + column * scale, y + row * scale, scale, scale, color);
                    }
                }
            }

            x += (PixelFont.Width + 1) * scale;
        }
    }
}
