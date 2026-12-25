//
// FlowCalculator.cs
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
using Fluint.Layer.Flows;
using Fluint.Layer.Levels;
using Fluint.Layer.Modularity;
using Fluint.Layer.Scripts;
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Flows.Engine;

/// <summary>Lets a script happen without objects until nothing happens any more, and gives back what has grown.</summary>
public sealed class FlowCalculator(IConfigurationManager? configuration = null, IScriptGrowth? scripts = null) : IFlowCalculator, IModuleUser, IDisposable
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

    public FlowGrown Grow(FlowGrowth start, Action<ImmutableArray<Piece>, double>? show, CancellationToken stopping)
    {
        ArgumentNullException.ThrowIfNull(start);
        var calculation = new Calculation(show, stopping);
        lock (_gate)
        {
            if (_holds > 0)
            {
                throw new OperationCanceledException("A module is being replaced.");
            }

            _running.Add(calculation);
        }

        try
        {
            var limits = FlowLimits.For(start.Limits, configuration);

            // A thread of its own: boxes in boxes need a large stack, and one that hangs must not hold up whoever waits for it.
            new Thread(() => calculation.Run(limits, () => Known(start.Script == null ? start.Path : null).Prepare(start, limits, calculation.Token)), FlowScheduler.StackSize) { IsBackground = true, Name = "Growth" }.Start();
            return calculation.Wait(limits);
        }
        finally
        {
            lock (_gate)
            {
                _running.Remove(calculation);
            }
        }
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

    private sealed class Hold(FlowCalculator owner) : IDisposable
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

    private sealed class Calculation(Action<ImmutableArray<Piece>, double>? show, CancellationToken stopping)
    {
        private readonly CancellationTokenSource _cancel = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly ManualResetEventSlim _ended = new();
        private FlowGrown? _grown;
        private Exception? _problem;
        private IFlowGrowing? _simulation;
        private long _tickStarted = -1;

        public CancellationToken Token => _cancel.Token;

        public string Running => Volatile.Read(ref _simulation)?.Running ?? "";

        public void Cancel()
        {
            _cancel.Cancel();
        }

        public bool WaitForEnd(TimeSpan patience)
        {
            return _ended.Wait(patience > TimeSpan.Zero ? patience : TimeSpan.Zero);
        }

        /// <summary>On the thread that calculates.</summary>
        public void Run(FlowLimits limits, Func<IFlowGrowing> prepare)
        {
            try
            {
                var simulation = prepare();
                Volatile.Write(ref _simulation, simulation);
                var (shown, progress) = (_clock.Elapsed, 0.0);
                while (simulation.Next != null)
                {
                    _cancel.Token.ThrowIfCancellationRequested();
                    if (simulation.Ticks >= limits.StepsToGrow)
                    {
                        throw new FlowException(simulation.Fullest ?? "", $"It was not fully grown after {limits.StepsToGrow} steps.",
                            "Something goes around in a circle without end. Let it stop after some rounds, for example with \"calculate\" and \"if\".");
                    }

                    if (_clock.Elapsed.TotalSeconds > limits.SecondsToGrow)
                    {
                        throw new FlowException(simulation.Fullest ?? "", string.Create(CultureInfo.InvariantCulture, $"It was not fully grown after {limits.SecondsToGrow} seconds."),
                            "Let it stop earlier. The limit is in the settings of flows.");
                    }

                    Volatile.Write(ref _tickStarted, _clock.ElapsedMilliseconds);
                    simulation.Tick();
                    Volatile.Write(ref _tickStarted, -1);
                    if (show != null && _clock.Elapsed - shown > ShowEvery && simulation.Next != null)
                    {
                        progress = Math.Max(progress, simulation.Pieces.Count / (double)Math.Max(1, simulation.Pieces.Count + 2 * simulation.WaitingThings));
                        show(Name(simulation.Pieces, null), Math.Min(progress, 0.99));
                        shown = _clock.Elapsed;
                    }
                }

                var same = new Dictionary<string, int>(StringComparer.Ordinal);
                var pieces = Name(simulation.Pieces, same);
                _grown = new FlowGrown(pieces, [.. same.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => new FlowProblem(pair.Key,
                    $"{pair.Value} of its pieces have the same name as another one. They get numbers, and what is changed by hand can jump to another piece when a setting changes.",
                    "Call the function that makes them by another name in each place, or use \"called\" of the loop.", false))])
                {
                    Wires = simulation.Wires(),
                    Asked = [.. simulation.Asked]
                };
            }
            catch (Exception exception)
            {
                // Everything a box throws is a FlowException by now, with nothing in it that belongs to its module.
                _problem = exception;
            }
            finally
            {
                Volatile.Write(ref _simulation, null);
                _ended.Set();
            }
        }

        /// <summary>On the thread that asked for it.</summary>
        public FlowGrown Wait(FlowLimits limits)
        {
            FlowException? slow = null;
            while (!_ended.Wait(50))
            {
                var started = Volatile.Read(ref _tickStarted);
                var spent = started < 0 ? 0 : (_clock.ElapsedMilliseconds - started) / 1000.0;
                if (spent <= Math.Min(limits.SecondsPerTick, limits.SecondsToGrow))
                {
                    continue;
                }

                if (slow == null)
                {
                    slow = new FlowException(Running, string.Create(CultureInfo.InvariantCulture, $"One step took longer than {Math.Min(limits.SecondsPerTick, limits.SecondsToGrow)} seconds."),
                        "The limit is in the settings of flows.");
                    _cancel.Cancel();
                    _ended.Wait(1000);
                }
                else
                {
                    throw slow; // The box does not come back. Nothing of what it does can get here any more.
                }
            }

            return (slow ?? _problem) switch
            {
                null => _grown!,
                FlowException exception => throw new FlowException(exception.Box, exception.Message, exception.Hint),
                LevelEditException exception => throw new LevelEditException(exception.Code, exception.Message, exception.Hint),
                OperationCanceledException => throw new OperationCanceledException(stopping),
                var exception => throw new FlowException("", $"{exception.GetType().Name}: {exception.Message}", "This is a fault in the engine.")
            };
        }
    }
}
