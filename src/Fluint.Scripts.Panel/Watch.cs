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
using Fluint.Layer.Scripts;
using Fluint.Layer.UI.Nodes;

namespace Fluint.Scripts.Panel;

/// <summary>What is going on in the drawing: what somebody else has just changed.</summary>
internal sealed class Watch(Board board, Run run)
{
    // Long enough to look up from something else.
    private static readonly TimeSpan GlowFor = TimeSpan.FromSeconds(4);

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private ScriptDrawing? _seen;
    private TimeSpan _since;

    public NodeLive Look()
    {
        _ = run;
        return new NodeLive { Touched = Touched() };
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
