//
// Cells.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Flows;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Values;

namespace Fluint.Flows.Boxes;

/// <summary>The setting of every box that works with one layer.</summary>
public class LayerOptions
{
    [Value("The layer of the grid.", ChoicesFrom = "layer")]
    public string Layer { get; init; } = "";
}

[FlowNode("cells", "Sends every cell of the grid.")]
[Reach(0)]
[In<Cell>("all", "Every cell.", Everything = true)]
[In<Number>("when", "When to send them. Without a wire on every beat.", When = true)]
[Out<Cell>("out", "The cells. Their value is 0.")]
public sealed class Cells : IFlowNode
{
    public void Run(IFlow flow)
    {
        flow.Output("out").SendAll(flow.Input("all"));
    }
}

[FlowNode("read-cells", "Reads a layer of the grid. Blocks and places read the cell they are in.")]
[Reach(0)]
[In<Thing>("in", "What to read for.")]
[Out<Thing>("out", "The same with the value of the cell. What is outside of the grid is left out.")]
[Out<Thing>("outside", "What is outside of the grid.")]
public sealed class ReadCells : FlowNode<LayerOptions>
{
    protected override void Run(IFlow flow, LayerOptions settings)
    {
        var layer = flow.Grid.LayerOf(settings.Layer);
        var things = flow.Input("in");
        var output = flow.Output("out");
        if (things.Kind == FlowKind.Cell)
        {
            flow.Grid.Read(layer, things, output.SendAll(things));
            return;
        }

        foreach (var thing in flow.Read<Thing>("in"))
        {
            if (thing.CellId is var cell and >= 0)
            {
                output.Send(thing, flow.Grid.Read(layer, cell));
            }
            else
            {
                flow.Send("outside", thing);
            }
        }
    }
}

[FlowNode("cells-around", "Looks at the cells around each cell.")]
[Reach(nameof(Options.Reach))]
[In<Cell>("in", "The cells in the middle.")]
[Out<Cell>("out", "The same cells with what was found around them, without themselves.")]
public sealed class CellsAround : FlowNode<CellsAround.Options>
{
    protected override void Run(IFlow flow, Options settings)
    {
        var cells = flow.Input("in");
        flow.Grid.Around(flow.Grid.LayerOf(settings.Layer), cells, settings.What, settings.Which, settings.Reach, flow.Output("out").SendAll(cells));
    }

    public sealed class Options : LayerOptions
    {
        [Value("What to find out: how many are not 0, or something about their values.")]
        public FlowAround What { get; init; } = FlowAround.Count;

        [Value("Which cells: \"all\", also over corners, or \"sides\".")]
        public FlowNeighbours Which { get; init; } = FlowNeighbours.All;

        [Value("How many steps away.", Min = 1, Max = 16)]
        public int Reach { get; init; } = 1;
    }
}

[FlowNode("write-cells", "Writes into a layer of the grid. Blocks and places write into the cell they are in.")]
[Reach(0)]
[ChangesLevel]
[In<Thing>("in", "Where to write.")]
public sealed class WriteCells : FlowNode<WriteCells.Options>
{
    protected override void Run(IFlow flow, Options settings)
    {
        var things = flow.Input("in");
        var cells = flow.Change.Cells(settings.Layer);
        if (things.Kind == FlowKind.Cell)
        {
            var values = cells.SendAll(things);
            if (!settings.Own)
            {
                values.Fill(settings.Value);
            }

            return;
        }

        foreach (var thing in flow.Read<Thing>("in"))
        {
            cells.Send(thing.CellId, settings.Own ? thing.Value : settings.Value);
        }
    }

    public sealed class Options : LayerOptions
    {
        [Value("What to write.")]
        public double Value { get; init; } = 1;

        [Value("Write the value of each thing instead.")]
        public bool Own { get; init; }
    }
}

[FlowNode("pattern", "Sends the cells of a small drawing: every letter but a dot or a space is a cell.")]
[RunsOnce]
[In<Number>("when", "When to send them. Without a wire once at the start.", When = true)]
[Out<Cell>("out", "The cells. A digit is their value, every other letter 1.")]
public sealed class Pattern : FlowNode<Pattern.Options>
{
    protected override void Run(IFlow flow, Options settings)
    {
        var grid = flow.Grid.Info;
        var rows = settings.Rows.Split('/', '\n');
        for (var row = 0; row < rows.Length; row++)
        {
            for (var column = 0; column < rows[row].Length; column++)
            {
                var letter = rows[row][column];
                var (east, south) = (settings.East + column, settings.South + row);
                if (letter is not ('.' or ' ') && east < grid.East && south < grid.South && settings.Up < grid.Up)
                {
                    flow.Output("out").Send(grid.IdOf(east, settings.Up, south), char.IsAsciiDigit(letter) ? letter - '0' : 1);
                }
            }
        }
    }

    public sealed class Options
    {
        [Value("The drawing seen from above, north on top. A / starts a new row: \".#./..#/###\" is a glider.", Longest = 1_000_000)]
        public string Rows { get; init; } = "#";

        [Value("The cell where it starts, counted from the west.", Min = 0)]
        public int East { get; init; }

        [Value("Counted from the bottom.", Min = 0)]
        public int Up { get; init; }

        [Value("Counted from the north.", Min = 0)]
        public int South { get; init; }
    }
}

[FlowNode("cells-to-blocks", "Shows cells as blocks. Neighbouring cells with the same value become one large block, so that few are needed.")]
[ChangesLevel]
[In<Cell>("in", "The cells to show: those with a value other than 0. Blocks for cells that no longer come disappear.")]
[In<Number>("when", "Shows now, even if no cell has arrived.", When = true)]
public sealed class CellsToBlocks : FlowNode<CellsToBlocks.Options>
{
    protected override void Run(IFlow flow, Options settings)
    {
        var grid = flow.Grid.Info;
        var values = new Dictionary<int, double>();
        foreach (var cell in flow.Read<Cell>("in"))
        {
            if (cell.Value != 0)
            {
                values[cell.Id] = cell.Value;
            }
        }

        var shapes = new List<FlowShape>();
        foreach (var first in values.Keys.Order().ToList())
        {
            if (!values.TryGetValue(first, out var value))
            {
                continue; // It is part of a block already.
            }

            // As far east as it goes, then this whole row as far south, then the whole floor as far up.
            var (x, y, z) = grid.CoordinatesOf(first);
            var (east, south, up) = (1, 1, 1);
            while (x + east < grid.East && Has(east, 0, 0, 1, 1, 1))
            {
                east++;
            }

            while (z + south < grid.South && Has(0, 0, south, east, 1, 1))
            {
                south++;
            }

            while (y + up < grid.Up && Has(0, up, 0, east, 1, south))
            {
                up++;
            }

            for (var cell = 0; cell < east * south * up; cell++)
            {
                values.Remove(grid.IdOf(x + cell % east, y + cell / (east * south), z + cell / east % south));
            }

            var height = settings.Height > 0 && grid.Up == 1 ? settings.Height : up * grid.CellSize;
            var size = new Vector3(east * grid.CellSize, (float)height, south * grid.CellSize);
            var corner = grid.At + new Vector3(x, y, z) * grid.CellSize;
            shapes.Add(new FlowShape(new FlowPose(corner + size * 0.5f, 0), size, settings.Material.Replace("{value}", FormattableString.Invariant($"{value}")), settings.Class));

            bool Has(int fromEast, int fromUp, int fromSouth, int sizeEast, int sizeUp, int sizeSouth)
            {
                for (var i = 0; i < sizeEast * sizeUp * sizeSouth; i++)
                {
                    var cell = grid.IdOf(x + fromEast + i % sizeEast, y + fromUp + i / (sizeEast * sizeSouth), z + fromSouth + i / sizeEast % sizeSouth);
                    if (!values.TryGetValue(cell, out var other) || other != value)
                    {
                        return false;
                    }
                }

                return true;
            }
        }

        flow.Change.Show(shapes);
    }

    public sealed class Options
    {
        [Value("The material. {value} in it stands for the value of the cells.")]
        public string Material { get; init; } = "";

        [Value("A class for the blocks, or empty.")]
        public string Class { get; init; } = "";

        [Value("The height of the blocks in metres, for a grid that is one cell high. 0 is the size of a cell.", Min = 0)]
        public double Height { get; init; }
    }
}

[FlowNode("blocks-to-cells", "Finds the cells that blocks fill. A cell counts when its middle is in the box around the block.")]
[Reach(0)]
[In<Block>("in", "The blocks.")]
[Out<Cell>("out", "Their cells, each with the value of its block, or 1 if that is 0. Two blocks can send the same cell.")]
public sealed class BlocksToCells : IFlowNode
{
    public void Run(IFlow flow)
    {
        var grid = flow.Grid.Info;
        var output = flow.Output("out");
        foreach (var block in flow.Read<Block>("in"))
        {
            var bounds = block.Bounds;
            var (fromX, toX) = Range(bounds.Min.X - grid.At.X, bounds.Max.X - grid.At.X, grid.CellSize, grid.East);
            var (fromY, toY) = Range(bounds.Min.Y - grid.At.Y, bounds.Max.Y - grid.At.Y, grid.CellSize, grid.Up);
            var (fromZ, toZ) = Range(bounds.Min.Z - grid.At.Z, bounds.Max.Z - grid.At.Z, grid.CellSize, grid.South);
            for (var y = fromY; y < toY; y++)
            {
                for (var z = fromZ; z < toZ; z++)
                {
                    for (var x = fromX; x < toX; x++)
                    {
                        output.Send(grid.IdOf(x, y, z), block.Value == 0 ? 1 : block.Value);
                    }
                }
            }
        }
    }

    private static (int From, int To) Range(double from, double to, double cell, int count)
    {
        return ((int)Math.Clamp(Math.Ceiling(from / cell - 0.5), 0, count), (int)Math.Clamp(Math.Ceiling(to / cell - 0.5), 0, count));
    }
}

[FlowNode("cell-at", "Finds the cell that a block or a place is in.")]
[Reach(0)]
[In<Place>("in", "Blocks or places.")]
[Out<Cell>("out", "The cells, with the same values. What is outside of the grid is left out.")]
public sealed class CellAt : IFlowNode
{
    public void Run(IFlow flow)
    {
        foreach (var place in flow.Read<Place>("in"))
        {
            if (flow.Grid.Info.CellAt(place.Pose.Position) is var cell and >= 0)
            {
                flow.Output("out").Send(cell, place.Value);
            }
        }
    }
}
