//
// PngWriter.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Fluint.Layer.Threading;

namespace Fluint.Levels.Rendering;

/// <summary>Writes the PNG picture format: a signature and a few "chunks", the pixels compressed with zlib.</summary>
internal static class PngWriter
{
    private static readonly uint[] Checksums = [.. Enumerable.Range(0, 256).Select(value => Enumerable.Range(0, 8).Aggregate((uint)value, (crc, _) => (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1))];

    public static byte[] Write(int width, int height, byte[] rgba)
    {
        return Begin(width, height, rgba).ToEnd();
    }

    public static Steps<byte[]> Begin(int width, int height, byte[] rgba)
    {
        if (rgba.Length != width * height * 4)
        {
            throw new ArgumentException("The number of pixels does not match the size.", nameof(rgba));
        }

        return new Steps<byte[]>(Pieces(width, height, rgba));
    }

    private static IEnumerable<byte[]?> Pieces(int width, int height, byte[] rgba)
    {
        var pace = new Pace();

        using var file = new MemoryStream();
        file.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);

        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8; // Bits per channel.
        header[9] = 6; // Red, green, blue and alpha.
        WriteChunk(file, "IHDR", header);

        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, true))
        {
            // Each row starts with the "filter" used for it. 2 stores the difference to the row above, which is
            // mostly zeros in drawings.
            var stride = width * 4;
            var row = new byte[stride + 1];
            row[0] = 2;
            for (var y = 0; y < height; y++)
            {
                for (var i = 0; i < stride; i++)
                {
                    row[i + 1] = (byte)(rgba[y * stride + i] - (y > 0 ? rgba[(y - 1) * stride + i] : 0));
                }

                zlib.Write(row);
                if (pace.IsOver)
                {
                    yield return null;
                    pace.Begin();
                }
            }
        }

        WriteChunk(file, "IDAT", compressed.ToArray());
        WriteChunk(file, "IEND", []);
        yield return file.ToArray();
    }

    private static void WriteChunk(Stream file, string type, byte[] content)
    {
        var chunk = new byte[4 + content.Length];
        Encoding.ASCII.GetBytes(type, chunk);
        content.CopyTo(chunk, 4);

        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, content.Length);
        file.Write(number);
        file.Write(chunk);
        BinaryPrimitives.WriteUInt32BigEndian(number, Checksum(chunk));
        file.Write(number);
    }

    // CRC-32.
    private static uint Checksum(byte[] bytes)
    {
        var crc = uint.MaxValue;
        foreach (var value in bytes)
        {
            crc = Checksums[(byte)(crc ^ value)] ^ (crc >> 8);
        }

        return ~crc;
    }
}
