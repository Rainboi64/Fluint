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
using Fluint.Layer.VirtualFileSystem;

namespace Fluint.Scripts.Playing;

/// <summary>Runs a <see cref="Simulation" /> without objects until nothing happens any more, and gives back what has grown.</summary>
public sealed class GrowthCalculator(ModulePacket packet, IFlowFormat format, ICellGridFactory grids, ICoreScheduler scheduler, IVirtualFileSystem? project = null,
    IConfigurationManager? configuration = null, IScriptGrowth? scripts = null) : IGrowthCalculator, IModuleUser, IDisposable
{
    private static readonly TimeSpan ShowEvery = TimeSpan.FromMilliseconds(200);

    private readonly FlowFinder _flows = new(packet, format, project, configuration);
    private readonly Lock _gate = new();
    private readonly HashSet<Calculation> _running = [];
    private int _holds;

    public string FingerprintOf(string path)
    {
        if (ScriptFiles.IsScript(path))
        {
            return Scripts.FingerprintOf(path);
        }

        var types = _flows.Types;
        var seen = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var waiting = new Queue<string>([path]);
        while (waiting.TryDequeue(out var next))
        {
            if (seen.ContainsKey(next))
            {
                continue;
            }

            var flow = _flows.Load(next);
            seen.Add(next, Convert.ToHexString(SHA256.HashData(format.Write(flow))));
            foreach (var box in flow.Boxes)
            {
                if (box.IsFlow)
                {
                    waiting.Enqueue(box.Node);
                }
                else
                {
                    // A new version of a module has another id, also when only the inside of a method was changed.
                    seen[box.Node] = types.GetValueOrDefault(box.Node)?.Node.GetType() is { } type ? $"{type.FullName} {type.Module.ModuleVersionId}" : "";
                }
            }
        }

        var all = string.Join('\n', seen.Select(pair => $"{pair.Key} {pair.Value}"));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(all)))[..16];
    }

    public PropertyMap SettingsOf(string path)
    {
        return ScriptFiles.IsScript(path) ? Scripts.SettingsOf(path) : _flows.Load(path).Settings;
    }

    public ImmutableArray<StrokeKind> TakesOf(string path)
    {
        if (ScriptFiles.IsScript(path))
        {
            return Scripts.TakesOf(path);
        }

        var takes = _flows.Load(path).Takes;
        return takes.Length > 0 ? takes : [StrokeKind.Point];
    }

    public GrowthResult Grow(GrowthStart start, Action<ImmutableArray<Piece>, double>? show, CancellationToken stopping)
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
            var limits = _flows.LimitsOf(start.Limits);

            // A thread of its own: boxes in boxes need a large stack, and one that hangs must not hold up whoever waits for it.
            new Thread(() => calculation.Run(limits, () => Prepare(start, limits, calculation.Token)), CoreScheduler.StackSize) { IsBackground = true, Name = "Growth" }.Start();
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

    private IScriptGrowth Scripts => scripts ?? throw new LevelEditException("not_loaded", $"This needs {nameof(IScriptGrowth)}, which no loaded module provides.");

    private IGrowingSimulation Prepare(GrowthStart start, RunLimits limits, CancellationToken stopping)
    {
        if (start.Script != null || ScriptFiles.IsScript(start.Path))
        {
            return Scripts.Prepare(start, limits, stopping);
        }

        var flow = start.Flow ?? _flows.Load(start.Path);
        // Settings that the flow does not have any more are left alone: somebody may be in the middle of changing it.
        flow = flow with { Settings = start.Settings.Where(setting => flow.Settings[setting.Key] != null).Aggregate(flow.Settings, (map, setting) => map.With(setting.Key, setting.Value)) };
        CheckTakes(start, flow.Takes);
        var plan = _flows.Compile(start.Path.Length == 0 ? null : start.Path, flow, limits, [], out var problems) ?? throw ScriptProblem.ToException("flow", start.Path, problems);
        if (plan.Grows == null)
        {
            throw new LevelEditException("flow_grows_nothing", $"\"{start.Path}\" has no box that makes a piece of a living object, such as \"piece\".", "Start it on the level with flow-start instead.");
        }

        if (plan.Nodes.FirstOrDefault(node => node.RunsOnBeat) is { } beat)
        {
            throw new ScriptException(beat.Name, "It is called on every beat of a clock, so the object would never be fully grown.", "Give it a wire that says when.");
        }

        var simulation = new Simulation(new World([], []).For(1), plan.Flow.Grid is { } grid ? grids.Create(grid) : null, SeededDice.Mix(0x47524F57, (ulong)start.Seed), limits, scheduler,
            limits.CoresFor(start.Cores), stopping) { GrownFrom = start.From, On = new GrowthSurface(start.On, stopping) };
        simulation.Use(plan);
        return simulation;
    }

    private static void CheckTakes(GrowthStart start, ImmutableArray<StrokeKind> takes)
    {
        var kind = start.From.Kind;
        // An area does not mind that it also has a height.
        if (takes.Length > 0 && !takes.Contains(kind) && !(kind == StrokeKind.Volume && takes.Contains(StrokeKind.Area)))
        {
            throw new LevelEditException("flow_takes", $"\"{start.Path}\" grows from {string.Join(" or ", takes.Select(NameOf))}, and this is {NameOf(kind)}.",
                "Paint it another way, or use a flow that takes this.");
        }

        static string NameOf(StrokeKind kind)
        {
            return kind switch
            {
                StrokeKind.Point => "a point",
                StrokeKind.Line => "a line",
                StrokeKind.Area => "an area",
                _ => "an area with a height"
            };
        }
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

    private sealed class Calculation(Action<ImmutableArray<Piece>, double>? show, CancellationToken stopping)
    {
        private readonly CancellationTokenSource _cancel = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly ManualResetEventSlim _ended = new();
        private GrowthResult? _grown;
        private Exception? _problem;
        private IGrowingSimulation? _simulation;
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
        public void Run(RunLimits limits, Func<IGrowingSimulation> prepare)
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
                        throw new ScriptException(simulation.Fullest ?? "", $"It was not fully grown after {limits.StepsToGrow} steps.",
                            "Something goes around in a circle without end. Let it stop after some rounds, for example with \"calculate\" and \"if\".");
                    }

                    if (_clock.Elapsed.TotalSeconds > limits.SecondsToGrow)
                    {
                        throw new ScriptException(simulation.Fullest ?? "", string.Create(CultureInfo.InvariantCulture, $"It was not fully grown after {limits.SecondsToGrow} seconds."),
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
                _grown = new GrowthResult(pieces, [.. same.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => new ScriptProblem(pair.Key,
                    $"{pair.Value} of its pieces have the same name as another one. They get numbers, and what is changed by hand can jump to another piece when a setting changes.",
                    "Let the box that sends several spaces give each one a name, for example with Named(\"floor\", 3).", false))])
                {
                    Wires = simulation.Wires(),
                    Asked = [.. simulation.Asked]
                };
            }
            catch (Exception exception)
            {
                // Everything a box throws is a ScriptException by now, with nothing in it that belongs to its module.
                _problem = exception;
            }
            finally
            {
                Volatile.Write(ref _simulation, null);
                _ended.Set();
            }
        }

        /// <summary>On the thread that asked for it.</summary>
        public GrowthResult Wait(RunLimits limits)
        {
            ScriptException? slow = null;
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
                    slow = new ScriptException(Running, string.Create(CultureInfo.InvariantCulture, $"One step took longer than {Math.Min(limits.SecondsPerTick, limits.SecondsToGrow)} seconds."),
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
                ScriptException exception => throw new ScriptException(exception.Box, exception.Message, exception.Hint),
                LevelEditException exception => throw new LevelEditException(exception.Code, exception.Message, exception.Hint),
                OperationCanceledException => throw new OperationCanceledException(stopping),
                var exception => throw new ScriptException("", $"{exception.GetType().Name}: {exception.Message}", "This is a fault in the engine.")
            };
        }
    }
}
