//
// Simulation.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using Fluint.Layer.Flows;
using Fluint.Layer.Levels;

namespace Fluint.Flows.Engine;

/// <summary>A flow in motion: the objects, the grid, the time and what waits, and how one moment follows from the one before.</summary>
/// <remarks>
///     <para>
///         <b>Why the number of cores does not matter.</b> What arrives at a box is cut into parts of a fixed size. Every part
///         only reads the old state and writes into a <see cref="PartResult" /> of its own. When all are done, the results are
///         put together in the order of the parts and not in the order in which they were finished. Chance is calculated, and
///         where two want different things the seed decides.
///     </para>
///     <para>It is used by one thread at a time; the scheduler brings the others in.</para>
/// </remarks>
internal sealed class Simulation
{
    // Small enough that everything that belongs to a part stays in the cache of a core, large enough that calling a box for it
    // costs nothing. Blocks have more to them, and boxes do more with each.
    private const int CellsPerPart = 4096;
    private const int BlocksPerPart = 256;

    // Nanoseconds. Waking another core takes some millionths of a second, and longer on a busy computer. Below this it is faster to do it alone.
    private const double WorthSharing = 250_000;

    private readonly int _cores;
    private readonly List<PartResult> _results = [];
    private readonly IFlowScheduler _scheduler;
    private readonly List<Scratch> _scratch = [];
    private readonly Lock _statistics = new();
    private readonly HashSet<string> _starting = new(StringComparer.Ordinal);

    private FlowPlan? _plan;
    private List<FlowBatch>[][] _arrived = [];
    private bool[] _called = [];
    private long _lastBeat = -1;
    private PlanNames? _names;
    private long[] _portCounts = [];
    private volatile bool _isFinishing;
    private int _resultsUsed;
    private int _scratchUsed;
    private Waiting _waiting = new();
    private Worker[] _workers = [];

    private Dictionary<string, long> _boxTicks = [];
    private Dictionary<(string From, string To), long> _oldTotals = [];
    private long[] _wireLast = [];
    private long[] _wireTotals = [];
    private double[] _wireValues = [];
    private List<SpaceForm>?[] _wireForms = [];

    public Simulation(World world, IFlowGridStore? grid, ulong seed, FlowLimits limits, IFlowScheduler scheduler, int cores, CancellationToken stopping)
    {
        World = world;
        Grid = grid;
        Seed = seed;
        Limits = limits;
        Stopping = stopping;
        _scheduler = scheduler;
        _cores = cores;
    }

    public World World
    {
        get;
    }

    public IFlowGridStore? Grid
    {
        get;
        set;
    }

    public ulong Seed
    {
        get;
    }

    /// <summary>What a living object grows from, or null when the flow runs on a level.</summary>
    public GrownFrom? GrownFrom
    {
        get;
        init;
    }

    /// <summary>What a living object grows on, or null.</summary>
    public ISurface? On
    {
        get;
        init;
    }

    /// <summary>What boxes wanted to know about it, from all threads, by the exact numbers of the question.</summary>
    public ConcurrentDictionary<(float, float, float, float, float, float), SurfaceQuestion> Asked
    {
        get;
    } = [];

    /// <summary>What has grown, in an order that does not depend on the number of cores.</summary>
    public List<GrownPiece> Pieces
    {
        get;
    } = [];

    /// <summary>The box that most of what waits comes from, or null.</summary>
    public string? Fullest => _waiting.Fullest(_plan!);

    public FlowLimits Limits
    {
        get;
    }

    public CancellationToken Stopping
    {
        get;
    }

    /// <summary>The moment that is calculated, or was last.</summary>
    public long Now
    {
        get;
        private set;
    }

    public long Ticks
    {
        get;
        private set;
    }

    /// <summary>Whether the results are being put together. That never hangs and must not be interrupted.</summary>
    public bool IsFinishing => _isFinishing;

    /// <summary>A box that is running right now, or null. For a message when one does not come back.</summary>
    public string? Running => _workers.Select(worker => worker.Current).FirstOrDefault(name => name != null);

    public long WaitingThings => _waiting.Count;

    public FlowPlan? Plan => _plan;

    /// <summary>The next moment in which something happens, or null when nothing ever will.</summary>
    public long? Next
    {
        get
        {
            var next = _waiting.Next;
            if (_plan!.HasBeat && NextBeat() is var beat && !(next < beat))
            {
                next = beat;
            }

            return next ?? (_starting.Count == 0 ? null : Ticks == 0 ? 0 : Now + 1);
        }
    }

    /// <summary>Goes on by other rules. Everything that belongs to the run stays.</summary>
    /// <param name="plan">The new ones, or null to let go of the old ones for a while.</param>
    public void Use(FlowPlan? plan)
    {
        Remember();
        _results.Clear();
        if (plan == null)
        {
            // Everything in here knows boxes, and those may belong to a module that is about to leave.
            _plan = null;
            _workers = [];
            return;
        }

        // A box that is new starts like all the others did in the first moment.
        var known = _names?.Nodes.Except(_starting).ToHashSet() ?? [];
        _starting.Clear();
        _starting.UnionWith(plan.Nodes.Where(node => node.RunsAtStart && !known.Contains(node.Name)).Select(node => node.Name));
        _waiting = _names == null ? _waiting : _waiting.MoveTo(_names, plan);
        _names = PlanNames.Of(plan);
        _plan = plan;
        _workers = [.. Enumerable.Range(0, _cores).Select(_ => new Worker(this, plan))];
        _arrived = [.. plan.Nodes.Select(node => node.InputKinds.Select(_ => new List<FlowBatch>()).ToArray())];
        _called = new bool[plan.Nodes.Length];
        _portCounts = new long[plan.Ports.Length];
        lock (_statistics)
        {
            _wireLast = new long[plan.Wires.Length];
            _wireValues = new double[plan.Wires.Length];
            _wireForms = new List<SpaceForm>?[plan.Wires.Length];
            Array.Fill(_wireValues, double.NaN);
            _wireTotals = [.. plan.Wires.Select(wire => _oldTotals.GetValueOrDefault((wire.From.Label, wire.Target)))];
        }
    }

    /// <summary>Calculates the next moment. When this throws, the state is as it was after the one before.</summary>
    public void Tick()
    {
        var plan = _plan!;
        var now = Next!.Value;
        var isBeat = plan.HasBeat && NextBeat() == now;
        Now = now;
        Start(plan, isBeat, now);
        foreach (var stage in plan.Stages)
        {
            if (stage.Parallel.Length > 0)
            {
                RunTogether(stage);
            }

            foreach (var node in stage.Whole)
            {
                RunWhole(node);
            }
        }

        _isFinishing = true;
        try
        {
            Finish(now);
        }
        finally
        {
            _isFinishing = false;
        }

        _lastBeat = isBeat ? now : _lastBeat;
        Ticks++;
    }

    public IReadOnlyList<FlowWireStatus> Wires()
    {
        lock (_statistics)
        {
            return _plan is not { } plan || _wireLast.Length != plan.Wires.Length
                ? [.. _oldTotals.Select(wire => new FlowWireStatus(wire.Key.From, wire.Key.To, 0, wire.Value))]
                : [.. plan.Wires.Select((wire, index) => new FlowWireStatus(wire.From.Label, wire.Target, _wireLast[index], _wireTotals[index]) 
                {
                    Value = double.IsNaN(_wireValues[index]) ? null : _wireValues[index], Forms = _wireForms[index]?.ToArray()
                })];
        }
    }

    public IReadOnlyList<FlowBoxStatus> Boxes()
    {
        lock (_statistics)
        {
            return [.. _boxTicks.OrderBy(box => box.Key, StringComparer.Ordinal).Select(box => new FlowBoxStatus(box.Key, Math.Round(box.Value * 1000.0 / Stopwatch.Frequency, 3)))];
        }
    }

    public string Fingerprint()
    {
        var print = Dice.Mix(Dice.Mix(Seed, (ulong)Now), (ulong)Ticks);
        print = _waiting.AddTo(World.AddTo(print));
        for (var layer = 0; layer < (Grid?.Info.Layers.Length ?? 0); layer++)
        {
            print = Dice.Mix(print, BitConverter.ToUInt64(SHA256.HashData(Grid!.Save(layer))));
        }

        return print.ToString("x16", CultureInfo.InvariantCulture);
    }

    private long NextBeat()
    {
        if (_lastBeat < 0 && Ticks == 0)
        {
            return 0;
        }

        // Counted from the last one, so that a new time between beats counts at once and never leads into the past.
        var (last, beat) = (Math.Max(_lastBeat, 0), _plan!.Beat);
        return last + beat > Now ? last + beat : last + ((Now - last) / beat + 1) * beat;
    }

    private void Remember()
    {
        lock (_statistics)
        {
            if (_plan is { } plan && _wireTotals.Length == plan.Wires.Length)
            {
                _oldTotals = plan.Wires.GroupBy(wire => (wire.From.Label, wire.Target)).ToDictionary(group => group.Key, group => _wireTotals[group.First().Index]);
            }
        }
    }

    /// <summary>Gives every box what arrived for it from earlier moments, and marks those that are called without that.</summary>
    private void Start(FlowPlan plan, bool isBeat, long now)
    {
        _resultsUsed = 0;
        _scratchUsed = 0;
        Array.Clear(_portCounts);
        foreach (var node in plan.Nodes)
        {
            _called[node.Index] = (isBeat && node.RunsOnBeat) || (node.RunsAtStart && _starting.Contains(node.Name));
            foreach (var input in _arrived[node.Index])
            {
                input.Clear();
            }
        }

        if (_waiting.Take(now) is not { } moment)
        {
            return;
        }

        foreach (var node in moment.Wakes)
        {
            _called[node] = true;
        }

        for (var i = 0; i < moment.Ports.Length; i++)
        {
            if (moment.Ports[i] is { Count: > 0 } output)
            {
                Deliver(plan.Ports[i], output.Kind == FlowKind.Block ? WhereTheyAre(output.Look()) : output.Look());
            }
        }

        _waiting.Return(moment);
    }

    /// <summary>Blocks that were on their way: some have been moved meanwhile, and some are gone.</summary>
    private FlowBatch WhereTheyAre(in FlowBatch blocks)
    {
        var output = Rent(FlowKind.Block);
        for (var i = 0; i < blocks.Count; i++)
        {
            if (World.Find(blocks.IdOf(i)) is { } item)
            {
                output.Send(item.Number, blocks.Values[i], item.Pose);
            }
        }

        return output.Look();
    }

    /// <summary>Puts things into the inputs that a port leads to.</summary>
    private void Deliver(PlanPort port, in FlowBatch things)
    {
        if (things.Count == 0)
        {
            return;
        }

        foreach (var wire in port.Wires)
        {
            if (wire.IsDirect)
            {
                continue;
            }

            if (port.IsLater)
            {
                _workers[0].Count(wire.Index, things);
            }

            var kind = wire.To.InputKinds[wire.Input];
            _arrived[wire.To.Index][wire.Input].Add(things.Kind == FlowKind.Cell && kind == FlowKind.Place ? ToPlaces(things, Rent(FlowKind.Place)) : things.As(kind == FlowKind.Any ? things.Kind : kind));
        }
    }

    private FlowBatch ToPlaces(in FlowBatch cells, FlowOutput places)
    {
        var info = Grid!.Info;
        var values = cells.Values;
        for (var i = 0; i < cells.Count; i++)
        {
            var cell = cells.IdOf(i);
            places.Send(cell, values.IsEmpty ? 0 : values[i], info.PoseOf(cell));
        }

        return places.Look();
    }

    private bool IsCalled(PlanNode node)
    {
        if (_called[node.Index])
        {
            return true;
        }

        for (var i = 0; i < node.InputKinds.Length; i++)
        {
            if (node.Type.Inputs[i].When && _arrived[node.Index][i].Count > 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>What an input holds that gets everything.</summary>
    private FlowBatch Everything(FlowKind kind)
    {
        return kind == FlowKind.Cell ? new FlowBatch(FlowKind.Cell, 0, (int)Grid!.Info.CellCount) : World.All();
    }

    // ---------------------------------------------------------------------------------------------------------
    // Boxes that look at one thing at a time
    // ---------------------------------------------------------------------------------------------------------

    private void RunTogether(PlanStage stage)
    {
        var parts = new List<Part>();
        foreach (var node in stage.Parallel)
        {
            AddParts(node, parts);
        }

        if (parts.Count == 0)
        {
            return;
        }

        var first = _resultsUsed;
        for (var i = 0; i < parts.Count; i++)
        {
            NextResult();
        }

        var things = parts.Sum(part => (long)Math.Max(1, part.Things.Count));
        var expected = things * stage.Cost;
        var cores = expected < WorthSharing ? 1 : (int)Math.Min(_cores, 1 + expected / (WorthSharing / 2));
        var before = _workers.Sum(worker => worker.Busy);
        _scheduler.Run(parts.Count, cores, (index, worker) =>
        {
            Stopping.ThrowIfCancellationRequested();
            var part = parts[index];
            _workers[worker].Run(part.Node, part.Input, part.Things, _results[first + index]);
        });

        var spent = (_workers.Sum(worker => worker.Busy) - before) * 1e9 / Stopwatch.Frequency;
        stage.Cost = stage.Cost * 0.7 + spent / things * 0.3;
        foreach (var port in stage.Parallel.SelectMany(node => node.Outputs).Where(port => port.IsCollected))
        {
            for (var i = first; i < _resultsUsed; i++)
            {
                if (_results[i].Ports.TryGetValue(port.Index, out var output))
                {
                    Deliver(port, output.Look());
                }
            }
        }
    }

    private void AddParts(PlanNode node, List<Part> parts)
    {
        var isCalled = IsCalled(node);
        var hasEverything = false;
        for (var input = 0; input < node.InputKinds.Length; input++)
        {
            var port = node.Type.Inputs[input];
            if (port.Everything)
            {
                hasEverything = true;
                if (isCalled)
                {
                    Cut(node, input, [Everything(node.InputKinds[input])], parts);
                }
            }
            else if (!port.When)
            {
                Cut(node, input, _arrived[node.Index][input], parts);
            }
        }

        if (isCalled && !hasEverything)
        {
            parts.Add(new Part(node, -1, default));
        }
    }

    /// <summary>Cuts what arrived into parts. Crumbs are put together, so that thousands of them do not become thousands of calls.</summary>
    private void Cut(PlanNode node, int input, List<FlowBatch> batches, List<Part> parts)
    {
        var size = node.InputKinds[input] is FlowKind.Block or FlowKind.Place or FlowKind.Space ? BlocksPerPart : CellsPerPart;
        FlowOutput? crumbs = null;
        foreach (var batch in batches)
        {
            if (batch.Count >= size || batches.Count == 1)
            {
                Flush();
                for (var start = 0; start < batch.Count; start += size)
                {
                    parts.Add(new Part(node, input, batch.Slice(start, Math.Min(size, batch.Count - start))));
                }

                continue;
            }

            crumbs ??= Rent(batch.Kind);
            crumbs.SendAll(batch);
            if (crumbs.Count >= size)
            {
                Flush();
            }
        }

        Flush();

        void Flush()
        {
            if (crumbs is { Count: > 0 })
            {
                parts.Add(new Part(node, input, crumbs.Look()));
                crumbs = null;
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Boxes that need everything at once
    // ---------------------------------------------------------------------------------------------------------

    private void RunWhole(PlanNode node)
    {
        Stopping.ThrowIfCancellationRequested();
        var inputs = new FlowBatch[node.InputKinds.Length];
        var isCalled = IsCalled(node);
        for (var input = 0; input < inputs.Length; input++)
        {
            isCalled |= _arrived[node.Index][input].Count > 0;
        }

        if (!isCalled)
        {
            return;
        }

        for (var input = 0; input < inputs.Length; input++)
        {
            inputs[input] = node.Type.Inputs[input].Everything ? Everything(node.InputKinds[input]) : Join(_arrived[node.Index][input], node.InputKinds[input]);
        }

        var result = NextResult();
        _workers[0].RunWhole(node, inputs, result);
        foreach (var port in node.Outputs)
        {
            if (result.Ports.TryGetValue(port.Index, out var output))
            {
                Deliver(port, output.Look());
            }
        }
    }

    private FlowBatch Join(List<FlowBatch> batches, FlowKind kind)
    {
        if (batches.Count <= 1)
        {
            return batches.Count == 0 ? new FlowBatch(kind, 0, 0) : batches[0];
        }

        var joined = Rent(batches[0].Kind);
        foreach (var batch in batches)
        {
            joined.SendAll(batch);
        }

        return joined.Look();
    }

    // ---------------------------------------------------------------------------------------------------------
    // The end of the moment
    // ---------------------------------------------------------------------------------------------------------

    private void Finish(long now)
    {
        var results = _results.GetRange(0, _resultsUsed);
        var seed = Dice.Mix(Dice.Mix(Seed, (ulong)now), 0x7153);
        var requests = results.Sum(result => (long)result.Requests.Count);
        var later = results.Sum(result => (long)result.Later.Count);
        if (requests > Limits.WaitingThings || _waiting.Count + later > Limits.WaitingThings)
        {
            var most = results.SelectMany(result => result.Requests.Select(request => request.Node.Name).Concat(result.Later.Select(thing => _plan!.Ports[thing.Port].Node.Name)))
                .GroupBy(name => name).MaxBy(group => group.Count())!.Key;
            throw new FlowException(most, $"More than {Limits.WaitingThings} things would wait for a later moment or for a change.", "The limit is in the settings of flows.");
        }

        if (Pieces.Count + results.Sum(result => (long)result.Pieces.Count) > Limits.Pieces)
        {
            var most = results.SelectMany(result => result.Pieces).GroupBy(piece => piece.Node.Name).MaxBy(group => group.Count())!.Key;
            throw new FlowException(most, $"It would grow more than {Limits.Pieces} pieces.", "Let it split less often or stop earlier. The limit is in the settings of flows.");
        }

        // Everything that can fail comes first.
        var decision = World.Decide([.. results.SelectMany(result => result.Requests)], seed, Limits.MadeObjects);
        Stopping.ThrowIfCancellationRequested();
        for (var layer = 0; layer < (Grid?.Info.Layers.Length ?? 0); layer++)
        {
            var writes = new List<FlowBatch>();
            foreach (var result in results)
            {
                if (result.Layers.TryGetValue(layer, out var output) && output.Count > 0)
                {
                    writes.Add(output.Look());
                }
            }

            Grid!.Write(layer, writes, Dice.Mix(seed, (ulong)layer), Share);
        }

        World.Apply(decision);
        foreach (var result in results)
        {
            foreach (var thing in result.Later)
            {
                _waiting.Add(now + thing.After, _plan!.Ports[thing.Port], thing.Id, thing.Value, thing.Pose, thing.Form);
            }

            foreach (var (node, after) in result.Wakes)
            {
                _waiting.Wake(now + after, node);
            }

            Pieces.AddRange(result.Pieces);
            result.Clear();
        }

        _starting.Clear();
        lock (_statistics)
        {
            Array.Clear(_wireLast);
            foreach (var worker in _workers)
            {
                worker.Report(_wireLast, _wireValues, _wireForms, _boxTicks);
            }

            for (var i = 0; i < _wireLast.Length; i++)
            {
                _wireTotals[i] += _wireLast[i];
            }
        }
    }

    private void Share(int parts, Action<int, int> work)
    {
        _scheduler.Run(parts, parts < 4 ? 1 : _cores, work);
    }

    private PartResult NextResult()
    {
        if (_resultsUsed == _results.Count)
        {
            _results.Add(new PartResult());
        }

        var result = _results[_resultsUsed++];
        result.Clear(); // The last tick may have been given up in the middle.
        return result;
    }

    private FlowOutput Rent(FlowKind kind)
    {
        var index = _scratchUsed;
        while (index < _scratch.Count && _scratch[index].Kind != kind)
        {
            index++;
        }

        if (index == _scratch.Count)
        {
            _scratch.Add(new Scratch(kind, new FlowOutput("a wire", kind, Limits.ThingsPerWire)));
        }

        (_scratch[index], _scratch[_scratchUsed]) = (_scratch[_scratchUsed], _scratch[index]);
        var output = _scratch[_scratchUsed++].Output;
        output.Clear();
        return output;
    }

    /// <summary>Counts what is kept for later stages. All cores together may not go over the limit.</summary>
    private void CountCollected(PlanPort port, int count)
    {
        if (Interlocked.Add(ref _portCounts[port.Index], count) > Limits.ThingsPerWire)
        {
            throw new FlowException(port.Node.Name, $"More than {Limits.ThingsPerWire} things are on the wire from {port.Label}.",
                "The limit is in the settings of flows.");
        }
    }

    /// <summary>The first ones, as many as can be told apart on a small picture.</summary>
    private static void Keep(ref List<SpaceForm>? kept, ReadOnlySpan<SpaceForm> forms)
    {
        const int Most = 64;
        if (forms.IsEmpty || kept?.Count >= Most)
        {
            return;
        }

        kept ??= [];
        kept.AddRange(forms[..Math.Min(forms.Length, Most - kept.Count)]);
    }

    private readonly record struct Part(PlanNode Node, int Input, FlowBatch Things);

    private readonly record struct Scratch(FlowKind Kind, FlowOutput Output);

    /// <summary>What one core needs for itself, so that no two ever wait for each other.</summary>
    private sealed class Worker(Simulation run, FlowPlan plan)
    {
        private readonly FlowCall?[] _calls = new FlowCall?[plan.Nodes.Length];
        private readonly FlowOutput?[] _places = new FlowOutput?[plan.Wires.Length];

        /// <summary>How long it has been in boxes, as counted by <see cref="Stopwatch" />.</summary>
        public long Busy
        {
            get;
            private set;
        }

        /// <summary>The box it is in, to know which one hangs.</summary>
        public volatile string? Current;

        private readonly long[] _wireCounts = new long[plan.Wires.Length];

        // Only to look at, so one value is enough and no other core has to be asked.
        private readonly double[] _wireValues = new double[plan.Wires.Length];

        // What grows is small and grows once. A run goes on for hours, and what it does is seen in the level.
        private readonly List<SpaceForm>?[]? _wireForms = run.GrownFrom == null ? null : new List<SpaceForm>?[plan.Wires.Length];

        public void Count(int wire, in FlowBatch things)
        {
            _wireCounts[wire] += things.Count;
            _wireValues[wire] = things.Values.IsEmpty ? double.NaN : things.Values[^1];
            if (_wireForms != null)
            {
                Keep(ref _wireForms[wire], things.Forms);
            }
        }

        /// <summary>Calls a box with a part of what arrived, and then every box behind it that can go on with what came out.</summary>
        public void Run(PlanNode node, int input, in FlowBatch things, PartResult result)
        {
            var call = CallOf(node);
            call.Begin(result, input, things);
            Call(node, call);
            for (var i = 0; i < node.Outputs.Length; i++)
            {
                var (port, output) = (node.Outputs[i], call.Outputs[i]);
                if (output.Count == 0)
                {
                    continue;
                }

                var sent = output.Look();
                foreach (var wire in port.Wires)
                {
                    Count(wire.Index, sent);
                    if (wire.IsDirect)
                    {
                        Run(wire.To, wire.Input, Fit(wire, sent), result);
                    }
                }

                Collect(port, sent, result);
                output.Clear();
            }
        }

        public void RunWhole(PlanNode node, FlowBatch[] inputs, PartResult result)
        {
            var call = CallOf(node);
            call.Begin(result, inputs);
            Call(node, call);
            for (var i = 0; i < node.Outputs.Length; i++)
            {
                if (call.Outputs[i].Count > 0)
                {
                    foreach (var wire in node.Outputs[i].Wires)
                    {
                        Count(wire.Index, call.Outputs[i].Look());
                    }

                    Collect(node.Outputs[i], call.Outputs[i].Look(), result);
                    call.Outputs[i].Clear();
                }
            }
        }

        /// <summary>Adds up what was counted and starts again at zero.</summary>
        public void Report(long[] wires, double[] values, List<SpaceForm>?[] forms, Dictionary<string, long> boxes)
        {
            for (var i = 0; i < wires.Length; i++)
            {
                wires[i] += _wireCounts[i];
                values[i] = _wireCounts[i] > 0 ? _wireValues[i] : values[i];
                if (_wireForms?[i] is { } kept)
                {
                    Keep(ref forms[i], CollectionsMarshal.AsSpan(kept));
                    kept.Clear();
                }
            }

            Array.Clear(_wireCounts);
            for (var i = 0; i < _calls.Length; i++)
            {
                if (_calls[i] is { Ticks: > 0 } call)
                {
                    boxes[plan.Nodes[i].Name] = boxes.GetValueOrDefault(plan.Nodes[i].Name) + call.Ticks;
                    call.Ticks = 0;
                }
            }
        }

        private FlowCall CallOf(PlanNode node)
        {
            return _calls[node.Index] ??= new FlowCall(run, node);
        }

        private void Call(PlanNode node, FlowCall call)
        {
            var before = Stopwatch.GetTimestamp();
            Current = node.Name;
            try
            {
                node.Type.Node.Run(call);
            }
            catch (OperationCanceledException) when (run.Stopping.IsCancellationRequested)
            {
                throw;
            }
            catch (FlowException exception)
            {
                throw new FlowException(node.Name, exception.Message, exception.Hint);
            }
            catch (Exception exception)
            {
                // Only the text. The exception itself knows the code of the box and would keep its module in memory.
                throw new FlowException(node.Name, $"{exception.GetType().Name}: {exception.Message}", $"This is a fault in the box \"{node.Type.Info.Name}\".");
            }

            var spent = Stopwatch.GetTimestamp() - before;
            Busy += spent;
            call.Ticks += spent;
            Current = null;
        }

        private FlowBatch Fit(PlanWire wire, in FlowBatch things)
        {
            var kind = wire.To.InputKinds[wire.Input];
            if (things.Kind != FlowKind.Cell || kind != FlowKind.Place)
            {
                return things.As(kind == FlowKind.Any ? things.Kind : kind);
            }

            var places = _places[wire.Index] ??= new FlowOutput(wire.From.Label, FlowKind.Place, int.MaxValue);
            places.Clear();
            return run.ToPlaces(things, places);
        }

        private void Collect(PlanPort port, in FlowBatch things, PartResult result)
        {
            if (!port.IsCollected)
            {
                return;
            }

            run.CountCollected(port, things.Count);
            if (!result.Ports.TryGetValue(port.Index, out var output))
            {
                result.Ports.Add(port.Index, output = new FlowOutput(port.Label, port.Kind, run.Limits.ThingsPerWire));
            }

            output.SendAll(things);
        }
    }
}
