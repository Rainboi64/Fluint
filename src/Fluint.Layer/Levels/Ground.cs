//
// Ground.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Fluint.Layer.Ecs;

namespace Fluint.Layer.Levels;

/// <summary>
///     The object is ground: a smooth surface that has a height in every cell of a flat field, and is shaped by hand. The position of its
///     <see cref="Pose" /> is its middle, at height 0. It can be moved, but always lies flat.
/// </summary>
/// <param name="Material">What it is made of.</param>
/// <param name="Heights">How high it is.</param>
[Component("fluint.ground")]
public readonly record struct Ground(string Material, GroundHeights Heights);

/// <summary>How high ground is in every cell, in metres above its place. It never changes: shaping it makes another one, see <see cref="With" />.</summary>
/// <remarks>
///     It is cut into tiles, and two of these share the tiles in which nothing is different. So a stroke of the brush in a large ground costs as
///     much as the tiles it touches, in the undo history and on the graphics card too.
/// </remarks>
[JsonConverter(typeof(GroundHeightsConverter))]
public sealed class GroundHeights : IEquatable<GroundHeights>
{
    /// <summary>So many cells a tile is wide and deep.</summary>
    public const int TileSide = 64;

    /// <summary>The most cells it can have along one side.</summary>
    public const int MostSide = 2048;

    private readonly GroundTile[] _tiles;

    private GroundHeights(int east, int south, float cell, GroundTile[] tiles)
    {
        (East, South, CellSize, _tiles) = (east, south, cell, tiles);
    }

    /// <summary>The number of cells along x.</summary>
    public int East
    {
        get;
    }

    /// <summary>The number of cells along z.</summary>
    public int South
    {
        get;
    }

    /// <summary>The length of a side of a cell, in metres.</summary>
    public float CellSize
    {
        get;
    }

    public int TilesEast => TilesIn(East);

    public int TilesSouth => TilesIn(South);

    /// <summary>The tiles, first along x, then along z. One that is another object than before has other heights.</summary>
    public IReadOnlyList<GroundTile> Tiles => _tiles;

    public float this[int east, int south]
    {
        get
        {
            var tile = _tiles[east / TileSide + TilesIn(East) * (south / TileSide)];
            return tile.Heights[east % TileSide + tile.Width * (south % TileSide)];
        }
    }

    /// <summary>Ground that is flat.</summary>
    /// <exception cref="ArgumentOutOfRangeException">It has no cells or too many, or they have no size. See <see cref="IsUsable" />.</exception>
    public static GroundHeights Flat(int east, int south, float cell, float height = 0)
    {
        if (!IsUsable(east, south, cell))
        {
            throw new ArgumentOutOfRangeException(nameof(east), $"Ground cannot have {east} × {south} cells of {cell} m.");
        }

        var tiles = new GroundTile[TilesIn(east) * TilesIn(south)];
        for (var tile = 0; tile < tiles.Length; tile++)
        {
            var (_, _, width, depth) = RangeOf(east, south, tile);
            var heights = new float[width * depth];
            Array.Fill(heights, height);
            tiles[tile] = new GroundTile(width, heights);
        }

        return new GroundHeights(east, south, cell, tiles);
    }

    public static bool IsUsable(int east, int south, float cell)
    {
        return east is > 0 and <= MostSide && south is > 0 and <= MostSide && cell is >= 0.001f and <= 1000;
    }

    /// <summary>The cells in a tile: from which one, and how many. Those on the last sides can be smaller.</summary>
    public (int East, int South, int Width, int Depth) RangeOf(int tile)
    {
        return RangeOf(East, South, tile);
    }

    /// <summary>The same with other heights in some tiles.</summary>
    /// <param name="changes">All heights of each of these tiles, first along x, then along z. They are taken over and must not be changed after.</param>
    public GroundHeights With(IEnumerable<(int Tile, float[] Heights)> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        var tiles = (GroundTile[])_tiles.Clone();
        foreach (var (tile, heights) in changes)
        {
            var (_, _, width, depth) = RangeOf(tile);
            if (heights.Length != width * depth)
            {
                throw new ArgumentException("The heights do not fit the tile.", nameof(changes));
            }

            tiles[tile] = new GroundTile(width, heights);
        }

        return new GroundHeights(East, South, CellSize, tiles);
    }

    public bool Equals(GroundHeights? other)
    {
        return ReferenceEquals(this, other) || (other is not null && (East, South, CellSize) == (other.East, other.South, other.CellSize)
                                                                  && _tiles.AsSpan().SequenceEqual(other._tiles));
    }

    public override bool Equals(object? obj)
    {
        return Equals(obj as GroundHeights);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(East, South, CellSize, _tiles[0]);
    }

    private static int TilesIn(int cells)
    {
        return (cells + TileSide - 1) / TileSide;
    }

    private static (int East, int South, int Width, int Depth) RangeOf(int cellsEast, int cellsSouth, int tile)
    {
        var (east, south) = (tile % TilesIn(cellsEast) * TileSide, tile / TilesIn(cellsEast) * TileSide);
        return (east, south, Math.Min(TileSide, cellsEast - east), Math.Min(TileSide, cellsSouth - south));
    }

    internal static GroundHeights? From(int east, int south, float cell, IReadOnlyList<string> packed)
    {
        if (!IsUsable(east, south, cell) || packed.Count != TilesIn(east) * TilesIn(south))
        {
            return null;
        }

        var tiles = packed.Select((text, tile) => GroundTile.From(RangeOf(east, south, tile) is var range ? range.Width : 0, range.Depth, text)).ToArray();
        return Array.TrueForAll(tiles, tile => tile != null) ? new GroundHeights(east, south, cell, tiles!) : null;
    }
}

/// <summary>Some of the cells of <see cref="GroundHeights" />. It never changes.</summary>
public sealed class GroundTile : IEquatable<GroundTile>
{
    private readonly float[] _heights;
    private string? _packed;

    internal GroundTile(int width, float[] heights)
    {
        (Width, _heights, Least, Most) = (width, heights, heights.Min(), heights.Max());
    }

    /// <summary>In cells.</summary>
    public int Width
    {
        get;
    }

    /// <summary>First along x, then along z.</summary>
    public ReadOnlySpan<float> Heights => _heights;

    public float Least
    {
        get;
    }

    public float Most
    {
        get;
    }

    /// <summary>The heights as text, which is short when many are alike.</summary>
    internal string Packed => _packed ??= Pack();

    public bool Equals(GroundTile? other)
    {
        return ReferenceEquals(this, other) || (other is not null && Width == other.Width && _heights.AsSpan().SequenceEqual(other._heights));
    }

    public override bool Equals(object? obj)
    {
        return Equals(obj as GroundTile);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Width, _heights.Length, Least, Most);
    }

    private string Pack()
    {
        var bytes = new byte[_heights.Length * 4];
        for (var i = 0; i < _heights.Length; i++)
        {
            // The first bytes of all of them, then the second ones: beside each other they are alike.
            var bits = BitConverter.SingleToUInt32Bits(_heights[i]);
            for (var part = 0; part < 4; part++)
            {
                bytes[part * _heights.Length + i] = (byte)(bits >> (8 * part));
            }
        }

        using var packed = new MemoryStream();
        using (var stream = new DeflateStream(packed, CompressionLevel.Optimal, true))
        {
            stream.Write(bytes);
        }

        return Convert.ToBase64String(packed.GetBuffer(), 0, (int)packed.Length);
    }

    internal static GroundTile? From(int width, int depth, string packed)
    {
        var heights = new float[width * depth];
        try
        {
            var bytes = new byte[heights.Length * 4];
            using var stream = new DeflateStream(new MemoryStream(Convert.FromBase64String(packed)), CompressionMode.Decompress);
            stream.ReadExactly(bytes);
            Span<byte> one = stackalloc byte[4];
            for (var i = 0; i < heights.Length; i++)
            {
                for (var part = 0; part < 4; part++)
                {
                    one[part] = bytes[part * heights.Length + i];
                }

                heights[i] = BinaryPrimitives.ReadSingleLittleEndian(one);
                if (!float.IsFinite(heights[i]))
                {
                    return null;
                }
            }

            return new GroundTile(width, heights) { _packed = packed };
        }
        catch (Exception exception) when (exception is FormatException or InvalidDataException or EndOfStreamException)
        {
            return null;
        }
    }
}

internal sealed class GroundHeightsConverter : JsonConverter<GroundHeights>
{
    public override GroundHeights Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var file = JsonSerializer.Deserialize<File>(ref reader, JsonSerializerOptions.Web);
        return (file is { Tiles: not null } ? GroundHeights.From(file.East, file.South, file.Cell, [.. file.Tiles.Select(tile => tile ?? "")]) : null)
               ?? throw new JsonException("The heights of the ground are damaged.");
    }

    public override void Write(Utf8JsonWriter writer, GroundHeights value, JsonSerializerOptions options)
    {
        JsonSerializer.Serialize(writer, new File(value.East, value.South, value.CellSize, [.. value.Tiles.Select(tile => tile.Packed)]), JsonSerializerOptions.Web);
    }

    private sealed record File(int East, int South, float Cell, string[] Tiles);
}
