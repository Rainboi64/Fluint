//
// KeepHint.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Diagnostics;
using Fluint.Layer.Levels;
using Fluint.Layer.Localization;
using Fluint.Layer.Machines;
using Fluint.Layer.Scripts;

namespace Fluint.Machines.Editor;

/// <summary>Says on the button Keep what it would keep now.</summary>
internal sealed class KeepHint(ILevelScripts? scripts, ILocalizationManager? texts)
{
    // To count means to look at everything scripts have to do with, and nobody reads faster than this.
    private static readonly TimeSpan CountEvery = TimeSpan.FromMilliseconds(500);

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private (LevelDocument Document, TimeSpan At, KeepCount Count)? _last;

    public string For(LevelDocument document)
    {
        if (_last is not { } last || last.Document != document || _clock.Elapsed - last.At > CountEvery)
        {
            var count = KeepRequest.Count(document, scripts);
            _last = last = (document, _clock.Elapsed, count);
        }

        var things = last.Count.Things == 1 ? texts.Text("keep.thing", "1 thing") : texts.Text("keep.things", "{0} things", last.Count.Things);
        var values = last.Count.Values == 1 ? texts.Text("keep.value", "1 value") : texts.Text("keep.values", "{0} values", last.Count.Values);
        return last.Count switch
        {
            { Things: 0, Values: 0 } => texts.Text("keep.nothing", "Keep it like this: nothing has changed yet"),
            { Values: 0 } => texts.Text("keep.one", "Keep it like this: {0}", things),
            { Things: 0 } => texts.Text("keep.one", "Keep it like this: {0}", values),
            _ => texts.Text("keep.both", "Keep it like this: {0}, {1}", things, values)
        };
    }
}
