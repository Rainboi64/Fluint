//
// ScriptTracer.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Engine;

/// <summary>Between somebody who looks at a run and its thread: what to look at goes one way, what was seen goes the other.</summary>
/// <remarks>Whoever looks asks again on every frame. Nobody has to say that they stopped: a second after the last question nothing is written down any more. Until then it is every moment, so that what is shown after a pause is the last one.</remarks>
internal sealed class ScriptTracer
{
    private static readonly TimeSpan Lasts = TimeSpan.FromSeconds(1);

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Steps> _seen = new(StringComparer.Ordinal);
    private TimeSpan? _asked;
    private ScriptTrace? _trace;
    private ScriptWatch? _watch;

    /// <summary>What was seen last, or null when it did not happen since somebody began to look there.</summary>
    public ScriptTrace? Look(ScriptWatch watch)
    {
        lock (_gate)
        {
            if (_watch != watch)
            {
                // An object that moves stays the same one, so what is known is not lost.
                if (_watch?.Object == null != (watch.Object == null) || _watch?.Place != watch.Place)
                {
                    Forget();
                }

                _watch = watch;
            }

            _asked = _clock.Elapsed;
            return _trace;
        }
    }

    /// <summary>What to write down in this moment, or null for nothing.</summary>
    public ScriptWatch? Take()
    {
        lock (_gate)
        {
            return _asked is { } asked && _clock.Elapsed - asked < Lasts ? _watch : null;
        }
    }

    /// <summary>Forgets everything: other rules count now.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            Forget();
        }
    }

    /// <param name="ticks">Which moment it is.</param>
    /// <param name="steps">What was seen, by event. Null for one that did not run for what one looks at.</param>
    /// <param name="ended">The events that never happen again. Their values are still true, but it does not go their way any more.</param>
    /// <param name="describe">Makes a short text of a value.</param>
    public void Keep(long ticks, IReadOnlyDictionary<string, Steps?> steps, IEnumerable<string> ended, Func<object, string> describe)
    {
        lock (_gate)
        {
            foreach (var name in ended.Where(name => !steps.ContainsKey(name)))
            {
                _seen.GetValueOrDefault(name)?.Ways.Clear();
            }

            foreach (var (name, one) in steps)
            {
                if (one == null)
                {
                    _seen.Remove(name);
                }
                else
                {
                    _seen[name] = one;
                }
            }

            var values = new Dictionary<(string, string), string>();
            foreach (var (key, value) in _seen.OrderBy(pair => pair.Value.Ticks).ThenBy(pair => pair.Key, StringComparer.Ordinal).SelectMany(pair => pair.Value.Values))
            {
                values[key] = describe(value);
            }

            _trace = new ScriptTrace(ticks, _seen.Values.SelectMany(one => one.Ways).ToHashSet(), values);
        }
    }

    private void Forget()
    {
        _seen.Clear();
        _trace = null;
    }

    /// <summary>What one run of an event did. Written by the code that <see cref="BodyCompiler" /> makes for looking.</summary>
    /// <param name="ticks">In which moment.</param>
    public sealed class Steps(long ticks)
    {
        public long Ticks => ticks;

        public HashSet<(string Box, string Way)> Ways
        {
            get;
        } = [];

        public Dictionary<(string Box, string Output), object> Values
        {
            get;
        } = [];
    }
}
