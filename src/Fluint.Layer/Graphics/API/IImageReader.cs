//
// IImageReader.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.IO;

namespace Fluint.Layer.Graphics.API;

/// <summary>Turns the content of a picture file into pixels. It needs no graphics card, so any thread may do it.</summary>
[Initialization(InitializationMethod.Singleton)]
public interface IImageReader : IModule
{
    /// <summary>Whether a file with this name is a kind of picture that can be read.</summary>
    bool CanRead(string name);

    /// <summary>The pixels of a picture.</summary>
    /// <param name="file">The whole content of the file.</param>
    /// <param name="most">A picture that is wider or higher than this many pixels is made smaller, and keeps its shape.</param>
    /// <exception cref="InvalidDataException">It is damaged, too large, or not a picture.</exception>
    ImagePixels Read(byte[] file, int most = int.MaxValue);

    /// <summary>How many pixels a picture says it has. Costs nothing, because only the beginning of the file is looked at.</summary>
    /// <returns>Null when it is not a picture.</returns>
    (int Width, int Height)? Measure(byte[] file);
}

/// <param name="Width">In pixels.</param>
/// <param name="Height">In pixels.</param>
/// <param name="Data">Red, green, blue and alpha of each pixel, one byte each, from the top left. As <see cref="ITexture" /> takes it.</param>
public sealed record ImagePixels(int Width, int Height, byte[] Data)
{
    private (byte R, byte G, byte B)? _average;

    /// <summary>
    ///     The colour that it has from far away: all pixels mixed as light mixes, and not as numbers, which would come out too dark. It is calculated when
    ///     somebody asks for the first time, which takes a few milliseconds, so ask where that does not matter.
    /// </summary>
    public (byte R, byte G, byte B) Average => _average ??= Mixed();

    private (byte R, byte G, byte B) Mixed()
    {
        // Thousands of pixels, evenly spread, say the same as millions.
        const int Most = 65536;
        var step = Math.Max(Data.Length / 4 / Most, 1) | 1;
        Span<long> counts = stackalloc long[3 * 256];
        counts.Clear();
        var all = 0;
        for (var at = 0; at + 3 < Data.Length; at += step * 4, all++)
        {
            counts[Data[at]]++;
            counts[256 + Data[at + 1]]++;
            counts[512 + Data[at + 2]]++;
        }

        var (r, g, b) = (Channel(counts[..256], all), Channel(counts[256..512], all), Channel(counts[512..], all));
        return (r, g, b);

        static byte Channel(ReadOnlySpan<long> counts, int all)
        {
            var light = 0.0;
            for (var i = 0; i < 256; i++)
            {
                light += counts[i] * (i <= 10 ? i / 255.0 / 12.92 : Math.Pow((i / 255.0 + 0.055) / 1.055, 2.4));
            }

            light /= Math.Max(all, 1);
            return (byte)Math.Round(255 * (light <= 0.0031308 ? light * 12.92 : 1.055 * Math.Pow(light, 1 / 2.4) - 0.055));
        }
    }
}
