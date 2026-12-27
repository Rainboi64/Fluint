//
// ShapeGround.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.ComponentModel;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Operations;

/// <summary>How ground is shaped by hand.</summary>
public enum Shaping
{
    [Description("Up, by the strength in metres in the middle.")]
    Raise,

    [Description("Down, by the strength in metres in the middle.")]
    Lower,

    [Description("Towards what is around every place. The strength is 0 to 1.")]
    Smooth,

    [Description("Towards the height at the first point. The strength is 0 to 1.")]
    Flatten
}

public sealed record ShapeGroundRequest
{
    [Description("Name or id of the ground.")]
    public required string Ground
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

public sealed class ShapeGround : LevelOperation<ShapeGroundRequest>
{
    // Nobody builds that far away, and numbers that grow without an end cannot be drawn.
    private const float Highest = 100_000;

    public override string Name => "shape_ground";

    public override string Description => "Raises, lowers, smooths or flattens ground around a point or along a line, the same way as the sculpting tool of the editor.";

    protected override void Execute(ShapeGroundRequest request, IEditContext context)
    {
        if (!float.IsFinite(request.Strength) || request.Strength < 0)
        {
            throw new LevelEditException("invalid_strength", "The strength is a number from 0 on.", "\"how\": \"lower\" goes down.");
        }

        if (!(request.Size > 0) || !float.IsFinite(request.Size))
        {
            throw new LevelEditException("invalid_size", "The size is more than 0 metres.");
        }

        if (request.Points.Count == 0)
        {
            throw new LevelEditException("missing_parameter", "It needs at least one point.", "For example \"points\": [[0, 0, 0]].");
        }

        var document = context.Document;
        var entity = context.Find(request.Ground);
        if (document.GroundOf(entity) is not { } field)
        {
            throw new LevelEditException("no_ground", $"{document.NameOf(entity)} is no ground.", "create_ground makes some.");
        }

        var changes = Shape(field, request);
        if (changes.Count > 0)
        {
            context.Set(entity, document.Registry.Get<Ground>(entity) with { Heights = field.Heights.With(changes) });
        }
    }

    private static List<(int Tile, float[] Heights)> Shape(HeightField field, ShapeGroundRequest request)
    {
        var (heights, points, radius) = (field.Heights, request.Points, request.Size / 2);
        var target = (request.Height ?? field.Under(points[0])?.Position.Y ?? points[0].Y) - field.At.Y;
        var share = Math.Clamp(request.Strength, 0, 1);
        var changes = new List<(int, float[])>();
        var isAnywhere = false;
        for (var tile = 0; tile < heights.Tiles.Count; tile++)
        {
            var (east, south, width, depth) = heights.RangeOf(tile);
            var middle = CenterOf(east + (width - 1) / 2f, south + (depth - 1) / 2f);
            if (Distance(middle, points) > MathF.Sqrt(width * width + depth * depth) / 2 * heights.CellSize + radius)
            {
                continue;
            }

            float[]? changed = null;
            for (var z = 0; z < depth; z++)
            {
                for (var x = 0; x < width; x++)
                {
                    var away = Distance(CenterOf(east + x, south + z), points) / radius;
                    if (away >= 1)
                    {
                        continue;
                    }

                    // Smooth in the middle and at the edge.
                    isAnywhere = true;
                    var by = (1 - away * away) * (1 - away * away);
                    var now = heights[east + x, south + z];
                    var after = Math.Clamp(request.How switch
                    {
                        Shaping.Raise => now + request.Strength * by,
                        Shaping.Lower => now - request.Strength * by,
                        Shaping.Smooth => now + (Around(heights, east + x, south + z) - now) * share * by,
                        _ => now + (target - now) * share * by
                    }, -Highest, Highest);
                    if (after != now)
                    {
                        changed ??= heights.Tiles[tile].Heights.ToArray();
                        changed[x + width * z] = after;
                    }
                }
            }

            if (changed != null)
            {
                changes.Add((tile, changed));
            }
        }

        var box = field.Bounds;
        return isAnywhere ? changes : throw new LevelEditException("beside_ground", "No part of the ground is so close to these points.",
            FormattableString.Invariant($"It goes from {box.Min.X:0.##}, {box.Min.Z:0.##} to {box.Max.X:0.##}, {box.Max.Z:0.##}. Take a larger size when its squares are larger."));

        Vector2 CenterOf(float x, float z)
        {
            return new Vector2(field.At.X + (x + 0.5f) * heights.CellSize, field.At.Z + (z + 0.5f) * heights.CellSize);
        }
    }

    private static float Around(GroundHeights heights, int east, int south)
    {
        var (sum, count) = (0.0, 0);
        for (var z = Math.Max(0, south - 1); z <= Math.Min(heights.South - 1, south + 1); z++)
        {
            for (var x = Math.Max(0, east - 1); x <= Math.Min(heights.East - 1, east + 1); x++, count++)
            {
                sum += heights[x, z];
            }
        }

        return (float)(sum / count);
    }

    /// <summary>How far a place is from a line, seen from above.</summary>
    private static float Distance(Vector2 place, IReadOnlyList<Vector3> line)
    {
        var from = new Vector2(line[0].X, line[0].Z);
        var least = (place - from).Length();
        for (var i = 1; i < line.Count; i++)
        {
            var to = new Vector2(line[i].X, line[i].Z);
            var along = to - from;
            var part = along.LengthSquared() > 0 ? Math.Clamp(Vector2.Dot(place - from, along) / along.LengthSquared(), 0, 1) : 0;
            least = Math.Min(least, (place - from - along * part).Length());
            from = to;
        }

        return least;
    }
}
