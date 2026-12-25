//
// GridPictures.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Layer.Playing;

namespace Fluint.Scripts.Playing;

/// <summary>Makes a layer of a grid small enough to look at.</summary>
internal static class GridPictures
{
    // How many cells are looked at for one point, at most. With all of them, a picture of a million cells would take longer than a tick.
    private const int CellsPerPoint = 16;

    public static FlowPicture Of(ICellGrid grid, int layer, int most, long ticks)
    {
        var info = grid.Info;
        var (width, height) = (Math.Min(info.East, most), Math.Min(info.South, most));
        // Of a grid that is high, a part of the cells above each other.
        var (up, across) = (Math.Min(info.Up, 4), info.Up > 1 ? 2 : 4);
        across = Math.Min(across, (int)Math.Sqrt(CellsPerPoint));
        var values = new double[width * height];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var (from, to) = ((long)x * info.East / width, (long)(x + 1) * info.East / width);
                var (north, south) = ((long)y * info.South / height, (long)(y + 1) * info.South / height);
                var largest = double.NegativeInfinity;
                var (stepX, stepY) = (Math.Max((to - from) / across, 1), Math.Max((south - north) / across, 1));
                for (var level = 0; level < up; level++)
                {
                    var high = (int)((long)level * info.Up / up);
                    for (var z = north; z < south; z += stepY)
                    {
                        for (var e = from; e < to; e += stepX)
                        {
                            largest = Math.Max(largest, grid.Read(layer, info.IdOf((int)e, high, (int)z)));
                        }
                    }
                }

                values[y * width + x] = largest;
            }
        }

        return new FlowPicture(width, height, values, ticks);
    }
}
