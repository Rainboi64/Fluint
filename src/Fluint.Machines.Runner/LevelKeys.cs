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
            document.Motion.Press(what, []);
        }

        return true;
    }

    public void LetGo(LevelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.Motion.Taken != null)
        {
            document.Motion.Press(null, []);
        }
    }

    public void Press(LevelDocument document, IReadOnlyCollection<Key> keys)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.Motion.Taken is { } what)
        {
            document.Motion.Press(what, Sorted(keys));
        }
    }

    public void Press(LevelDocument document, IReadOnlyCollection<Key> keys, double after, double seconds)
    {
        ArgumentNullException.ThrowIfNull(document);
        var motion = document.Motion;
        if (motion.Taken is not { } what)
        {
            throw new LevelEditException("nothing_taken", "Nothing is taken over, so nobody would hear a key.", "Name an object that has keys.");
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
        foreach (var moment in between.Prepend(motion.KeysAfter(from) with { Step = from }))
        {
            motion.Plan(moment with { What = moment.What ?? what, Keys = Sorted(moment.Keys.Concat(keys)) });
        }

        motion.Plan(last with { Step = to, What = last.What ?? what });
    }

    public IReadOnlyList<KeyUse> KeysOf(LevelDocument document, MotionId what)
    {
        ArgumentNullException.ThrowIfNull(document);
        return [.. HeldKeys.Uses(document, HeldKeys.MembersOf(document, what))];
    }

    private static ImmutableArray<Key> Sorted(IEnumerable<Key> keys)
    {
        return [.. keys.Where(JointKey.IsFree).Distinct().Order()];
    }
}
