//
// ImageReader.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.IO;
using System.Linq;
using Fluint.Layer.Graphics.API;
using StbImageSharp;

namespace Fluint.Graphics.API.Common;

/// <summary>PNG, JPEG, BMP, TGA, PSD, GIF (its first frame) and HDR.</summary>
public sealed class ImageReader : IImageReader
{
    // A small file can claim to be a picture that does not fit into memory.
    private const long MostPixels = 16384L * 16384;

    private static readonly string[] Endings = [".png", ".jpg", ".jpeg", ".bmp", ".tga", ".psd", ".gif", ".hdr"];

    public bool CanRead(string name)
    {
        return Endings.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase);
    }

    public ImagePixels Read(byte[] file, int most = int.MaxValue)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentOutOfRangeException.ThrowIfLessThan(most, 1);
        try
        {
            if (Measure(file) is var (width, height) && (long)width * height > MostPixels)
            {
                throw new InvalidDataException($"The picture has {width} x {height} pixels, which is too large.");
            }

            var image = ImageResult.FromMemory(file, ColorComponents.RedGreenBlueAlpha);
            return Smaller(new ImagePixels(image.Width, image.Height, image.Data), most);
        }
        catch (Exception exception) when (exception is not InvalidDataException)
        {
            // A damaged or unknown file is any exception here.
            throw new InvalidDataException(exception.Message, exception);
        }
    }

    public (int Width, int Height)? Measure(byte[] file)
    {
        ArgumentNullException.ThrowIfNull(file);
        try
        {
            using var stream = new MemoryStream(file);
            return ImageInfo.FromStream(stream) is { } info ? (info.Width, info.Height) : null;
        }
        catch (Exception)
        {
            return null; // The same as for a damaged file in Read: any exception.
        }
    }

    // Each new pixel is the average of those it stands for. What cannot be seen does not count, or its colour would show at the edges.
    private static ImagePixels Smaller(ImagePixels image, int most)
    {
        var longest = Math.Max(image.Width, image.Height);
        if (longest <= most)
        {
            return image;
        }

        var width = Math.Max((int)((long)image.Width * most / longest), 1);
        var height = Math.Max((int)((long)image.Height * most / longest), 1);
        var data = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            var (top, bottom) = ((int)((long)y * image.Height / height), (int)((long)(y + 1) * image.Height / height));
            for (var x = 0; x < width; x++)
            {
                var (left, right) = ((int)((long)x * image.Width / width), (int)((long)(x + 1) * image.Width / width));
                long red = 0, green = 0, blue = 0, alpha = 0;
                for (var row = top; row < bottom; row++)
                {
                    for (var at = (row * image.Width + left) * 4; at < (row * image.Width + right) * 4; at += 4)
                    {
                        var part = image.Data[at + 3];
                        (red, green, blue, alpha) = (red + image.Data[at] * part, green + image.Data[at + 1] * part, blue + image.Data[at + 2] * part, alpha + part);
                    }
                }

                var to = (y * width + x) * 4;
                if (alpha > 0)
                {
                    (data[to], data[to + 1], data[to + 2]) = ((byte)(red / alpha), (byte)(green / alpha), (byte)(blue / alpha));
                }

                data[to + 3] = (byte)(alpha / ((long)(bottom - top) * (right - left)));
            }
        }

        return new ImagePixels(width, height, data);
    }
}
