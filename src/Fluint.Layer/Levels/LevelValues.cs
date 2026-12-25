//
// LevelValues.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Fluint.Layer.Ecs;
using Fluint.Layer.Machines;

namespace Fluint.Layer.Levels;

/// <summary>The values that belong to a level: what the level says about them, and what they are now.</summary>
/// <remarks>While the level plays, <see cref="LevelMotion.Fields" /> has what they are, and this passes it on. At rest it is put together from <see cref="SharedCells" />.</remarks>
public sealed class LevelValues
{
    private readonly Dictionary<string, Rest> _atRest = new(StringComparer.Ordinal);
    private readonly LevelDocument _document;
    private readonly Dictionary<LevelField, HeightField> _heights = new(ReferenceEqualityComparer.Instance);
    private long _revision = -1;

    internal LevelValues(LevelDocument document)
    {
        _document = document;
    }

    /// <summary>The grids that the level itself has, by name. When two users have made one with the same name, the older one counts.</summary>
    public IReadOnlyDictionary<string, (Entity Entity, SharedGrid Grid)> Grids
    {
        get
        {
            Update();
            return field;
        }
        private set;
    } = new Dictionary<string, (Entity, SharedGrid)>();

    /// <summary>The values that the level itself has, by name.</summary>
    public IReadOnlyDictionary<string, (Entity Entity, SharedValue Value)> All
    {
        get
        {
            Update();
            return field;
        }
        private set;
    } = new Dictionary<string, (Entity, SharedValue)>();

    /// <summary>What a value is in every cell now, or null when there is no such value or no cells have it. It stays the same object as long as the grid does.</summary>
    public LevelField? FieldOf(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (_document.Motion.Fields.TryGetValue(value, out var running))
        {
            return running;
        }

        Update();
        return _atRest.TryGetValue(value, out var rest) ? rest.Field : null;
    }

    /// <summary>What a value is that the level has one of, as JSON, or null when there is none.</summary>
    public string? ValueOf(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return _document.Motion.Values.TryGetValue(value, out var running) ? running
            : All.TryGetValue(value, out var known) && known.Value.Grid.Length == 0 ? known.Value.Default : null;
    }

    /// <summary>What a value is at a place, as a number: that of the cell the place is in, or the only one. Null when nobody has it there.</summary>
    public double? At(string value, Mathematics.Vector3 place)
    {
        if (FieldOf(value) is { } field)
        {
            return field.CellAt(place) is var cell and >= 0 ? field[cell] : null;
        }

        return ValueOf(value) is { } json ? NumberOf(json) : null;
    }

    /// <summary>The same as <see cref="At" />, but smooth between the middles of the cells, as a surface shows it. In a grid with several floors it is that of the cell.</summary>
    public double? SmoothAt(string value, Mathematics.Vector3 place)
    {
        if (FieldOf(value) is not { Info: { Up: 1 } info } field || field.CellAt(place) < 0)
        {
            return At(value, place);
        }

        var (x, z) = ((place.X - info.At.X) / info.CellSize - 0.5f, (place.Z - info.At.Z) / info.CellSize - 0.5f);
        var (east, south) = ((int)MathF.Floor(x), (int)MathF.Floor(z));
        var (right, down) = (x - east, z - south);
        return (Cell(0, 0) * (1 - right) + Cell(1, 0) * right) * (1 - down) + (Cell(0, 1) * (1 - right) + Cell(1, 1) * right) * down;

        double Cell(int beside, int below)
        {
            return field[Math.Clamp(east + beside, 0, info.East - 1) + info.East * Math.Clamp(south + below, 0, info.South - 1)];
        }
    }

    /// <summary>What something that is no surface knows of a value: only one that the level has one of. Null for everything else.</summary>
    public double? OnlyOneAt(string value, Mathematics.Vector3 place)
    {
        return FieldOf(value) == null ? At(value, place) : null;
    }

    /// <summary>The form of a surface as it is now, or null when its value is not there or not one of a flat grid.</summary>
    public HeightField? SurfaceOf(Entity surface)
    {
        if (!_document.Registry.TryGet<HeightSurface>(surface, out var made) || FieldOf(made.Value) is not { Info.Up: 1 } field)
        {
            return null;
        }

        if (!_heights.TryGetValue(field, out var height))
        {
            foreach (var old in _heights.Keys.Where(old => FieldOf(old.Name) != old).ToList())
            {
                _heights.Remove(old);
            }

            _heights.Add(field, height = new HeightField(field));
        }

        return height;
    }

    /// <summary>What was changed by hand in a tile of a value, or null for nothing.</summary>
    public float[]? ByHand(string value, int tile)
    {
        Update();
        return Unpacked(value, tile, true);
    }

    /// <summary>What was kept in a tile of a value, without what was changed by hand, or null when it is the default everywhere.</summary>
    public float[]? Kept(string value, int tile)
    {
        Update();
        return Unpacked(value, tile, false);
    }

    /// <summary>The entity with some cells of a value, or null when there is none.</summary>
    public Entity? EntryOf(string value, int tile, bool isByHand)
    {
        Update();
        return _atRest.TryGetValue(value, out var rest) && rest.Parts.TryGetValue((tile, isByHand), out var part) ? part.Entity : null;
    }

    /// <summary>The tiles of a value in which something was changed by hand, or was kept.</summary>
    public IReadOnlyList<int> TilesWith(string value, bool isByHand)
    {
        Update();
        return _atRest.TryGetValue(value, out var rest) ? [.. rest.Parts.Keys.Where(key => key.IsByHand == isByHand).Select(key => key.Tile).Order()] : [];
    }

    /// <summary>What the cells are at rest, also while the level plays.</summary>
    public LevelField? AtRest(string value)
    {
        Update();
        return _atRest.TryGetValue(value, out var rest) ? rest.Field : null;
    }

    /// <summary>A number or a truth in JSON as a number, or 0.</summary>
    public static double NumberOf(string? json)
    {
        if (string.IsNullOrEmpty(json))
        {
            return 0;
        }

        try
        {
            using var parsed = JsonDocument.Parse(json);
            return parsed.RootElement.ValueKind switch
            {
                JsonValueKind.Number => parsed.RootElement.GetDouble(),
                JsonValueKind.True => 1,
                _ => 0
            };
        }
        catch (JsonException)
        {
            return 0;
        }
    }

    private float[]? Unpacked(string value, int tile, bool isByHand)
    {
        if (!_atRest.TryGetValue(value, out var rest) || !rest.Parts.TryGetValue((tile, isByHand), out var part))
        {
            return null;
        }

        var (_, _, width, depth) = rest.Field.RangeOf(tile);
        var numbers = new float[width * depth * rest.Field.Info.Up];
        return part.Cells.TryUnpack(numbers) ? numbers : null;
    }

    private void Update()
    {
        if (_revision == _document.Revision)
        {
            return;
        }

        _revision = _document.Revision;
        var registry = _document.Registry;
        var grids = new Dictionary<string, (Entity, SharedGrid)>(StringComparer.Ordinal);
        foreach (var (entity, grid) in Sorted<SharedGrid>())
        {
            grids.TryAdd(grid.Name, (entity, grid));
        }

        var values = new Dictionary<string, (Entity, SharedValue)>(StringComparer.Ordinal);
        foreach (var (entity, value) in Sorted<SharedValue>())
        {
            values.TryAdd(value.Name, (entity, value));
        }

        (Grids, All) = (grids, values);
        var parts = values.Count == 0 ? [] : Sorted<SharedCells>().GroupBy(part => part.Component.Value, StringComparer.Ordinal).ToDictionary(group => group.Key, StringComparer.Ordinal);
        foreach (var gone in _atRest.Keys.Where(name => !values.TryGetValue(name, out var value) || !grids.ContainsKey(value.Item2.Grid)).ToList())
        {
            _atRest.Remove(gone);
        }

        foreach (var (name, (_, value)) in values)
        {
            if (!grids.TryGetValue(value.Grid, out var at))
            {
                continue;
            }

            var start = NumberOf(value.Default);
            if (!_atRest.TryGetValue(name, out var rest) || rest.Grid != at.Item2 || rest.Type != value.Type || rest.Field.Default != start)
            {
                if (at.Item2 is not { East: > 0, Up: > 0, South: > 0, Cell: > 0 } || at.Item2.Info.CellCount > Array.MaxLength)
                {
                    _atRest.Remove(name);
                    continue;
                }

                _atRest[name] = rest = new Rest(at.Item2, value.Type, new LevelField(name, at.Item2.Info, CellsFor(value.Type, (int)at.Item2.Info.CellCount, start), start), []);
            }

            var now = new Dictionary<(int, bool), (Entity Entity, SharedCells Cells)>();
            foreach (var (entity, part) in parts.TryGetValue(name, out var own) ? own : Enumerable.Empty<(Entity, SharedCells)>())
            {
                if (part.Tile >= 0 && part.Tile < rest.Field.Tiles.Count)
                {
                    now.TryAdd((part.Tile, part.IsByHand), (entity, part));
                }
            }

            var changed = rest.Parts.Keys.Concat(now.Keys).Where(key => !(rest.Parts.TryGetValue(key, out var before) && now.TryGetValue(key, out var after) && before.Cells == after.Cells))
                .Select(key => key.Item1).Distinct().ToList();
            rest.Parts = now;
            foreach (var tile in changed)
            {
                Fill(rest, name, tile, start);
            }
        }

        List<(Entity Entity, T Component)> Sorted<T>() where T : struct
        {
            var found = new List<(Entity Entity, T Component)>();
            foreach (var row in registry.View<T>())
            {
                found.Add((row.Entity, row.Item1));
            }

            found.Sort((a, b) => registry.GetStableId(a.Entity).CompareTo(registry.GetStableId(b.Entity)));
            return found;
        }
    }

    /// <summary>An array for the cells of a type, all with the same number.</summary>
    public static Array CellsFor(string type, int count, double start)
    {
        switch (type)
        {
            case "truth":
                var small = new byte[count];
                Array.Fill(small, (byte)(start != 0 ? 1 : 0));
                return small;
            case "whole":
                var whole = new int[count];
                Array.Fill(whole, (int)start);
                return whole;
            default:
                var numbers = new float[count];
                Array.Fill(numbers, (float)start);
                return numbers;
        }
    }

    private void Fill(Rest rest, string name, int tile, double start)
    {
        var (kept, hand) = (Unpacked(name, tile, false), Unpacked(name, tile, true));
        var (field, info) = (rest.Field, rest.Field.Info);
        var (east, south, width, depth) = field.RangeOf(tile);
        var i = 0;
        for (var up = 0; up < info.Up; up++)
        {
            for (var z = south; z < south + depth; z++)
            {
                for (var x = east; x < east + width; x++, i++)
                {
                    var number = (kept?[i] ?? (float)start) + (hand?[i] ?? 0);
                    var cell = info.IdOf(x, up, z);
                    switch (field.Cells)
                    {
                        case float[] numbers:
                            numbers[cell] = number;
                            break;
                        case int[] whole:
                            whole[cell] = (int)number;
                            break;
                        case byte[] small:
                            small[cell] = (byte)(number != 0 ? 1 : 0);
                            break;
                    }
                }
            }
        }

        field.Changed(tile);
    }

    private sealed class Rest(SharedGrid grid, string type, LevelField cells, Dictionary<(int Tile, bool IsByHand), (Entity Entity, SharedCells Cells)> parts)
    {
        public SharedGrid Grid => grid;

        public string Type => type;

        public LevelField Field => cells;

        public Dictionary<(int Tile, bool IsByHand), (Entity Entity, SharedCells Cells)> Parts
        {
            get;
            set;
        } = parts;
    }
}
