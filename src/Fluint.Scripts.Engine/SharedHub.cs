//
// SharedHub.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Engine;

/// <summary>The values that belong to a level that plays. Scripts read them here, and here comes together what they want to change.</summary>
/// <remarks>
///     <b>A moment.</b> While scripts calculate, nothing in here changes. Each writes what it wants into a <see cref="SharedBuffer" /> of its own. When all are done, <see cref="Commit" /> goes
///     through them in the order of the scripts: first what they set, so that the last one counts, then what they add. It does that part by part, each with one core, so the result is the
///     same on any number of them.
/// </remarks>
internal sealed class SharedHub(LevelDocument document, ICellGridFactory grids, ICoreScheduler scheduler, RunLimits limits, int cores)
{
    private readonly Dictionary<string, (SharedGrid Grid, string Who)> _grids = new(StringComparer.Ordinal);
    private readonly List<SharedBuffer> _free = [];
    private readonly Dictionary<string, HubValue> _values = new(StringComparer.Ordinal);
    private Dictionary<string, (SharedGrid, SharedValue)> _inLevel = [];
    private bool _isRead;

    public IEnumerable<HubValue> Values => _values.Values;

    public IReadOnlyList<SharedGrid> Grids
    {
        get
        {
            ReadLevel();
            return [.. _grids.Values.Select(known => known.Grid).OrderBy(grid => grid.Name, StringComparer.Ordinal)];
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // What there is
    // ---------------------------------------------------------------------------------------------------------

    // The level goes first.
    private void ReadLevel()
    {
        if (_isRead)
        {
            return;
        }

        _isRead = true;
        foreach (var (name, (_, grid)) in document.Values.Grids)
        {
            _grids.Add(name, (grid, "the level"));
        }

        foreach (var (name, (_, value)) in document.Values.All)
        {
            if (ScriptTypes.Find(value.Type) is { } type && (value.Grid.Length == 0 || (_grids.ContainsKey(value.Grid) && type.FitsInCell)))
            {
                _values.Add(name, new HubValue(value, type, "the level") { IsInLevel = true });
            }
        }

        _inLevel = Definitions();
    }

    private Dictionary<string, (SharedGrid, SharedValue)> Definitions()
    {
        return document.Values.All.ToDictionary(pair => pair.Key, pair => (document.Values.Grids.GetValueOrDefault(pair.Value.Value.Grid).Grid, pair.Value.Value), StringComparer.Ordinal);
    }

    /// <summary>The grid of a script: that of the level, or the one that it brings when there is none of the name.</summary>
    /// <returns>Null when nobody has brought it.</returns>
    public CellGridInfo? GridFor(CheckedScript script, string who)
    {
        if (script.GridName.Length == 0)
        {
            return script.Grid;
        }

        ReadLevel();
        if (!_grids.TryGetValue(script.GridName, out var known))
        {
            if (script.Grid is not { } own)
            {
                return null;
            }

            _grids.Add(script.GridName, known = (SharedGrid.From(script.GridName, own), who));
        }

        return known.Grid.Info with { Layers = Checking.LayersOf(script.Variables) };
    }

    /// <summary>Finds the values that a script shares, and brings those that are not there yet.</summary>
    /// <returns>What does not fit together, or null.</returns>
    public ScriptProblem? Bring(CheckedScript script, string who, out SharedLinks? links)
    {
        links = null;
        if (script.GridName.Length == 0 && !script.Variables.Any(variable => variable.IsShared))
        {
            return null;
        }

        ReadLevel();
        var grid = GridFor(script, who);
        if (script.GridName.Length > 0 && grid == null)
        {
            return new ScriptProblem("", $"Nobody has brought the grid \"{script.GridName}\".",
                $"{(_grids.Count == 0 ? "The level has no grids." : $"There are {string.Join(", ", _grids.Keys.Order(StringComparer.Ordinal))}.")} Make it with the operation set_grid of level-edit, or give the grid of the script a size.");
        }

        if (grid != null && grid.CellCount > limits.Cells)
        {
            return new ScriptProblem("", $"The grid \"{script.GridName}\" has {grid.CellCount} cells. At most {limits.Cells} are allowed.", "The limit is in the settings of flows.");
        }

        var uses = SharedUses.Of(script);
        var values = new HubValue?[script.Variables.Length];
        for (var i = 0; i < values.Length; i++)
        {
            var variable = script.Variables[i];
            if (!variable.IsShared)
            {
                continue;
            }

            var isPerCell = variable.Per == ScriptPer.Cell;
            if (!_values.TryGetValue(variable.Name, out var value))
            {
                var made = new SharedValue(variable.Name, variable.Type.Name, isPerCell ? script.GridName : "", ScriptTypes.Write(variable.Default), variable.Min, variable.Max);
                _values.Add(variable.Name, value = new HubValue(made, variable.Type, who));
            }

            if (value.Type != variable.Type || value.Field == null != !isPerCell)
            {
                return value.Conflicts[who] = new ScriptProblem(variable.Name, $"\"{variable.Name}\" is {What(value.Type, value.Value.Grid.Length > 0)} in {value.Who}, and {What(variable.Type, isPerCell)} in {who}.",
                    "Give one of them another name, or both the same type.");
            }

            if (isPerCell && (uses[i] & (SharedUse.Sets | SharedUse.Adds)) != 0 && value.Value.Grid != script.GridName)
            {
                return new ScriptProblem(variable.Name, $"The cells of the grid \"{value.Value.Grid}\" have \"{variable.Name}\", and {who} calculates in the grid \"{script.GridName}\". It can read it, but not change it.",
                    $"Let the script use the grid \"{value.Value.Grid}\".");
            }

            values[i] = value;
            value.Conflicts.Remove(who);
        }

        links = new SharedLinks(this, script, values, uses, grid);
        return null;

        static string What(ScriptType type, bool isPerCell)
        {
            return $"a {type}{(isPerCell ? " in every cell" : "")}";
        }
    }

    internal ICellGridStore Empty(CellGridInfo info)
    {
        return grids.Create(info);
    }

    /// <summary>The cells of a value, made when somebody asks for the first time.</summary>
    public ICellGridStore StoreOf(HubValue value)
    {
        if (value.Store is { } known)
        {
            return known;
        }

        var info = _grids[value.Value.Grid].Grid.Info with { Layers = [LayerOf(value)] };
        var store = grids.Create(info);
        var cells = store.CellsOf(0);
        var start = LevelValues.NumberOf(value.Value.Default);
        if (value.IsInLevel && document.Values.AtRest(value.Name) is { } rest && rest.Cells.GetType() == cells.GetType() && rest.Cells.Length == cells.Length)
        {
            Array.Copy(rest.Cells, cells, cells.Length);
        }
        else if (start != 0)
        {
            switch (cells)
            {
                case float[] numbers:
                    Array.Fill(numbers, (float)start);
                    break;
                case int[] whole:
                    Array.Fill(whole, (int)start);
                    break;
                case byte[] small:
                    Array.Fill(small, (byte)1);
                    break;
            }
        }

        foreach (var tile in document.Values.TilesWith(value.Name, true))
        {
            value.ByHand[tile] = document.Values.ByHand(value.Name, tile);
        }

        value.Cells = new LevelField(value.Name, info, cells, start);
        return value.Store = store;
    }

    /// <summary>The surfaces of the level, as high as the values are now.</summary>
    public IReadOnlyList<HeightField> Surfaces()
    {
        List<HeightField>? found = null;
        foreach (var row in document.Registry.View<HeightSurface>())
        {
            if (document.IsHidden(row.Entity))
            {
                continue;
            }

            if (_values.TryGetValue(row.Item1.Value, out var value) && value.Field != null)
            {
                StoreOf(value);
                if (value.Cells!.Info.Up == 1)
                {
                    (found ??= []).Add(value.Height ??= new HeightField(value.Cells));
                }
            }
            else if (document.Values.SurfaceOf(row.Entity) is { } still)
            {
                (found ??= []).Add(still);
            }
        }

        return found ?? (IReadOnlyList<HeightField>)[];
    }

    private static GridLayerInfo LayerOf(HubValue value)
    {
        return new GridLayerInfo(value.Name, value.Type == ScriptTypes.Truth ? GridLayerType.Small : value.Type == ScriptTypes.Whole ? GridLayerType.Whole : GridLayerType.Number);
    }

    /// <summary>What a script in this grid sees of a value.</summary>
    public HubView ViewOf(HubValue value, string gridName)
    {
        if (!value.Views.TryGetValue(gridName, out var view))
        {
            value.Views.Add(gridName, view = new HubView(this, value, gridName == value.Value.Grid ? null : _grids[gridName].Grid.Info with { Layers = [LayerOf(value)] }));
        }

        return view;
    }

    /// <summary>For a view in another grid: what is in the middle of each of its cells.</summary>
    internal void Look(HubValue value, ICellGridStore into)
    {
        StoreOf(value);
        var (field, info, target) = (value.Cells!, into.Info, into.CellsOf(0));
        var from = field.Info;

        // Which columns and rows are the same for every row, so they are only worked out once.
        var east = Along(info.East, info.At.X, info.CellSize, from.At.X, from.CellSize, from.East);
        var south = Along(info.South, info.At.Z, info.CellSize, from.At.Z, from.CellSize, from.South);
        var up = from.Up == 1 ? new int[info.Up] : Along(info.Up, info.At.Y, info.CellSize, from.At.Y, from.CellSize, from.Up);
        scheduler.Run(info.South, info.CellCount < 20_000 ? 1 : cores, (z, _) =>
        {
            for (var y = 0; y < info.Up; y++)
            {
                for (var x = 0; x < info.East; x++)
                {
                    var cell = east[x] < 0 || south[z] < 0 || up[y] < 0 ? -1 : from.IdOf(east[x], up[y], south[z]);
                    var to = info.IdOf(x, y, z);
                    switch (target)
                    {
                        case float[] numbers:
                            numbers[to] = cell < 0 ? (float)field.Default : ((float[])field.Cells)[cell];
                            break;
                        case int[] whole:
                            whole[to] = cell < 0 ? (int)field.Default : ((int[])field.Cells)[cell];
                            break;
                        case byte[] small:
                            small[to] = cell < 0 ? (byte)field.Default : ((byte[])field.Cells)[cell];
                            break;
                    }
                }
            }
        });

        static int[] Along(int count, float at, float size, float fromAt, float fromSize, int fromCount)
        {
            var found = new int[count];
            for (var i = 0; i < count; i++)
            {
                var cell = Math.Floor(((double)at + (i + 0.5) * size - fromAt) / fromSize);
                found[i] = cell >= 0 && cell < fromCount ? (int)cell : -1;
            }

            return found;
        }
    }

    /// <summary>A buffer with nothing in it.</summary>
    public SharedBuffer Rent(HubValue value)
    {
        var cells = StoreOf(value).CellsOf(0);
        lock (_free)
        {
            var index = _free.FindIndex(buffer => buffer.Type == cells.GetType() && buffer.Count == cells.Length);
            if (index >= 0)
            {
                var found = _free[index];
                _free.RemoveAt(index);
                return found;
            }
        }

        return new SharedBuffer(cells);
    }

    private void Return(SharedBuffer buffer)
    {
        Share(buffer, buffer.Clear);
        lock (_free)
        {
            _free.Add(buffer);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // The end of a moment
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Carries out what scripts want, which are given in their order.</summary>
    public void Commit(IReadOnlyList<SharedLinks> all)
    {
        foreach (var value in _values.Values)
        {
            if (value.Value.Grid.Length == 0)
            {
                CommitOne(value, all);
            }
            else
            {
                CommitCells(value, all);
            }
        }

        foreach (var links in all)
        {
            links.Reset();
        }
    }

    /// <summary>Forgets what scripts wanted, because one of them has failed.</summary>
    public void Discard(IReadOnlyList<SharedLinks> all)
    {
        foreach (var links in all)
        {
            foreach (var buffer in links.TakeBuffers())
            {
                Return(buffer);
            }

            links.Reset();
        }
    }

    private static void CommitOne(HubValue value, IReadOnlyList<SharedLinks> all)
    {
        var (isNew, now) = (false, value.Now);
        foreach (var links in all)
        {
            if (links.SlotOf(value) is { WasSet: true } slot)
            {
                (isNew, now) = (true, slot.SetTo!);
            }
        }

        var sum = 0.0;
        foreach (var links in all)
        {
            sum += links.SlotOf(value)?.Added ?? 0;
        }

        if (!isNew && sum == 0)
        {
            return;
        }

        value.Now = now switch
        {
            double number => Within(number + sum),
            int whole => ScriptMath.ToWhole(Within(whole + sum)),
            _ => now
        };
        value.Version++;

        double Within(double number)
        {
            return ScriptMath.Within(number, value.Value.Min ?? double.NegativeInfinity, value.Value.Max ?? double.PositiveInfinity);
        }
    }

    private void CommitCells(HubValue value, IReadOnlyList<SharedLinks> all)
    {
        SharedBuffer? result = null;
        var isOwn = false;
        foreach (var links in all)
        {
            if (links.IndexOf(value) is not (>= 0 and var variable))
            {
                continue;
            }

            if (links.TakeBuffer(variable) is { } buffer)
            {
                if (result == null)
                {
                    result = buffer; // Most values are only changed by one.
                }
                else
                {
                    var into = result;
                    Share(buffer, part =>
                    {
                        into.Take(buffer, part);
                        buffer.Clear(part);
                    });
                    lock (_free)
                    {
                        _free.Add(buffer);
                    }
                }

                isOwn = true;
            }

            var elsewhere = links.Elsewhere;
            if (elsewhere.Count == 0)
            {
                continue;
            }

            foreach (var write in elsewhere)
            {
                if (write.Variable != variable || (uint)write.Cell >= (uint)StoreOf(value).CellsOf(0).Length)
                {
                    continue;
                }

                result ??= Rent(value);
                isOwn = true;
                result.Touch(write.Cell, write.Cell + 1);
                if (write.IsAdded)
                {
                    result.Add(write.Cell, write.Value);
                }
                else
                {
                    result.Set(write.Cell, write.Value);
                }
            }
        }

        if (!isOwn)
        {
            return;
        }

        var field = value.Cells!;
        var tiles = new byte[field.Tiles.Count];
        var (least, most) = LimitsOf(value);
        Share(result!, part =>
        {
            result!.Apply(part, field, least, most, tiles);
            result.Clear(part);
        });
        lock (_free)
        {
            _free.Add(result!);
        }

        for (var tile = 0; tile < tiles.Length; tile++)
        {
            if (tiles[tile] != 0)
            {
                field.Changed(tile);
            }
        }
    }

    private static (double Least, double Most) LimitsOf(HubValue value)
    {
        return value.Type == ScriptTypes.Whole ? (Math.Max(value.Value.Min ?? int.MinValue, int.MinValue), Math.Min(value.Value.Max ?? int.MaxValue, int.MaxValue))
            : (value.Value.Min ?? float.MinValue, value.Value.Max ?? float.MaxValue);
    }

    /// <summary>Does something for every part in which there is something, on as many cores as are worth it.</summary>
    private void Share(SharedBuffer buffer, Action<int> work)
    {
        var touched = new List<int>();
        for (var part = 0; part < buffer.Parts; part++)
        {
            if (buffer.IsTouched(part))
            {
                touched.Add(part);
            }
        }

        if (touched.Count < 4)
        {
            touched.ForEach(work);
            return;
        }

        const int together = 4;
        scheduler.Run((touched.Count + together - 1) / together, cores, (group, _) =>
        {
            for (var i = group * together; i < Math.Min(touched.Count, (group + 1) * together); i++)
            {
                work(touched[i]);
            }
        });
    }

    // ---------------------------------------------------------------------------------------------------------
    // The level
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Lets everybody see the values.</summary>
    public void Show()
    {
        var motion = document.Motion;
        foreach (var value in _values.Values)
        {
            if (value.Value.Grid.Length == 0)
            {
                if (value.Shown != value.Version || !motion.Values.ContainsKey(value.Name))
                {
                    value.Shown = value.Version;
                    motion.Put(value.Name, ScriptTypes.Write(value.Now));
                }
            }
            else
            {
                StoreOf(value);
                if (motion.Fields.GetValueOrDefault(value.Name) != value.Cells)
                {
                    motion.Put(value.Cells!);
                }
            }
        }
    }

    /// <summary>Takes over what somebody has changed by hand while the level plays.</summary>
    /// <returns>Why it cannot go on, or null.</returns>
    public string? Update()
    {
        if (!_isRead)
        {
            return null;
        }

        // What scripts have brought can be written into the level as it is, when somebody keeps it.
        var now = Definitions();
        if (_inLevel.Keys.Any(name => !now.ContainsKey(name)) || now.Any(pair => _values.TryGetValue(pair.Key, out var known)
                                                                                   && (known.Value with { Default = null, About = "" } != pair.Value.Item2 with { Default = null, About = "" } || (known.Field is { } grid && _grids[grid].Grid != pair.Value.Item1))))
        {
            return "The level was stopped, because its values or grids have changed.";
        }

        foreach (var value in _values.Values.Where(value => now.ContainsKey(value.Name)))
        {
            value.IsInLevel = true;
        }

        _inLevel = now;

        foreach (var value in _values.Values.Where(value => value.Store != null && value.IsInLevel))
        {
            foreach (var tile in document.Values.TilesWith(value.Name, true).Union(value.ByHand.Keys).ToList())
            {
                var after = document.Values.ByHand(value.Name, tile);
                var before = value.ByHand.GetValueOrDefault(tile);
                if (after == null ? before == null : before != null && after.AsSpan().SequenceEqual(before))
                {
                    continue;
                }

                value.ByHand[tile] = after;
                Add(value, tile, before, after);
            }
        }

        return null;
    }

    private static void Add(HubValue value, int tile, float[]? before, float[]? after)
    {
        var (field, info) = (value.Cells!, value.Cells!.Info);
        var (least, most) = LimitsOf(value);
        var (east, south, width, depth) = field.RangeOf(tile);
        var i = 0;
        for (var up = 0; up < info.Up; up++)
        {
            for (var z = south; z < south + depth; z++)
            {
                for (var x = east; x < east + width; x++, i++)
                {
                    var by = (after?[i] ?? 0) - (before?[i] ?? 0);
                    var cell = info.IdOf(x, up, z);
                    if (field.Cells is float[] numbers)
                    {
                        numbers[cell] = ScriptMath.ToCell(Math.Clamp((double)numbers[cell] + by, least, most));
                    }
                    else if (field.Cells is int[] whole)
                    {
                        whole[cell] = (int)Math.Clamp(whole[cell] + Math.Round((double)by), least, most);
                    }
                }
            }
        }

        field.Changed(tile);
    }

}

/// <summary>A value of the level while it plays.</summary>
/// <param name="value">What it is.</param>
/// <param name="type">Its type.</param>
/// <param name="who">Who has brought it, for messages.</param>
internal sealed class HubValue(SharedValue value, ScriptType type, string who)
{
    public string Name => value.Name;

    public SharedValue Value => value;

    public ScriptType Type => type;

    public string Who => who;

    public bool IsInLevel
    {
        get;
        set;
    }

    /// <summary>For one that the level has one of.</summary>
    public object Now
    {
        get;
        set;
    } = value.Default is { } json ? ScriptTypes.Read(type, json) ?? type.Nothing : type.Nothing;

    /// <summary>Goes up with <see cref="Now" />.</summary>
    public long Version
    {
        get;
        set;
    }

    public long Shown
    {
        get;
        set;
    } = -1;

    /// <summary>For one that cells have, and null before somebody has asked for them.</summary>
    public ICellGridStore? Store
    {
        get;
        set;
    }

    public LevelField? Cells
    {
        get;
        set;
    }

    /// <summary>The cells as a surface, when somebody has asked for it.</summary>
    public HeightField? Height
    {
        get;
        set;
    }

    /// <summary>The grid whose cells have it, or null.</summary>
    public string? Field => value.Grid.Length > 0 ? value.Grid : null;

    /// <summary>By the name of the grid of who looks.</summary>
    public Dictionary<string, HubView> Views
    {
        get;
    } = new(StringComparer.Ordinal);

    /// <summary>What is changed by hand in the cells already, by tile.</summary>
    public Dictionary<int, float[]?> ByHand
    {
        get;
    } = [];

    /// <summary>By who means something else by the name.</summary>
    public Dictionary<string, ScriptProblem> Conflicts
    {
        get;
    } = new(StringComparer.Ordinal);
}

/// <summary>A shared value in the cells of a script: the cells themselves, or for another grid a copy that fits.</summary>
internal sealed class HubView(SharedHub hub, HubValue value, CellGridInfo? other) : ICellGrid
{
    private ICellGridStore? _copy;
    private (LevelField Cells, long Version)? _seen;

    public CellGridInfo Info => other ?? Store.Info;

    private ICellGridStore Store => other == null ? hub.StoreOf(value) : _copy ?? Refresh();

    public Array Cells => Store.CellsOf(0);

    /// <summary>Between two moments: brings a copy up to date.</summary>
    public ICellGridStore Refresh()
    {
        if (other == null)
        {
            return hub.StoreOf(value);
        }

        hub.StoreOf(value);
        var now = (value.Cells!, value.Cells!.Version);
        if (_copy == null || _seen != now)
        {
            _seen = now;
            hub.Look(value, _copy ??= hub.Empty(other));
        }

        return _copy;
    }

    public int LayerOf(string name)
    {
        return Store.LayerOf(name);
    }

    public double Read(int layer, int cell)
    {
        return Store.Read(layer, cell);
    }

    public void Read(int layer, in FlowBatch cells, Span<double> values)
    {
        Store.Read(layer, cells, values);
    }

    public void Around(int layer, in FlowBatch cells, CellsAround what, CellNeighbours which, int reach, Span<double> values)
    {
        Store.Around(layer, cells, what, which, reach, values);
    }
}

/// <summary>Something that a script does to a cell which is not the one it runs for.</summary>
internal readonly record struct SharedWrite(int Variable, int Cell, double Value, bool IsAdded);

/// <summary>What one script on one object has to do with the shared values.</summary>
internal sealed class SharedLinks(SharedHub hub, CheckedScript script, HubValue?[] values, SharedUse[] uses, CellGridInfo? grid)
{
    private readonly SharedBuffer?[] _buffers = new SharedBuffer?[values.Length];
    private readonly Slot?[] _slots = [.. script.Variables.Select((variable, i) => variable is { IsShared: true, Per: ScriptPer.Script } ? Slot.For(variable.Type, values[i]!.Now) : null)];

    public CellGridInfo? Grid => grid;

    public IReadOnlyList<HubValue?> Values => values;

    public IReadOnlyList<SharedUse> Uses => uses;

    /// <summary>In the order of the parts of the work.</summary>
    public List<SharedWrite> Elsewhere
    {
        get;
    } = [];

    public Slot? SlotAt(int variable)
    {
        return _slots[variable];
    }

    /// <summary>The view for a variable that cells have, or null.</summary>
    public HubView? View(int variable)
    {
        return values[variable] is { Field: not null } value ? hub.ViewOf(value, script.GridName) : null;
    }

    /// <summary>Before a moment, on one thread: copies for other grids are brought up to date.</summary>
    public void Prepare()
    {
        for (var i = 0; i < values.Length; i++)
        {
            if (values[i]?.Field != null)
            {
                View(i)!.Refresh();
            }
        }
    }

    /// <summary>At the beginning of a moment: the script sees what the values are.</summary>
    public void Look()
    {
        for (var i = 0; i < _slots.Length; i++)
        {
            if (_slots[i] is { } slot)
            {
                slot.Boxed = values[i]!.Now;
                slot.Forget();
            }
        }
    }

    public SharedBuffer BufferOf(int variable)
    {
        return _buffers[variable] ??= hub.Rent(values[variable]!);
    }

    public SharedBuffer? TakeBuffer(int variable)
    {
        var buffer = _buffers[variable];
        _buffers[variable] = null;
        return buffer;
    }

    public IEnumerable<SharedBuffer> TakeBuffers()
    {
        for (var i = 0; i < _buffers.Length; i++)
        {
            if (TakeBuffer(i) is { } buffer)
            {
                yield return buffer;
            }
        }
    }

    public int IndexOf(HubValue value)
    {
        return Array.IndexOf(values, value);
    }

    public Slot? SlotOf(HubValue value)
    {
        return IndexOf(value) is >= 0 and var index ? _slots[index] : null;
    }

    public void Reset()
    {
        Elsewhere.Clear();
        foreach (var slot in _slots)
        {
            slot?.Forget();
        }
    }
}
