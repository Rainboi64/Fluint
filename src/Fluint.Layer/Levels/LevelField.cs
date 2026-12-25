//
// LevelField.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;

namespace Fluint.Layer.Levels;

/// <summary>What a value of the level is in every cell now. While the level plays, scripts change it; otherwise it is what the level says.</summary>
/// <remarks>
///     Plain data, so whoever draws or collides can go on when modules are replaced. It is cut into tiles, and each has a version: who
///     has a copy of the cells, on the graphics card for example, only takes over the tiles that are new.
/// </remarks>
public sealed class LevelField
{
    /// <summary>So many cells a tile is wide and deep. It is as high as the grid.</summary>
    public const int TileSide = 64;

    private readonly long[] _tiles;

    /// <param name="name">Of the value.</param>
    /// <param name="info">The grid. Its layers do not matter.</param>
    /// <param name="cells">A <c>byte[]</c>, <c>int[]</c> or <c>float[]</c>, in the order of the numbers of the cells.</param>
    /// <param name="default">What a cell has that nobody has changed.</param>
    public LevelField(string name, CellGridInfo info, Array cells, double @default = 0)
    {
        ArgumentNullException.ThrowIfNull(info);
        ArgumentNullException.ThrowIfNull(cells);
        if (cells.Length != info.CellCount || cells is not (byte[] or int[] or float[]))
        {
            throw new ArgumentException("The cells do not fit the grid.", nameof(cells));
        }

        (Name, Info, Cells, Default) = (name, info, cells, @default);
        (TilesEast, TilesSouth) = ((info.East + TileSide - 1) / TileSide, (info.South + TileSide - 1) / TileSide);
        _tiles = new long[TilesEast * TilesSouth];
    }

    public string Name
    {
        get;
    }

    public CellGridInfo Info
    {
        get;
    }

    public Array Cells
    {
        get;
    }

    public double Default
    {
        get;
    }

    public int TilesEast
    {
        get;
    }

    public int TilesSouth
    {
        get;
    }

    /// <summary>By tile: goes up when a cell in it is another one than before.</summary>
    public IReadOnlyList<long> Tiles => _tiles;

    /// <summary>Goes up when any cell is another one than before.</summary>
    public long Version
    {
        get;
        private set;
    }

    public double this[int cell] => Cells switch
    {
        float[] numbers => numbers[cell],
        int[] whole => whole[cell],
        _ => ((byte[])Cells)[cell]
    };

    /// <summary>What the cell has that a place is in. Outside of the grid the default. In a flat grid it does not matter how high the place is.</summary>
    public double At(Vector3 place)
    {
        return CellAt(place) is var cell and >= 0 ? this[cell] : Default;
    }

    /// <summary>The cell that a place is in, or -1. A flat grid stands for all heights.</summary>
    public int CellAt(Vector3 place)
    {
        return Info.CellAt(Info.Up == 1 ? place with { Y = Info.At.Y + Info.CellSize / 2 } : place);
    }

    /// <summary>The tile that a cell is in: first along x, then along z.</summary>
    public int TileOf(int cell)
    {
        var (east, _, south) = Info.CoordinatesOf(cell);
        return east / TileSide + TilesEast * (south / TileSide);
    }

    /// <summary>The columns of cells in a tile: from which one, and how many. Those on the last sides can be smaller.</summary>
    public (int East, int South, int Width, int Depth) RangeOf(int tile)
    {
        var (east, south) = (tile % TilesEast * TileSide, tile / TilesEast * TileSide);
        return (east, south, Math.Min(TileSide, Info.East - east), Math.Min(TileSide, Info.South - south));
    }

    /// <summary>Says that cells in a tile are others than before. Only for whoever changes them.</summary>
    public void Changed(int tile)
    {
        _tiles[tile]++;
        Version++;
    }
}
