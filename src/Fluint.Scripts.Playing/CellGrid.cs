//
// CellGrid.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using Fluint.Layer.Playing;

namespace Fluint.Scripts.Playing;

/// <summary>Makes grids that keep every cell in one array for each layer.</summary>
public sealed class CellGridFactory : ICellGridFactory
{
    public ICellGridStore Create(CellGridInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        return new CellGrid(info);
    }
}

/// <summary>One array for each layer, in the order of the numbers of the cells.</summary>
/// <remarks>
///     The new state is not a second set of arrays but the list of writes, which is smaller when little changes. Nothing is
///     written while boxes read, so they see the old state.
/// </remarks>
internal sealed class CellGrid : ICellGridStore
{
    // Small enough that a core has the piece in its cache.
    private const int Region = 1 << 16;

    private byte[] _claimed = []; // Only made for who writes this way.
    private readonly ILayer[] _layers;
    private byte _stamp;

    public CellGrid(CellGridInfo info)
    {
        Info = info;
        var count = checked((int)info.CellCount);
        _layers = info.Layers.Select(ILayer (layer) => layer.Type switch
        {
            GridLayerType.Small => new Layer<byte>(count, value => (byte)Math.Clamp(Rounded(value), 0, 255)),
            GridLayerType.Whole => new Layer<int>(count, value => (int)Math.Clamp(Rounded(value), int.MinValue, int.MaxValue)),
            // Adding zero turns -0 into 0. They are equal but have other bits.
            _ => new Layer<float>(count, value => double.IsNaN(value) ? 0 : (float)value + 0f)
        }).ToArray();
    }

    public CellGridInfo Info
    {
        get;
    }

    public int LayerOf(string name)
    {
        for (var i = 0; i < Info.Layers.Length; i++)
        {
            if (Info.Layers[i].Name == name)
            {
                return i;
            }
        }

        throw new ScriptException("", $"The grid has no layer \"{name}\".", $"It has {string.Join(", ", Info.Layers.Select(layer => layer.Name))}.");
    }

    public double Read(int layer, int cell)
    {
        return _layers[layer].Read(cell);
    }

    public void Read(int layer, in FlowBatch cells, Span<double> values)
    {
        _layers[layer].Read(cells, values);
    }

    public void Around(int layer, in FlowBatch cells, CellsAround what, CellNeighbours which, int reach, Span<double> values)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(reach, 1);
        if (cells is { IsRange: true, Count: > 0 } && which == CellNeighbours.All && what is CellsAround.Count or CellsAround.Sum
            && _layers[layer] is Layer<byte> small)
        {
            Rows(small.Cells, cells.First, what == CellsAround.Count, reach, values[..cells.Count]);
            return;
        }

        for (var i = 0; i < cells.Count; i++)
        {
            values[i] = Around(_layers[layer], cells.IdOf(i), what, which, reach);
        }
    }

    public void Write(int layer, IReadOnlyList<FlowBatch> writes, ulong seed, Action<int, Action<int, int>> run)
    {
        ArgumentNullException.ThrowIfNull(writes);
        ArgumentNullException.ThrowIfNull(run);
        if (writes.Count == 0)
        {
            return;
        }

        if (_claimed.Length == 0)
        {
            _claimed = new byte[Info.CellCount];
        }

        if (++_stamp == 0)
        {
            Array.Clear(_claimed);
            _stamp = 1;
        }

        var spans = new Span[writes.Count];
        const int together = 64;
        run((writes.Count + together - 1) / together, (part, _) =>
        {
            for (var i = part * together; i < Math.Min(writes.Count, (part + 1) * together); i++)
            {
                spans[i] = Span.Of(writes[i]);
            }
        });

        // Every core gets pieces of the grid and not pieces of the list. So no two of them write the same cell, and none has
        // to wait for another.
        var regions = (_claimed.Length + Region - 1) / Region;
        var total = writes.Sum(batch => (long)batch.Count);
        var parts = total < Region / 8 ? 1 : Math.Min(regions, 256);
        run(parts, (part, _) =>
        {
            var from = (int)((long)regions * part / parts) * Region;
            var to = (int)Math.Min((long)regions * (part + 1) / parts * Region, _claimed.Length);
            for (var i = 0; i < writes.Count; i++)
            {
                if (spans[i].Least < to && spans[i].Most >= from)
                {
                    _layers[layer].Write(writes[i], spans[i], from, to, _claimed, _stamp, seed);
                }
            }
        });
    }

    public byte[] Save(int layer)
    {
        return _layers[layer].Bytes.ToArray();
    }

    public void Load(int layer, byte[] cells)
    {
        cells.CopyTo(_layers[layer].Bytes);
    }

    public Array CellsOf(int layer)
    {
        return _layers[layer].All;
    }

    public Array Exchange(int layer, Array cells)
    {
        ArgumentNullException.ThrowIfNull(cells);
        var old = _layers[layer].All;
        if (cells.GetType() != old.GetType() || cells.Length != old.Length)
        {
            throw new ArgumentException("The cells have another type or number.", nameof(cells));
        }

        _layers[layer].All = cells;
        return old;
    }

    private static double Rounded(double value)
    {
        return double.IsNaN(value) ? 0 : Math.Round(value, MidpointRounding.AwayFromZero);
    }

    private double Around(ILayer layer, int cell, CellsAround what, CellNeighbours which, int reach)
    {
        var (x, y, z) = Info.CoordinatesOf(cell);
        double sum = 0, largest = double.NegativeInfinity, smallest = double.PositiveInfinity;
        int count = 0, found = 0;
        var (reachX, reachY, reachZ) = (Info.East > 1 ? reach : 0, Info.Up > 1 ? reach : 0, Info.South > 1 ? reach : 0);
        for (var up = -reachY; up <= reachY; up++)
        {
            for (var south = -reachZ; south <= reachZ; south++)
            {
                for (var east = -reachX; east <= reachX; east++)
                {
                    var steps = Math.Abs(up) + Math.Abs(south) + Math.Abs(east);
                    if (steps == 0 || (which == CellNeighbours.Sides && steps > reach))
                    {
                        continue;
                    }

                    var other = Info.IdOf(x + east, y + up, z + south);
                    if ((uint)(x + east) >= (uint)Info.East || (uint)(y + up) >= (uint)Info.Up || (uint)(z + south) >= (uint)Info.South)
                    {
                        other = Info.Neighbour(cell, east, up, south);
                        if (other < 0)
                        {
                            continue;
                        }
                    }

                    var value = layer.Read(other);
                    found++;
                    count += value != 0 ? 1 : 0;
                    sum += value;
                    largest = Math.Max(largest, value);
                    smallest = Math.Min(smallest, value);
                }
            }
        }

        return found == 0 ? 0 : what switch
        {
            CellsAround.Count => count,
            CellsAround.Sum => sum,
            CellsAround.Average => sum / found,
            CellsAround.Largest => largest,
            _ => smallest
        };
    }

    /// <summary>
    ///     The same for a row of cells at once: first add up the columns, many at a time, then slide a window over them. This is
    ///     what makes it as fast as a loop that was written for one automaton.
    /// </summary>
    private void Rows(byte[] cells, int first, bool count, int reach, Span<double> values)
    {
        var (width, deep) = (Info.East, Info.East * Info.South);
        var side = width > 1 ? reach : 0;
        var rented = ArrayPool<int>.Shared.Rent(Math.Min(width, values.Length) + 2 * side);
        var done = 0;
        while (done < values.Length)
        {
            var (x, y, z) = Info.CoordinatesOf(first + done);
            var length = Math.Min(width - x, values.Length - done);

            // The first column belongs to the cell that is as far west of the first one as can be seen.
            var west = x - side;
            var east = x + length + side;
            var columns = rented.AsSpan(0, east - west);
            columns.Clear();
            for (var up = Info.Up > 1 ? -reach : 0; up <= (Info.Up > 1 ? reach : 0); up++)
            {
                for (var south = Info.South > 1 ? -reach : 0; south <= (Info.South > 1 ? reach : 0); south++)
                {
                    if (Info.Neighbour(y * deep + z * width, 0, up, south) is not (var row and >= 0))
                    {
                        continue;
                    }

                    var from = Math.Max(0, west);
                    AddRow(cells.AsSpan(row + from, Math.Min(width, east) - from), columns[(from - west)..], count);
                    if (!Info.Wraps)
                    {
                        continue;
                    }

                    for (var column = west; column < 0; column++)
                    {
                        columns[column - west] += Value(cells[row + Modulo(column, width)], count);
                    }

                    for (var column = width; column < east; column++)
                    {
                        columns[column - west] += Value(cells[row + Modulo(column, width)], count);
                    }
                }
            }

            var own = cells.AsSpan(y * deep + z * width + x, length);
            var target = values.Slice(done, length);
            var window = 0;
            for (var i = 0; i < 2 * side; i++)
            {
                window += columns[i];
            }

            for (var i = 0; i < length; i++)
            {
                window += columns[i + 2 * side];
                target[i] = window - (count ? own[i] != 0 ? 1 : 0 : own[i]);
                window -= columns[i];
            }

            done += length;
        }

        ArrayPool<int>.Shared.Return(rented);
    }

    private static int Modulo(int value, int size)
    {
        return (value % size + size) % size;
    }

    private static int Value(byte cell, bool count)
    {
        return count ? cell != 0 ? 1 : 0 : cell;
    }

    private static void AddRow(ReadOnlySpan<byte> row, Span<int> columns, bool count)
    {
        var i = 0;
        if (Vector.IsHardwareAccelerated)
        {
            var one = new Vector<byte>(1);
            for (; i <= row.Length - Vector<byte>.Count; i += Vector<byte>.Count)
            {
                var values = new Vector<byte>(row[i..]);
                values = count ? Vector.Min(values, one) : values;
                Vector.Widen(values, out var low, out var high);
                Vector.Widen(low, out var a, out var b);
                Vector.Widen(high, out var c, out var d);
                Add(columns[i..], a);
                Add(columns[(i + Vector<int>.Count)..], b);
                Add(columns[(i + 2 * Vector<int>.Count)..], c);
                Add(columns[(i + 3 * Vector<int>.Count)..], d);
            }
        }

        for (; i < row.Length; i++)
        {
            columns[i] += Value(row[i], count);
        }

        static void Add(Span<int> target, Vector<uint> more)
        {
            (new Vector<int>(target) + Vector.AsVectorInt32(more)).CopyTo(target);
        }
    }

    /// <summary>Which cells a list of writes touches, and whether their numbers go up, so that a piece can be found quickly.</summary>
    private readonly record struct Span(int Least, int Most, bool IsSorted)
    {
        public static Span Of(in FlowBatch batch)
        {
            if (batch.Count == 0)
            {
                return new Span(int.MaxValue, -1, true);
            }

            if (batch.IsRange)
            {
                return new Span(batch.First, batch.First + batch.Count - 1, true);
            }

            var ids = batch.Ids;
            int least = ids[0], most = ids[0], before = ids[0];
            var isSorted = true;
            foreach (var id in ids)
            {
                isSorted &= id >= before;
                least = Math.Min(least, id);
                most = Math.Max(most, id);
                before = id;
            }

            return new Span(least, most, isSorted);
        }
    }

    private interface ILayer
    {
        Span<byte> Bytes
        {
            get;
        }

        Array All
        {
            get;
            set;
        }

        double Read(int cell);

        void Read(in FlowBatch cells, Span<double> values);

        void Write(in FlowBatch writes, Span span, int from, int to, byte[] claimed, byte stamp, ulong seed);
    }

    private sealed class Layer<T>(int count, Func<double, T> into) : ILayer where T : unmanaged, INumber<T>
    {
        public T[] Cells
        {
            get;
            private set;
        } = new T[count];

        public Array All
        {
            get => Cells;
            set => Cells = (T[])value;
        }

        public Span<byte> Bytes => MemoryMarshal.AsBytes(Cells.AsSpan());

        public double Read(int cell)
        {
            return ToDouble(Cells[cell]);
        }

        public void Read(in FlowBatch cells, Span<double> values)
        {
            if (cells.IsRange)
            {
                var range = Cells.AsSpan(cells.First, cells.Count);
                for (var i = 0; i < range.Length; i++)
                {
                    values[i] = ToDouble(range[i]);
                }

                return;
            }

            var ids = cells.Ids;
            for (var i = 0; i < ids.Length; i++)
            {
                values[i] = ToDouble(Cells[ids[i]]);
            }
        }

        public void Write(in FlowBatch writes, Span span, int from, int to, byte[] claimed, byte stamp, ulong seed)
        {
            var (start, end) = (0, writes.Count);
            if (writes.IsRange)
            {
                start = Math.Max(0, from - writes.First);
                end = Math.Min(end, to - writes.First);
            }
            else if (span.IsSorted)
            {
                start = FirstAtLeast(writes.Ids, from);
                end = FirstAtLeast(writes.Ids, to);
            }

            var ids = writes.Ids;
            var values = writes.Values;
            var cells = Cells;

            // Most writes give many cells the same number, and turning that into the type of the layer costs more than writing.
            var last = 0.0;
            var value = into(0);
            for (var i = start; i < end; i++)
            {
                var cell = ids.IsEmpty ? writes.First + i : ids[i];
                if (cell < from || cell >= to)
                {
                    continue;
                }

                var wanted = values.IsEmpty ? 0 : values[i];
                if (wanted != last)
                {
                    (last, value) = (wanted, into(wanted));
                }

                if (claimed[cell] != stamp)
                {
                    claimed[cell] = stamp;
                    cells[cell] = value;
                }
                else if (cells[cell] != value && Weight(seed, cell, value) > Weight(seed, cell, cells[cell]))
                {
                    cells[cell] = value;
                }
            }
        }

        private static ulong Weight(ulong seed, int cell, T value)
        {
            return SeededDice.Mix(SeededDice.Mix(seed, (ulong)cell), BitConverter.DoubleToUInt64Bits(double.CreateTruncating(value)));
        }

        private static double ToDouble(T value)
        {
            return double.CreateTruncating(value);
        }

        private static int FirstAtLeast(ReadOnlySpan<int> ids, int least)
        {
            var (low, high) = (0, ids.Length);
            while (low < high)
            {
                var middle = (low + high) >>> 1;
                if (ids[middle] < least)
                {
                    low = middle + 1;
                }
                else
                {
                    high = middle;
                }
            }

            return low;
        }
    }
}
