//
// Texture.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using Fluint.Layer.Graphics.API;

namespace Fluint.Levels.Rendering;

/// <summary>An image that repeats without end, and that can be asked for its average over a pixel of the picture.</summary>
/// <remarks>
///     It keeps smaller and smaller versions of the image (<i>mip levels</i>). Far away one pixel covers many of the image; to pick
///     only one of them would give a random pattern instead of the average colour.
/// </remarks>
internal sealed class Texture(ImagePixels image)
{
    // Looks at a wall from the side: a pixel covers much more of the image in one direction than in the other.
    private const int MostTaps = 8;

    // As far as they were needed.
    private readonly List<ImagePixels> _levels = [image];

    /// <param name="u">Across, in repeats.</param>
    /// <param name="v">Upwards, in repeats.</param>
    /// <param name="alongX">How far u and v move to the next pixel of the picture on the right.</param>
    /// <param name="alongY">The same for the pixel below.</param>
    public Color At(double u, double v, (double U, double V) alongX, (double U, double V) alongY)
    {
        var (long1, short1) = (Length(alongX), Length(alongY));
        var along = alongX;
        if (long1 < short1)
        {
            (long1, short1, along) = (short1, long1, alongY);
        }

        var taps = long1 <= 1 ? 1 : (int)Math.Clamp(Math.Ceiling(long1 / Math.Max(short1, 1)), 1, MostTaps);
        var level = Level((int)Math.Round(Math.Log2(Math.Max(Math.Max(long1 / taps, short1), 1))));
        float r = 0, g = 0, b = 0;
        for (var i = 0; i < taps; i++)
        {
            var t = (i + 0.5) / taps - 0.5;
            var color = Between(level, u + along.U * t, v + along.V * t);
            (r, g, b) = (r + color.R, g + color.G, b + color.B);
        }

        return new Color(r / taps, g / taps, b / taps);

        double Length((double U, double V) step)
        {
            return Math.Sqrt(step.U * image.Width * (step.U * image.Width) + step.V * image.Height * (step.V * image.Height));
        }
    }

    private ImagePixels Level(int number)
    {
        while (_levels.Count <= number && _levels[^1] is { } last && (last.Width > 1 || last.Height > 1))
        {
            _levels.Add(Half(last));
        }

        return _levels[Math.Min(number, _levels.Count - 1)];
    }

    // The mix of the four pixels around a point (bilinear). The first row of an image is its top, and v goes up.
    private static Color Between(ImagePixels image, double u, double v)
    {
        var x = (u - Math.Floor(u)) * image.Width - 0.5;
        var y = (Math.Ceiling(v) - v) * image.Height - 0.5;
        var (left, top) = ((int)Math.Floor(x), (int)Math.Floor(y));
        var (right, down) = ((float)(x - left), (float)(y - top));
        var (x0, x1) = (Wrap(left, image.Width), Wrap(left + 1, image.Width));
        var (y0, y1) = (Wrap(top, image.Height) * image.Width, Wrap(top + 1, image.Height) * image.Width);
        var (a, b, c, d) = ((y0 + x0) * 4, (y0 + x1) * 4, (y1 + x0) * 4, (y1 + x1) * 4);
        var (wa, wb, wc, wd) = ((1 - right) * (1 - down), right * (1 - down), (1 - right) * down, right * down);
        var data = image.Data;
        return new Color(Channel(0), Channel(1), Channel(2));

        float Channel(int i)
        {
            return (data[a + i] * wa + data[b + i] * wb + data[c + i] * wc + data[d + i] * wd) / 255;
        }
    }

    private static int Wrap(int value, int count)
    {
        value %= count;
        return value < 0 ? value + count : value;
    }

    private static ImagePixels Half(ImagePixels image)
    {
        var (width, height) = (Math.Max(image.Width / 2, 1), Math.Max(image.Height / 2, 1));
        var data = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            var (top, bottom) = (y * image.Height / height, ((y + 1) * image.Height - 1) / height);
            for (var x = 0; x < width; x++)
            {
                var (left, right) = (x * image.Width / width, ((x + 1) * image.Width - 1) / width);
                for (var channel = 0; channel < 4; channel++)
                {
                    var sum = image.Data[(top * image.Width + left) * 4 + channel] + image.Data[(top * image.Width + right) * 4 + channel]
                                                                                  + image.Data[(bottom * image.Width + left) * 4 + channel]
                                                                                  + image.Data[(bottom * image.Width + right) * 4 + channel];
                    data[(y * width + x) * 4 + channel] = (byte)((sum + 2) / 4);
                }
            }
        }

        return new ImagePixels(width, height, data);
    }
}
