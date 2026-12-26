//
// LevelKeys.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Runner;

/// <summary>Writes what somebody takes over and which keys they hold into the <see cref="LevelMotion" />. The <see cref="LevelRunner" /> does the rest.</summary>
public sealed class LevelKeys(ILevelRunner runner) : ILevelKeys
{
    public bool Take(LevelDocument document, MotionId what)
    {
        ArgumentNullException.ThrowIfNull(document);
        runner.Begin(document);
        if (document.Motion.WayOf(what) == null && (what.Object.IsNone || !document.Registry.TryGetEntity(what.Object, out _)))
        {
            return false;
        }

        if (document.Motion.Taken != what)
        {
            document.Motion.Take(what);
        }

        return true;
    }

    public void LetGo(LevelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.Motion.Taken != null)
        {
            document.Motion.Take(null);
        }
    }

    public void Press(LevelDocument document, IReadOnlyCollection<Key> keys)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.Motion.Taken != null)
        {
            document.Motion.Press(Sorted(keys));
        }
    }

    public void Press(LevelDocument document, IReadOnlyCollection<Key> keys, double after, double seconds)
    {
        ArgumentNullException.ThrowIfNull(document);
        var motion = document.Motion;
        if (motion.Taken == null)
        {
            throw new LevelEditException("nothing_taken", "Nothing is taken over, so nobody would hear a key.", "Name an object with a script that listens to keys.");
        }

        if (!(after >= 0 && seconds > 0 && after + seconds <= 1e6))
        {
            throw new LevelEditException("out_of_range", string.Create(CultureInfo.InvariantCulture, $"Keys cannot be held for {seconds} s, after {after} s."), "Hold them for more than 0 seconds.");
        }

        var from = motion.Step + (long)Math.Round(after / LevelMotion.TimeStep);
        var to = Math.Max(from + 1, motion.Step + (long)Math.Round((after + seconds) / LevelMotion.TimeStep));
        // What was held at both ends stays as it was. In between these keys come on top.
        var last = motion.KeysAfter(to);
        var between = motion.KeyMoments.Where(moment => moment.Step > from && moment.Step < to).ToList();
        foreach (var moment in between.Prepend(new KeyMoment(from, null, motion.KeysAfter(from))))
        {
            motion.Plan(moment with { Keys = Sorted(moment.Keys.Concat(keys)) });
        }

        motion.Plan(new KeyMoment(to, null, last));
    }

    private static ImmutableArray<Key> Sorted(IEnumerable<Key> keys)
    {
        return [.. keys.Where(ILevelKeys.IsFree).Distinct().Order()];
    }
}
