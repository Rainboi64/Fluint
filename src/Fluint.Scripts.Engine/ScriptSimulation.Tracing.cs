//
// ScriptSimulation.Tracing.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Engine;

/// <remarks>
///     <b>Looking.</b> The code of a run writes nothing down, so that it stays fast. For the one cell or object that somebody looks at, the event is run
///     once more just before, by code that does write down, with the same chance, and with copies of everything it could change. So the run is
///     the same whether somebody looks or not.
/// </remarks>
internal sealed partial class ScriptSimulation
{
    private readonly Dictionary<string, ScriptTracer.Steps?> _steps = new(StringComparer.Ordinal);
    private ScriptProgram? _telling;
    private ScriptWatch? _watch;

    /// <summary>For whoever looks, or null when nobody can.</summary>
    public ScriptTracer? Tracer
    {
        get;
        set;
    }

    private void BeginTelling()
    {
        _watch = Tracer?.Take();
        _steps.Clear();
    }

    private void EndTelling()
    {
        if (_watch != null && _steps.Count > 0)
        {
            Tracer!.Keep(Ticks + 1, _steps, _program!.Events.Where((one, i) => one.Event.When == ScriptWhen.Time && _next[i] == null).Select(one => one.Event.Name), Describe);
        }
    }

    /// <summary>Runs an event for what somebody looks at, and writes down what it does.</summary>
    private void Trace(EventCode one, ScriptSignal? news, int[] ids)
    {
        if (_watch is not { } watch)
        {
            return;
        }

        var name = one.Event.Name;
        _steps[name] = null;
        var index = one.Event.Each switch
        {
            ScriptEach.Once => 0,
            ScriptEach.Cell => CellFor(watch),
            _ => BlockFor(watch, ids)
        };
        if (index < 0)
        {
            return;
        }

        try
        {
            _telling ??= ScriptCompiler.Compile(_program!.Script, true);
            var code = _telling.Events.First(known => known.Event.Name == name);
            var variables = _program!.Script.Variables;
            Slot?[] slots = [.. _slots.Select((slot, i) => slot != null || variables[i].Per == ScriptPer.Run ? Slot.For(variables[i].Type, slot?.Boxed ?? variables[i].Default) : null)];
            Array?[] next = [.. _nextCells];
            var steps = new ScriptTracer.Steps(Ticks + 1);
            var part = new ScriptPart();
            part.Clear(_slots.Length);

            // The only cell that it can write to at once is its own.
            var written = one.Writes.SelectMany(variable => new[] { _nextCells[variable], _marks[variable], _adds[variable] }).OfType<Array>().ToList();
            var before = written.Select(cells => cells.GetValue(index)).ToList();
            try
            {
                code.Run(new ScriptFrame(this, _telling, slots, _cells, next, _marks, _adds) { Seed = SeedOf(one), Ids = ids, News = news, Part = part, Steps = steps }, index, index + 1);
            }
            finally
            {
                for (var i = 0; i < before.Count; i++)
                {
                    written[i].SetValue(before[i], index);
                }
            }

            _steps[name] = steps;
        }
        catch (Exception) when (!Stopping.IsCancellationRequested)
        {
            // The run itself does the same next, and says what is wrong.
        }
    }

    private int CellFor(ScriptWatch watch)
    {
        if (Grid?.Info is not { } info || watch.Place is not { } place)
        {
            return -1;
        }

        // A click on the floor below the cells, or on a wall beside them, means the cell at it.
        var (least, most, reach) = (info.At, info.At + new Vector3(info.East, info.Up, info.South) * (float)info.CellSize, (float)info.CellSize);
        var inside = Vector3.Min(Vector3.Max(place, least), most - new Vector3(reach, reach, reach) * 0.001f);
        return Vector3.Distance(inside, place) <= reach ? info.CellAt(inside) : -1;
    }

    private int BlockFor(ScriptWatch watch, int[] ids)
    {
        if (watch.Object is not { } at)
        {
            return -1;
        }

        var found = new List<int>();
        world.FindIn(new LevelBounds(at.Min - new Vector3(0.01f, 0.01f, 0.01f), at.Max + new Vector3(0.01f, 0.01f, 0.01f)), -1, found);
        return found.Count == 0 ? -1 : Array.IndexOf(ids, found.MinBy(id => (Vector3.Distance(world.Find(id)!.Bounds.Center, at.Center), id)));
    }

    private string Describe(object value)
    {
        return value switch
        {
            double number => number.ToString("0.###", CultureInfo.InvariantCulture),
            string text => text.Length > 24 ? $"{text[..23]}…" : text,
            ScriptColor color => color.ToString(),
            Pose pose => string.Create(CultureInfo.InvariantCulture, $"{pose.Position.X:0.##}, {pose.Position.Y:0.##}, {pose.Position.Z:0.##}"),
            ScriptCell { Number: < 0 } or ScriptBlock { Number: < 0 } => "–",
            ScriptCell cell when Grid?.Info is { } info && info.CoordinatesOf(cell.Number) is var (east, up, south) => $"{east}, {up}, {south}",
            ScriptBlock block => world.Find(block.Number)?.Name is { Length: > 0 } name ? name : $"#{block.Number}",
            System.Collections.ICollection list => $"[{list.Count}]",
            System.Collections.IEnumerable list => $"[{list.Cast<object>().Count()}]",
            _ => ScriptTypes.Write(value)
        };
    }
}
