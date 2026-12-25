//
// Watch.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Scripts;
using Fluint.Layer.UI.Nodes;

namespace Fluint.Scripts.Panel;

/// <summary>What is going on in the drawing: which way the run goes for what is selected in the level, and what somebody else has just changed.</summary>
internal sealed class Watch(Board board, Run run, IScriptRunner runner)
{
    // Long enough to look up from something else.
    private static readonly TimeSpan GlowFor = TimeSpan.FromSeconds(4);

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private ScriptDrawing? _seen;
    private TimeSpan _since;

    public NodeLive Look()
    {
        var live = new NodeLive { Touched = Touched() };
        if (!board.View.IsWatching || Trace() is not { } trace)
        {
            return live;
        }

        var wires = board.Editor.Graph(board.Drawing!, board.Function).Wires;
        var prefix = Label("");
        return live with
        {
            Used = wires.Where(wire => wire.From.Pin.StartsWith('@') ? trace.Ways.Contains((Label(wire.From.Box), wire.From.Pin[1..])) : trace.Values.ContainsKey((Label(wire.From.Box), wire.From.Pin))).ToHashSet(),
            Values = trace.Values.Where(pair => pair.Key.Box.StartsWith(prefix, StringComparison.Ordinal)).Select(pair => (End: new NodeEnd(pair.Key.Box[prefix.Length..], pair.Key.Output, true), pair.Value))
                .Where(pair => board.BoxOf(pair.End.Box) != null).ToDictionary(pair => pair.End, pair => pair.Value)
        };
    }

    private ScriptTrace? Trace()
    {
        if (run.IsOnObjects && board.Workspace.Current is { } level)
        {
            var ids = board.Workspace.Map.SessionIn(level).Selection.Objects;
            return run.WatchObject(ids.Length == 1 ? ids[0] : StableId.None, Wanted(level));
        }

        return run.Target is { } target && run.Status is not { HasEnded: true } ? runner.Watch(target, Wanted(target.Level)) : null;
    }

    /// <summary>What is selected in the level, and the place that was clicked on. A script that runs for cells is told for the cell there.</summary>
    private ScriptWatch Wanted(LevelDocument level)
    {
        var desk = board.Workspace.Selection;
        var ids = board.Workspace.Map.SessionIn(level).Selection.Objects;
        if (ids.Length != 1 || !level.Registry.TryGetEntity(ids[0], out var entity) || level.BoundsOf(entity) is not { } bounds)
        {
            return new ScriptWatch();
        }

        return new ScriptWatch(bounds, desk.Place is { } place && bounds.Contains(place, 0.01f) ? place : bounds.Center);
    }

    /// <summary>What the run calls a box of the function that is shown.</summary>
    private string Label(string box)
    {
        // A function of another script than the one that runs has the name of its file before it.
        var elsewhere = string.Equals(board.View.Place!.Path, run.Path, StringComparison.OrdinalIgnoreCase) ? "" : $"{board.View.Place.Path}:";
        return elsewhere + ScriptReading.LabelOf(board.Function, box);
    }

    private Dictionary<string, float> Touched()
    {
        var drawing = board.Drawing!;
        if (_seen?.Version != drawing.Version || _seen.Path != drawing.Path)
        {
            // What was there when it was opened is no news.
            _since = _seen?.Path == drawing.Path ? _clock.Elapsed : -GlowFor;
            _seen = drawing;
        }

        var fresh = 1 - (float)((_clock.Elapsed - _since) / GlowFor);
        if (fresh <= 0 || drawing.Undo.LastOrDefault() is not { } last || last.By == Board.Person)
        {
            return [];
        }

        return drawing.Script.Boxes.Where(box => box.In == board.Function && drawing.Touched.Contains(ScriptReading.LabelOf(box.In, box.Name))).ToDictionary(box => box.Name, _ => fresh, StringComparer.Ordinal);
    }
}
