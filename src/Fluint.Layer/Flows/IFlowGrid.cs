//
// IFlowGrid.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Linq;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Flows;

/// <summary>What a layer of the grid holds for each cell.</summary>
public enum FlowLayerType
{
    /// <summary>A whole number from 0 to 255. One byte.</summary>
    Small,

    /// <summary>A whole number up to about two thousand million. Four bytes.</summary>
    Whole,

    /// <summary>Any number, with about seven digits. Four bytes.</summary>
    Number
}

/// <summary>A named layer of the grid, such as <c>heat</c>.</summary>
public sealed record FlowLayerInfo(string Name, FlowLayerType Type);

/// <summary>The grid of a script: its size, where it is in the level, and its layers.</summary>
/// <remarks>
///     This also says what the number of a cell means: first along x (east), then along z (south), then up. A grid that is
///     one cell thin in some direction is flat, and cells have no neighbours in that direction.
/// </remarks>
/// <param name="East">The number of cells along x.</param>
/// <param name="Up">The number of cells along y.</param>
/// <param name="South">The number of cells along z.</param>
/// <param name="At">The corner with the smallest coordinates, in metres.</param>
/// <param name="CellSize">The length of a side of a cell, in metres.</param>
/// <param name="Wraps">Whether what leaves on one side comes back on the other. Otherwise there is nothing outside.</param>
/// <param name="Layers">The layers. All are 0 at the start.</param>
public sealed record FlowGridInfo(int East, int Up, int South, Vector3 At, float CellSize, bool Wraps, ImmutableArray<FlowLayerInfo> Layers)
{
    public long CellCount => (long)East * Up * South;

    public int IdOf(int east, int up, int south)
    {
        return east + East * (south + South * up);
    }

    public (int East, int Up, int South) CoordinatesOf(int cell)
    {
        return (cell % East, cell / (East * South), cell / East % South);
    }

    /// <summary>The cell a place is in, or -1 outside.</summary>
    public int CellAt(Vector3 position)
    {
        var x = Math.Floor(((double)position.X - At.X) / CellSize);
        var y = Math.Floor(((double)position.Y - At.Y) / CellSize);
        var z = Math.Floor(((double)position.Z - At.Z) / CellSize);
        return x >= 0 && y >= 0 && z >= 0 && x < East && y < Up && z < South ? IdOf((int)x, (int)y, (int)z) : -1;
    }

    /// <summary>The middle of a cell.</summary>
    public FlowPose PoseOf(int cell)
    {
        var (x, y, z) = CoordinatesOf(cell);
        return new FlowPose(new Vector3((float)(At.X + (x + 0.5) * CellSize), (float)(At.Y + (y + 0.5) * CellSize), (float)(At.Z + (z + 0.5) * CellSize)), 0);
    }

    /// <summary>The middle of something this high that stands on the floor of a cell.</summary>
    public Vector3 StandingIn(int cell, float height)
    {
        var middle = PoseOf(cell).Position;
        return height == CellSize ? middle : middle with { Y = (float)(At.Y + (double)CoordinatesOf(cell).Up * CellSize + height / 2.0) };
    }

    /// <summary>The cell this many steps away, or -1 when there is none.</summary>
    public int Neighbour(int cell, int east, int up, int south)
    {
        var (x, y, z) = CoordinatesOf(cell);
        return Step(ref x, east, East) && Step(ref y, up, Up) && Step(ref z, south, South) ? IdOf(x, y, z) : -1;
    }

    private bool Step(ref int at, int by, int size)
    {
        at += by;
        if ((uint)at < (uint)size)
        {
            return true;
        }

        at = Wraps && size > 1 ? (at % size + size) % size : at;
        return Wraps && size > 1;
    }

    /// <summary>Puts cells with the same value that lie beside each other together into boxes, so that few are needed. The same cells always give the same boxes.</summary>
    /// <param name="values">The cells that are filled, each with what they are filled with. It is empty afterwards.</param>
    public List<FlowGridBox<T>> TakeBoxes<T>(Dictionary<int, T> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var boxes = new List<FlowGridBox<T>>();
        var same = EqualityComparer<T>.Default;
        foreach (var first in values.Keys.Order().ToList())
        {
            if (!values.TryGetValue(first, out var value))
            {
                continue; // It is part of a box already.
            }

            // As far east as it goes, then this whole row as far south, then the whole floor as far up.
            var (x, y, z) = CoordinatesOf(first);
            var (east, south, up) = (1, 1, 1);
            while (x + east < East && Has(east, 0, 0, 1, 1, 1))
            {
                east++;
            }

            while (z + south < South && Has(0, 0, south, east, 1, 1))
            {
                south++;
            }

            while (y + up < Up && Has(0, up, 0, east, 1, south))
            {
                up++;
            }

            for (var cell = 0; cell < east * south * up; cell++)
            {
                values.Remove(IdOf(x + cell % east, y + cell / (east * south), z + cell / east % south));
            }

            boxes.Add(new FlowGridBox<T>(At + new Vector3(x, y, z) * CellSize, east, up, south, value));

            bool Has(int fromEast, int fromUp, int fromSouth, int sizeEast, int sizeUp, int sizeSouth)
            {
                for (var i = 0; i < sizeEast * sizeUp * sizeSouth; i++)
                {
                    var cell = IdOf(x + fromEast + i % sizeEast, y + fromUp + i / (sizeEast * sizeSouth), z + fromSouth + i / sizeEast % sizeSouth);
                    if (!values.TryGetValue(cell, out var other) || !same.Equals(other, value))
                    {
                        return false;
                    }
                }

                return true;
            }
        }

        return boxes;
    }

    public bool Equals(FlowGridInfo? other)
    {
        return other is not null && (East, Up, South, CellSize, Wraps) == (other.East, other.Up, other.South, other.CellSize, other.Wraps)
                                 && At.X.Equals(other.At.X) && At.Y.Equals(other.At.Y) && At.Z.Equals(other.At.Z)
                                 && Layers.AsSpan().SequenceEqual(other.Layers.AsSpan());
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(East, Up, South, CellSize, Wraps, Layers.Length);
    }
}

/// <summary>Cells that are one box together.</summary>
/// <param name="Corner">Its lowest corner in the west and north.</param>
/// <param name="East">How many cells wide it is.</param>
/// <param name="Up">How many are above each other.</param>
/// <param name="South">How many cells deep it is.</param>
/// <param name="Value">What all of them are filled with.</param>
public readonly record struct FlowGridBox<T>(Vector3 Corner, int East, int Up, int South, T Value);

/// <summary>What to find out about the cells around a cell.</summary>
public enum FlowAround
{
    /// <summary>How many of them are not 0.</summary>
    Count,
    Sum,
    Average,
    Largest,
    Smallest
}

/// <summary>Which cells are around a cell.</summary>
public enum FlowNeighbours
{
    /// <summary>Also those that only share a corner or an edge: 8 in a flat grid, 26 in space.</summary>
    All,

    /// <summary>Those that can be reached by walking through sides: 4 in a flat grid, 6 in space.</summary>
    Sides
}

/// <summary>The grid as boxes see it. Always the state before the tick.</summary>
public interface IFlowGrid
{
    FlowGridInfo Info
    {
        get;
    }

    /// <summary>The number of a layer, for the other members.</summary>
    /// <exception cref="FlowException">There is no such layer.</exception>
    int LayerOf(string name);

    double Read(int layer, int cell);

    /// <summary>The values of many cells at once.</summary>
    void Read(int layer, in CellBatch cells, Span<double> values);

    /// <summary>What is around each of these cells, without the cell itself. Fastest for a batch that is a range.</summary>
    /// <param name="layer">Which layer.</param>
    /// <param name="cells">The cells in the middle.</param>
    /// <param name="what">What to find out. A cell without neighbours gets 0.</param>
    /// <param name="which">Which ones count.</param>
    /// <param name="reach">How many steps away they may be: 1 for those that touch it.</param>
    /// <param name="values">Gets the answer for each cell.</param>
    void Around(int layer, in CellBatch cells, FlowAround what, FlowNeighbours which, int reach, Span<double> values);
}

/// <summary>The grid as the engine uses it: it can also be written, between two ticks.</summary>
public interface IFlowGridStore : IFlowGrid
{
    /// <summary>
    ///     Writes cells. The order of the batches does not matter: when a cell is in several with different values, the seed
    ///     decides, so that the result is the same however the work was shared.
    /// </summary>
    /// <param name="layer">Which layer.</param>
    /// <param name="writes">Cells with their new values. A number that is no cell is left out: it was outside of the grid.</param>
    /// <param name="seed">Another one for every tick.</param>
    /// <param name="run">Runs work on several cores. See <see cref="IFlowScheduler.Run" />, without the number of cores.</param>
    void Write(int layer, IReadOnlyList<CellBatch> writes, ulong seed, Action<int, Action<int, int>> run);

    /// <summary>All cells of a layer as bytes, in the order of their numbers and the byte order of this computer.</summary>
    byte[] Save(int layer);

    /// <summary>The opposite of <see cref="Save" />.</summary>
    void Load(int layer, byte[] cells);

    /// <summary>
    ///     The cells of a layer in the order of their numbers, for code that was compiled for it: a <c>byte[]</c>, <c>int[]</c> or
    ///     <c>float[]</c>, by its type.
    /// </summary>
    Array CellsOf(int layer);

    /// <summary>Puts other cells into a layer, of the same type and number, and gives back the old ones. Between two ticks, like <see cref="Write" />.</summary>
    Array Exchange(int layer, Array cells);
}

/// <summary>Makes grids. Replace it for another way to keep cells, for example only those that are not 0.</summary>
[Initialization(InitializationMethod.Singleton)]
public interface IFlowGridFactory : IModule
{
    IFlowGridStore Create(FlowGridInfo info);
}
