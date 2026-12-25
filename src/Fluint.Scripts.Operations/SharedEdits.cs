//
// SharedEdits.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Operations;

/// <summary>What the operations for values of the level share.</summary>
internal static class SharedEdits
{
    // More than this no script may have either, unless the settings of scripts say so.
    private const long MostCells = 16_777_216;

    public static string NameOf(string name, string what)
    {
        name = name.Trim();
        return name.Length is > 0 and <= 64 && !name.Any(letter => char.IsControl(letter) || letter is ':' or '/' or '"')
            ? name : throw new LevelEditException("invalid_name", $"\"{name}\" cannot be the name of a {what}.", "It has 1 to 64 letters, and none of : / and \".");
    }

    public static (Entity Entity, SharedValue Value) Value(LevelDocument document, string name)
    {
        return document.Values.All.TryGetValue(name, out var found) ? found
            : throw new LevelEditException("no_value", $"The level has no value \"{name}\".", $"{Names(document.Values.All.Keys)} set_value makes one. script-values also lists those that scripts bring.");
    }

    public static (Entity Entity, SharedGrid Grid) Grid(LevelDocument document, string name)
    {
        return document.Values.Grids.TryGetValue(name, out var found) ? found : throw new LevelEditException("no_grid", $"The level has no grid \"{name}\".", $"{Names(document.Values.Grids.Keys)} set_grid makes one.");
    }

    public static string Names(IEnumerable<string> names)
    {
        var all = names.Order(StringComparer.Ordinal).ToList();
        return all.Count == 0 ? "It has none yet." : $"It has {string.Join(", ", all)}.";
    }

    public static void Check(SharedGrid grid)
    {
        if (grid is not { East: > 0, Up: > 0, South: > 0, Cell: >= 0.001f and <= 1000 } || !float.IsFinite(grid.At.X + grid.At.Y + grid.At.Z))
        {
            throw new LevelEditException("invalid_grid", "A grid needs at least one cell in every direction, and cells of 0.001 to 1000 m.", "For example \"size\": [128, 1, 128], \"cell\": 1.");
        }

        if (grid.Info.CellCount > MostCells)
        {
            throw new LevelEditException("invalid_grid", $"That are {grid.Info.CellCount} cells. At most {MostCells} are allowed.", "Take larger cells or a smaller part of the level.");
        }
    }

    /// <summary>The surface that is meant, with its value and its cells as they are now.</summary>
    public static (Entity Entity, SharedValue Value, HeightField Heights) Surface(IEditContext context, string reference)
    {
        var (document, entity) = (context.Document, context.Find(reference));
        if (!document.Registry.TryGet<HeightSurface>(entity, out var surface))
        {
            throw new LevelEditException("no_surface", $"{document.NameOf(entity)} is no surface.", "create_surface makes one.");
        }

        var (_, value) = Value(document, surface.Value);
        return (entity, value, document.Values.SurfaceOf(entity) ?? throw new LevelEditException("no_surface", $"\"{surface.Value}\" is not in the cells of a flat grid.", "set_value and set_grid can change that."));
    }

    /// <summary>Writes numbers into a tile, or takes the tile out of the level when it says nothing.</summary>
    /// <param name="context">The edit.</param>
    /// <param name="value">The name of the value.</param>
    /// <param name="tile">The tile.</param>
    /// <param name="isByHand">See <see cref="SharedCells" />.</param>
    /// <param name="numbers">The cells of the tile.</param>
    /// <param name="nothing">What a cell has that is not worth writing down.</param>
    public static void Write(IEditContext context, string value, int tile, bool isByHand, ReadOnlySpan<float> numbers, float nothing)
    {
        var entry = context.Document.Values.EntryOf(value, tile, isByHand);
        if (numbers.IndexOfAnyExcept(nothing) >= 0)
        {
            context.Set(entry ?? context.CreateSetting(), new SharedCells(value, tile, isByHand, SharedCells.Pack(numbers)));
        }
        else if (entry is { } old)
        {
            context.Delete(old);
        }
    }

    /// <summary>Puts everything that was kept and changed by hand into another grid, by where it is.</summary>
    public static void Move(IEditContext context, SharedValue value, CellGridInfo from, SharedGrid to)
    {
        var values = context.Document.Values;
        var start = (float)LevelValues.NumberOf(value.Default);
        var target = to.Info;
        var shape = new LevelField(value.Name, target, new byte[target.CellCount]);
        var old = new LevelField(value.Name, from, new byte[from.CellCount]);
        foreach (var isByHand in new[] { false, true })
        {
            var nothing = isByHand ? 0 : start;
            var before = new float[from.CellCount];
            Array.Fill(before, nothing);
            var known = values.TilesWith(value.Name, isByHand);
            if (known.Count == 0)
            {
                continue;
            }

            foreach (var tile in known)
            {
                var numbers = isByHand ? values.ByHand(value.Name, tile) : values.Kept(value.Name, tile);
                Each(old, tile, (cell, i) => before[cell] = numbers?[i] ?? nothing);
            }

            var written = new List<(int Tile, float[] Numbers)>();
            for (var tile = 0; tile < shape.Tiles.Count; tile++)
            {
                var (_, _, width, depth) = shape.RangeOf(tile);
                var numbers = new float[width * depth * target.Up];
                Each(shape, tile, (cell, i) => numbers[i] = old.CellAt(target.PoseOf(cell).Position) is var there and >= 0 ? before[there] : nothing);
                written.Add((tile, numbers));
            }

            foreach (var tile in known.Where(tile => tile >= shape.Tiles.Count))
            {
                context.Delete(values.EntryOf(value.Name, tile, isByHand)!.Value);
            }

            written.ForEach(one => Write(context, value.Name, one.Tile, isByHand, one.Numbers, nothing));
        }
    }

    /// <summary>Goes through the cells of a tile in the order in which <see cref="SharedCells" /> has them.</summary>
    public static void Each(LevelField cells, int tile, Action<int, int> work)
    {
        var (east, south, width, depth) = cells.RangeOf(tile);
        var i = 0;
        for (var up = 0; up < cells.Info.Up; up++)
        {
            for (var z = south; z < south + depth; z++)
            {
                for (var x = east; x < east + width; x++)
                {
                    work(cells.Info.IdOf(x, up, z), i++);
                }
            }
        }
    }

    /// <summary>How far a point is from a line through some points, seen from above.</summary>
    public static float Distance(Vector2 point, IReadOnlyList<Vector3> line)
    {
        var least = float.MaxValue;
        for (var i = 0; i < line.Count; i++)
        {
            var from = new Vector2(line[Math.Max(0, i - 1)].X, line[Math.Max(0, i - 1)].Z);
            var along = new Vector2(line[i].X, line[i].Z) - from;
            var length = along.X * along.X + along.Y * along.Y;
            var way = point - from;
            var part = length > 0 ? Math.Clamp((way.X * along.X + way.Y * along.Y) / length, 0, 1) : 0;
            var (x, z) = (way.X - along.X * part, way.Y - along.Y * part);
            least = Math.Min(least, x * x + z * z);
        }

        return MathF.Sqrt(least);
    }
}
