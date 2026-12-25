//
// ShapeSurface.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.ComponentModel;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;

namespace Fluint.Scripts.Operations;

public sealed record CreateSurfaceRequest
{
    [Description("The value that says how high it is, in metres above its grid. It is a number in the cells of a flat grid, see set_grid and set_value.")]
    public required string Value
    {
        get;
        init;
    }

    [Description("The new object's name, unique in the level. Chosen automatically when left out.")]
    public string? Name
    {
        get;
        init;
    }

    [Description("What it is made of. The script of a material can read other values of the level, for what is wet or burnt.")]
    public string Material
    {
        get;
        init;
    } = "";
}

/// <summary>Makes a smooth surface over a flat grid.</summary>
public sealed class CreateSurface : LevelOperation<CreateSurfaceRequest>
{
    public override string Name => "create_surface";

    public override string Description => "Makes a smooth surface, such as ground, snow or water, that is in every cell as high as a value of the level says. Things stand on it and collide with it, and it follows the value while scripts change that.";

    protected override void Execute(CreateSurfaceRequest request, IEditContext context)
    {
        var (_, value) = SharedEdits.Value(context.Document, request.Value);
        if (value.Type is not ("number" or "whole") || value.Grid.Length == 0 || SharedEdits.Grid(context.Document, value.Grid).Grid.Up != 1)
        {
            throw new LevelEditException("no_surface", $"\"{value.Name}\" cannot say how high a surface is.", "It has to be a number in the cells of a grid that is one cell high.");
        }

        context.Set(context.Create(request.Name, "surface"), new HeightSurface(value.Name, request.Material));
    }
}

/// <summary>How a surface is shaped by hand.</summary>
public enum Shaping
{
    [Description("Up, by the strength in metres in the middle.")]
    Raise,

    [Description("Down, by the strength in metres in the middle.")]
    Lower,

    [Description("Towards what is around every cell. The strength is 0 to 1.")]
    Smooth,

    [Description("Towards the height at the first point. The strength is 0 to 1.")]
    Flatten
}

public sealed record ShapeSurfaceRequest
{
    [Description("Name or id of the surface.")]
    public required string Surface
    {
        get;
        init;
    }

    [Description("raise, lower, smooth or flatten.")]
    public required Shaping How
    {
        get;
        init;
    }

    [Description("Where: one point, or several for a line. Only x and z count.")]
    public required IReadOnlyList<Vector3> Points
    {
        get;
        init;
    }

    [Description("How wide it is, in metres. It is strongest in the middle and nothing at the edge.")]
    public float Size
    {
        get;
        init;
    } = 4;

    [Description("For flatten: how high it should be, as a y in the level. As high as it is at the first point when left out.")]
    public float? Height
    {
        get;
        init;
    }

    [Description("How much: metres for raise and lower, 0 to 1 for smooth and flatten.")]
    public float Strength
    {
        get;
        init;
    } = 0.5f;
}

/// <summary>Changes a surface by hand. That is kept apart from what scripts make of it, see <see cref="SharedCells.IsByHand" />.</summary>
public sealed class ShapeSurface : LevelOperation<ShapeSurfaceRequest>
{
    public override string Name => "shape_surface";

    public override string Description => "Raises, lowers, smooths or flattens a surface by hand, also while the level plays. It lies on top of what scripts make of the surface, and clear_shaping takes it away again.";

    protected override void Execute(ShapeSurfaceRequest request, IEditContext context)
    {
        if (!float.IsFinite(request.Strength) || request.Strength < 0)
        {
            throw new LevelEditException("invalid_strength", "The strength is a number from 0 on.", "\"how\": \"lower\" goes down.");
        }

        var (_, value, heights) = SharedEdits.Surface(context, request.Surface);
        var level = heights.Field;
        var target = (request.Height ?? (request.Points.Count == 0 ? 0 : heights.Under(request.Points[0])?.Position.Y ?? request.Points[0].Y)) - level.Info.At.Y;
        var share = Math.Clamp(request.Strength, 0, 1);
        Brush.Over(context, value, level, request.Points, request.Size, (cell, by, hand) =>
        {
            var now = level[cell];
            var wanted = request.How switch
            {
                Shaping.Raise => now + request.Strength * by,
                Shaping.Lower => now - request.Strength * by,
                Shaping.Smooth => now + (Around(level, cell) - now) * share * by,
                _ => now + (target - now) * share * by
            };
            return hand + (float)(Math.Clamp(wanted, value.Min ?? double.MinValue, value.Max ?? double.MaxValue) - now);
        });
    }

    private static double Around(LevelField level, int cell)
    {
        var (east, _, south) = level.Info.CoordinatesOf(cell);
        var (sum, count) = (0.0, 0);
        for (var z = Math.Max(0, south - 1); z <= Math.Min(level.Info.South - 1, south + 1); z++)
        {
            for (var x = Math.Max(0, east - 1); x <= Math.Min(level.Info.East - 1, east + 1); x++, count++)
            {
                sum += level[level.Info.IdOf(x, 0, z)];
            }
        }

        return sum / count;
    }
}

public sealed record ClearShapingRequest
{
    [Description("Name or id of the surface.")]
    public required string Surface
    {
        get;
        init;
    }

    [Description("Only around these points or this line. Everywhere when left out.")]
    public IReadOnlyList<Vector3>? Points
    {
        get;
        init;
    }

    [Description("How wide, in metres.")]
    public float Size
    {
        get;
        init;
    } = 4;
}

public sealed class ClearShaping : LevelOperation<ClearShapingRequest>
{
    public override string Name => "clear_shaping";

    public override string Description => "Takes away what was changed on a surface by hand. What scripts have made of it stays.";

    protected override void Execute(ClearShapingRequest request, IEditContext context)
    {
        var (_, value, heights) = SharedEdits.Surface(context, request.Surface);
        if (request.Points is { } points)
        {
            Brush.Over(context, value, heights.Field, points, request.Size, (_, by, hand) => by > 0 ? 0 : hand);
            return;
        }

        foreach (var tile in context.Document.Values.TilesWith(value.Name, true))
        {
            context.Delete(context.Document.Values.EntryOf(value.Name, tile, true)!.Value);
        }
    }
}

/// <summary>Changes the layer of differences around a line.</summary>
internal static class Brush
{
    /// <param name="context">The edit.</param>
    /// <param name="value">The value that is changed.</param>
    /// <param name="cells">What it is now.</param>
    /// <param name="points">The line.</param>
    /// <param name="size">How wide it is.</param>
    /// <param name="change">Gives the difference that a cell has after: from the cell, how strong it is there from 0 to 1, and the difference before.</param>
    public static void Over(IEditContext context, SharedValue value, LevelField cells, IReadOnlyList<Vector3> points, float size, Func<int, float, float, float> change)
    {
        if (points.Count == 0)
        {
            throw new LevelEditException("missing_parameter", "It needs at least one point.", "For example \"points\": [[0, 0, 0]].");
        }

        if (!(size > 0) || !float.IsFinite(size))
        {
            throw new LevelEditException("invalid_size", "The size is more than 0 metres.");
        }

        var (info, radius) = (cells.Info, size / 2);
        var isAnywhere = false;
        var changes = new List<(int Tile, float[] Numbers)>();
        for (var tile = 0; tile < cells.Tiles.Count; tile++)
        {
            var (east, south, width, depth) = cells.RangeOf(tile);
            var middle = new Vector2(info.At.X + (east + width * 0.5f) * info.CellSize, info.At.Z + (south + depth * 0.5f) * info.CellSize);
            var reach = MathF.Sqrt(width * width + depth * depth) * 0.5f * info.CellSize;
            if (SharedEdits.Distance(middle, points) > reach + radius)
            {
                continue;
            }

            var hand = context.Document.Values.ByHand(value.Name, tile) ?? new float[width * depth * info.Up];
            var isChanged = false;
            SharedEdits.Each(cells, tile, (cell, i) =>
            {
                var at = info.PoseOf(cell).Position;
                var away = SharedEdits.Distance(new Vector2(at.X, at.Z), points) / radius;
                if (away >= 1)
                {
                    return;
                }

                // Smooth in the middle and at the edge.
                var by = 1 - away * away;
                var after = change(cell, by * by, hand[i]);
                (isChanged, isAnywhere) = (isChanged || after != hand[i], true);
                hand[i] = after;
            });
            if (isChanged)
            {
                changes.Add((tile, hand));
            }
        }

        if (!isAnywhere)
        {
            throw new LevelEditException("beside_surface", "There is no cell of the surface so close to these points.", $"It goes from {info.At.X:0.##}, {info.At.Z:0.##} to {info.At.X + info.East * info.CellSize:0.##}, {info.At.Z + info.South * info.CellSize:0.##}. Take a larger size when its cells are larger.");
        }

        changes.ForEach(one => SharedEdits.Write(context, value.Name, one.Tile, true, one.Numbers, 0));
    }
}
