//
// GrowthCalculator.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Fluint.Layer;
using Fluint.Layer.Configuration;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Levels;
using Fluint.Layer.Modularity;
using Fluint.Layer.Playing;
using Fluint.Layer.Scripts;
using Fluint.Layer.Threading;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Scripts.Playing;

/// <summary>Lets a script happen without objects until nothing happens any more, and gives back what has grown.</summary>
public sealed class GrowthCalculator(IBackground background, IConfigurationManager? configuration = null, IScriptGrowth? scripts = null) : IGrowthCalculator, IModuleUser, IDisposable
{
    private static readonly TimeSpan ShowEvery = TimeSpan.FromMilliseconds(200);

    private readonly Lock _gate = new();
    private readonly HashSet<Calculation> _running = [];
    private int _holds;

    public string FingerprintOf(string path)
    {
        return Known(path).FingerprintOf(path);
    }

    public PropertyMap SettingsOf(string path)
    {
        return Known(path).SettingsOf(path);
    }

    public ImmutableArray<StrokeKind> TakesOf(string path)
    {
        return Known(path).TakesOf(path) is { IsEmpty: false } takes ? takes
            : throw new LevelEditException("script_grows_nothing", $"\"{path}\" has no event that grows something, such as \"grow-from-point\".", "Start it on the level with script-start instead.");
    }

    public GrowthResult Grow(GrowthStart start, Action<ImmutableArray<Piece>, double>? show, CancellationToken stopping)
    {
        using var growing = Begin(start, show, stopping);
        while (growing.GoOn())
        {
        }

        return growing.Result!;
    }

    public IGrowing Begin(GrowthStart start, Action<ImmutableArray<Piece>, double>? show, CancellationToken stopping)
    {
        ArgumentNullException.ThrowIfNull(start);
        var limits = RunLimits.For(start.Limits, configuration);
        var calculation = new Calculation(this, limits, token => Known(start.Script == null ? start.Path : null).Prepare(start, limits, token), show, stopping);
        lock (_gate)
        {
            if (_holds > 0)
            {
                throw new OperationCanceledException("A module is being replaced.");
            }

            _running.Add(calculation);

            // Deep: boxes in boxes need a large stack, and one that hangs must not hold up whoever waits for it.
            calculation.Work = background.Start("Growth", calculation.Step, BackgroundKind.Deep);
        }

        return calculation;
    }

    /// <inheritdoc />
    public IDisposable StopUsing(IReadOnlyCollection<IModule> leaving, TimeSpan patience)
    {
        Calculation[] running;
        lock (_gate)
        {
            _holds++;
            running = [.. _running];
        }

        var hold = new Hold(this);
        var clock = Stopwatch.StartNew();
        foreach (var calculation in running)
        {
            calculation.Cancel();
            if (!calculation.WaitForEnd(patience - clock.Elapsed))
            {
                hold.Dispose();
                throw new ModuleException($"The box \"{calculation.Running}\" is growing something and does not stop.");
            }
        }

        return hold;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _holds++;
            foreach (var calculation in _running)
            {
                calculation.Cancel();
            }
        }
    }

    /// <summary>What knows how a script grows.</summary>
    /// <param name="path">Null for a script that is in no file.</param>
    private IScriptGrowth Known(string? path)
    {
        return path != null && OldFlowFiles.IsFlow(path) ? throw new LevelEditException("old_flow", $"\"{path}\" is no script.", OldFlowFiles.Hint)
            : scripts ?? throw new LevelEditException("not_loaded", $"This needs {nameof(IScriptGrowth)}, which no loaded module provides.");
    }

    /// <summary>Gives every piece a name of its own.</summary>
    private static ImmutableArray<Piece> Name(IReadOnlyList<GrownPiece> grown, Dictionary<string, int>? same)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var next = new Dictionary<string, int>(StringComparer.Ordinal);
        var pieces = ImmutableArray.CreateBuilder<Piece>(grown.Count);
        foreach (var (box, form, prefab, material) in grown)
        {
            var name = form.Name.IsEmpty ? "piece" : form.Name.Path;
            var wanted = name;
            if (!names.Add(name))
            {
                var number = next.GetValueOrDefault(wanted, 1);
                do
                {
                    name = string.Create(CultureInfo.InvariantCulture, $"{wanted} ({++number})");
                } while (!names.Add(name));

                next[wanted] = number;
                if (same != null)
                {
                    same[box] = same.GetValueOrDefault(box) + 1;
                }
            }

            pieces.Add(new Piece(new PieceName(name), form.Pose, form.Size, prefab, material));
        }

        return pieces.MoveToImmutable();
    }

    private sealed class Hold(GrowthCalculator owner) : IDisposable
    {
        private int _isOver;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _isOver, 1) == 0)
            {
                lock (owner._gate)
                {
                    owner._holds--;
                }
            }
        }
    }

    private sealed class Calculation(GrowthCalculator owner, RunLimits limits, Func<CancellationToken, IGrowingSimulation> prepare, Action<ImmutableArray<Piece>, double>? show, CancellationToken stopping) : IGrowing
    {
        private static readonly TimeSpan LookEvery = TimeSpan.FromMilliseconds(50);

        private readonly CancellationTokenSource _cancel = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private GrowthResult? _grown;
        private Exception? _problem;
        private double _progress;
        private TimeSpan _shown;
        private IGrowingSimulation? _simulation;
        private ScriptException? _slow;
        private long _tickStarted = -1;

        public IBackgroundWork Work
        {
            get;
            set;
        } = null!;

        public GrowthResult? Result
        {
            get;
            private set;
        }

        public string Running => Volatile.Read(ref _simulation)?.Running ?? "";

        public void Cancel()
        {
            _cancel.Cancel();
        }

        public bool WaitForEnd(TimeSpan patience)
        {
            return Work.Wait(patience);
        }

        /// <summary>In the background: one step of the script.</summary>
        public bool Step()
        {
            try
            {
                if (_simulation == null)
                {
                    Volatile.Write(ref _simulation, prepare(_cancel.Token));
                    _shown = _clock.Elapsed;
                    return true;
                }

                if (_simulation.Next != null)
                {
                    Tick(_simulation);
                    return true;
                }

                var same = new Dictionary<string, int>(StringComparer.Ordinal);
                var pieces = Name(_simulation.Pieces, same);
                _grown = new GrowthResult(pieces, [.. same.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => new ScriptProblem(pair.Key,
                    $"{pair.Value} of its pieces have the same name as another one. They get numbers, and what is changed by hand can jump to another piece when a setting changes.",
                    "Call the function that makes them by another name in each place, or use \"called\" of the loop.", false))])
                {
                    Asked = [.. _simulation.Asked]
                };
            }
            catch (Exception exception)
            {
                // Everything a box throws is a ScriptException by now, with nothing in it that belongs to its module.
                _problem = exception;
            }

            Volatile.Write(ref _simulation, null);
            return false;
        }

        /// <summary>For whoever asked for it.</summary>
        public bool GoOn()
        {
            if (!Work.Wait(LookEvery))
            {
                var started = Volatile.Read(ref _tickStarted);
                var spent = started < 0 ? 0 : (_clock.ElapsedMilliseconds - started) / 1000.0;
                if (spent <= Math.Min(limits.SecondsPerTick, limits.SecondsToGrow))
                {
                    return true;
                }

                if (_slow != null)
                {
                    throw _slow; // The box does not come back. Nothing of what it does can get here any more.
                }

                _slow = new ScriptException(Running, string.Create(CultureInfo.InvariantCulture, $"One step took longer than {Math.Min(limits.SecondsPerTick, limits.SecondsToGrow)} seconds."),
                    RunLimits.Hint);
                _cancel.Cancel();
                if (!Work.Wait(TimeSpan.FromSeconds(1)))
                {
                    return true;
                }
            }

            Result = (_slow ?? _problem) switch
            {
                null => _grown!,
                ScriptException exception => throw new ScriptException(exception.Box, exception.Message, exception.Hint),
                LevelEditException exception => throw new LevelEditException(exception.Code, exception.Message, exception.Hint),
                OperationCanceledException => throw new OperationCanceledException(stopping),
                var exception => throw new ScriptException("", $"{exception.GetType().Name}: {exception.Message}", "This is a fault in the engine.")
            };
            return false;
        }

        public void Dispose()
        {
            _cancel.Cancel();
            lock (owner._gate)
            {
                owner._running.Remove(this);
            }
        }

        private void Tick(IGrowingSimulation simulation)
        {
            _cancel.Token.ThrowIfCancellationRequested();
            if (simulation.Ticks >= limits.StepsToGrow)
            {
                throw new ScriptException(simulation.Fullest ?? "", $"It was not fully grown after {limits.StepsToGrow} steps.",
                    "Something goes around in a circle without end. Let it stop after some rounds, for example with \"calculate\" and \"if\".");
            }

            if (_clock.Elapsed.TotalSeconds > limits.SecondsToGrow)
            {
                throw new ScriptException(simulation.Fullest ?? "", string.Create(CultureInfo.InvariantCulture, $"It was not fully grown after {limits.SecondsToGrow} seconds."),
                    $"Let it stop earlier. {RunLimits.Hint}");
            }

            Volatile.Write(ref _tickStarted, _clock.ElapsedMilliseconds);
            simulation.Tick();
            Volatile.Write(ref _tickStarted, -1);
            if (show != null && _clock.Elapsed - _shown > ShowEvery && simulation.Next != null)
            {
                _progress = Math.Max(_progress, simulation.Pieces.Count / (double)Math.Max(1, simulation.Pieces.Count + 2 * simulation.WaitingThings));
                show(Name(simulation.Pieces, null), Math.Min(_progress, 0.99));
                _shown = _clock.Elapsed;
            }
        }
    }
}
