//
// Cells.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;
using Fluint.Layer.Values;

namespace Fluint.Scripts.Boxes;

/// <summary>Boxes that look at cells of the grid. Reading and setting the variables of a cell is a part of the language.</summary>
public sealed class Cells : IScriptBoxes
{
    private const string Which = "Whether those count that only share a corner or an edge, or just those at its sides.";
    private const string Within = "How many cells away they may be.";

    [ScriptBox("any-cell-beside", "Whether a cell beside this one has something.", Title = "Any cell beside it")]
    public static bool AnyBeside([Value("A variable that every cell has: something is any number but 0, or true.")] ScriptCells<double> has, ScriptCell cell,
        [Value(Within, Min = 1, Max = 16)] int within = 1, [Value(Which)] CellNeighbours which = CellNeighbours.All)
    {
        return has.Around(cell, CellsAround.Count, which, within) != 0;
    }

    [ScriptBox("count-cells-beside", "How many cells beside this one have something.", Output = "count", Title = "Count cells beside it")]
    public static int CountBeside([Value("A variable that every cell has: something is any number but 0, or true.")] ScriptCells<double> has, ScriptCell cell,
        [Value(Within, Min = 1, Max = 16)] int within = 1, [Value(Which)] CellNeighbours which = CellNeighbours.All)
    {
        return (int)has.Around(cell, CellsAround.Count, which, within);
    }

    [ScriptBox("cells-beside", "The sum, the average, the largest or the smallest number in the cells beside this one.")]
    public static double Beside([Value("A variable that every cell has.")] ScriptCells<double> of, ScriptCell cell, [Value("What to find out.")] CellsAround what = CellsAround.Sum,
        [Value(Within, Min = 1, Max = 16)] int within = 1, [Value(Which)] CellNeighbours which = CellNeighbours.All)
    {
        return of.Around(cell, what, which, within);
    }

    [ScriptBox("cell-beside-with", "The cell beside this one that has the most or the least of something, and how much. Of several the first one, from the north-west on.", Title = "Cell beside it with")]
    public static (ScriptCell Cell, double Number) BesideWith(IScript script, [Value("A variable that every cell has.")] ScriptCells<double> of, ScriptCell cell,
        [Value("The most of it, or the least.")] bool most = false, [Value(Which)] CellNeighbours which = CellNeighbours.All)
    {
        var (best, number) = (ScriptCell.None, 0.0);
        if (cell.IsNone)
        {
            return (best, number);
        }

        var grid = script.Grid;
        var floors = grid.Up > 1 ? 1 : 0;
        for (var up = -floors; up <= floors; up++)
        {
            for (var south = -1; south <= 1; south++)
            {
                for (var east = -1; east <= 1; east++)
                {
                    var steps = Math.Abs(up) + Math.Abs(south) + Math.Abs(east);
                    if (steps == 0 || (which == CellNeighbours.Sides && steps > 1) || new ScriptCell(grid.Neighbour(cell.Number, east, up, south)) is not { IsNone: false } next)
                    {
                        continue;
                    }

                    var has = of[next];
                    if (best.IsNone || (most ? has > number : has < number))
                    {
                        (best, number) = (next, has);
                    }
                }
            }
        }

        return (best, number);
    }

    [ScriptBox("cell-at", "The cell that a place is in, or none outside of the grid. In a grid of the level that is one cell high it does not matter how high the place is.", Output = "cell")]
    public static ScriptCell At(IScript script, Pose at)
    {
        var grid = script.Grid;
        return new ScriptCell(grid.CellAt(grid.Up == 1 && script.IsGridOfLevel ? at.Position with { Y = grid.At.Y + grid.CellSize / 2 } : at.Position));
    }

    [ScriptBox("cell-beside", "The cell some steps away, or none outside of the grid.", Output = "cell")]
    public static ScriptCell Next(IScript script, ScriptCell cell, [Value("Steps to the east. Less than 0 is to the west.")] int east = 0, [Value("Steps up.")] int up = 0, [Value("Steps to the south.")] int south = 0)
    {
        // Far enough for every grid, and a sum of them fits into a number.
        const int far = 1 << 28;
        return cell.IsNone ? cell : new ScriptCell(script.Grid.Neighbour(cell.Number, Math.Clamp(east, -far, far), Math.Clamp(up, -far, far), Math.Clamp(south, -far, far)));
    }

    [ScriptBox("is-a-cell", "Whether it is a cell. Outside of the grid there is none.")]
    public static bool Is(ScriptCell cell)
    {
        return !cell.IsNone;
    }

    [ScriptBox("numbers-of-cell", "Which cell it is, counted from the west, from below and from the north. The first is 0.")]
    public static (int East, int Up, int South) NumbersOf(IScript script, ScriptCell cell)
    {
        return cell.IsNone ? (-1, -1, -1) : script.Grid.CoordinatesOf(cell.Number);
    }

    [ScriptBox("is-in-pattern", "Whether a cell belongs to a small drawing: every letter but a dot or a space is a cell.")]
    public static bool IsInPattern(IScript script, ScriptCell cell, [Value("The drawing seen from above, north on top. A / starts a new row: \".#./..#/###\" is a glider.")] string rows = "#",
        [Value("The cell where it starts, counted from the west.")] int east = 0, [Value("Counted from below.")] int up = 0, [Value("Counted from the north.")] int south = 0)
    {
        if (cell.IsNone)
        {
            return false;
        }

        var (x, y, z) = script.Grid.CoordinatesOf(cell.Number);
        if (y != up || x < east || z < south)
        {
            return false;
        }

        var row = rows.AsSpan();
        for (var skip = z - south; skip > 0; skip--)
        {
            var end = row.IndexOf('/');
            if (end < 0)
            {
                return false;
            }

            row = row[(end + 1)..];
        }

        var length = row.IndexOf('/');
        row = length < 0 ? row : row[..length];
        return x - east < row.Length && row[x - east] is not ('.' or ' ');
    }

    [ScriptBox("show-cell", "Fills a cell with a block, for as long as it is asked to every time.", Acts = true)]
    public static void Show(IScript script, ScriptCell cell, [Value("What it is made of.")] string material = "", [Value("How large it is: 1 fills the cell.", Min = 0.01, Max = 100)] double size = 1,
        [Value("Another height, in metres. It stands on the floor of the cell then. 0 is as high as it is wide.", Min = 0, Unit = "m")] double high = 0, [Value("A class such as \"light\".")] string @class = "")
    {
        if (cell.IsNone)
        {
            return;
        }

        var side = (float)(script.Grid.CellSize * size);
        var place = high > 0 ? script.Grid.StandingIn(cell.Number, (float)high) : script.Grid.PoseOf(cell.Number).Position;
        script.Change.Show(new ScriptShape(Pose.At(place), new Vector3(side, high > 0 ? (float)high : side, side), material, @class));
    }
}
