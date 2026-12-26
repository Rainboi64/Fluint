//
// ScriptSimulation.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Fluint.Layer.Properties;
using Fluint.Layer.Scripts;

namespace Fluint.Scripts.Engine;

/// <summary>A script in motion: its variables, its cells and its time, and how one moment follows from the one before.</summary>
/// <remarks>
///     <b>Why the number of cores does not matter.</b> Events that run once run one after the other. Those for every cell or block
///     are cut into parts of a fixed size. All of them read the old state, and what they want is kept for each part and put
///     together in the order of the parts. A cell that sets itself writes into the new state, where nobody else writes.
/// </remarks>
internal sealed partial class ScriptSimulation(IPlayWorld world, ICellGridStore? grid, ulong seed, PropertyMap settings, RunLimits limits, ICoreScheduler scheduler, int cores, CancellationToken stopping) : IGrowingSimulation
{
    // As large as what ScriptCells counts at once.
    private const int CellsPerPart = 4096;
    private const int BlocksPerPart = 256;

    // Nanoseconds. Below this it is faster to do it alone than to wake others.
    private const double WorthSharing = 250_000;

    // Events that are asked whether something is so, for which it was.
    private readonly HashSet<string> _areSo = new(StringComparer.Ordinal);
    private readonly HashSet<string> _filled = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _last = new(StringComparer.Ordinal);
    private readonly List<(long At, ScriptSignal Signal)> _news = [];
    private readonly List<ScriptPart> _parts = [];
    private readonly List<GrownPiece> _pieces = [];
    private readonly Dictionary<(string Event, string Box), bool> _shown = [];
    private readonly Dictionary<string, long> _spent = new(StringComparer.Ordinal);
    private readonly Lock _statistics = new();
    private object?[] _before = [];
    private List<EventCode> _after = [];
    private List<(string Event, bool IsSo)> _asked = [];
    private Array?[] _cells = [];
    private ScriptFrame?[] _frames = [];
    private List<(EventCode Event, int From, int To)> _due = [];
    private bool _hasVanished;
    private Dictionary<string, Kept> _kept = new(StringComparer.Ordinal);
    private long?[] _next = [];
    private Array?[] _nextCells = [];
    private Array?[] _adds = [];
    private byte[]?[] _marks = [];
    private long _nowBefore;
    private int _partsUsed;
    private readonly HashSet<string> _given = new(StringComparer.Ordinal);
    private int[] _items = [];
    private ScriptProgram? _program;
    private Slot?[] _slots = [];
    private List<int> _written = [];

    public IPlayWorld World => world;

    public ICellGridStore? Grid
    {
        get;
        set;
    } = grid;

    public RunLimits Limits => limits;

    /// <summary>Another one is set when a run goes on after the time for one moment was over.</summary>
    public CancellationToken Stopping
    {
        get;
        set;
    } = stopping;

    /// <summary>What it has around it when it is on an object, or null.</summary>
    public IScriptHome? Home
    {
        get;
        init;
    }

    /// <summary>What it has to do with the values of the level, or null when it has none of them. It is set before the rules.</summary>
    public SharedLinks? Links
    {
        get;
        set;
    }

    /// <summary>What a living thing grows from, or null on a level.</summary>
    public GrownFrom? GrownFrom
    {
        get;
        init;
    }

    public GrowthSurface On
    {
        get;
        init;
    } = new(null, CancellationToken.None);

    /// <summary>Which events happen at all.</summary>
    public Func<CheckedEvent, bool> Happens
    {
        get;
        init;
    } = _ => true;

    public IEnumerable<SurfaceQuestion> Asked => On.Asked;

    public IReadOnlyList<GrownPiece> Pieces => _pieces;

    public string? Fullest => _program?.Events.Where((_, i) => _next[i] != null).Select(one => one.Event.Name).FirstOrDefault();

    public bool IsReady => _program != null;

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

    public long WaitingThings => 0;

    public string? Running => _frames.Where(frame => frame is { IsWorking: true }).Select(frame => frame!.Label).FirstOrDefault();

    public long? Next
    {
        get
        {
            var next = _next.Min();
            foreach (var (at, _) in _news)
            {
                next = next < at ? next : at;
            }

            return _hasVanished && !(next <= Now + 1) ? Now + 1 : next;
        }
    }

    public bool IsListening => _program?.Events.Any(one => one.Event.When == ScriptWhen.Signal) == true;

    public bool HasMore => _after.Count > 0;

    /// <summary>Something has happened.</summary>
    /// <param name="signal">What.</param>
    /// <param name="at">When the script gets to know.</param>
    public void Tell(ScriptSignal signal, long at)
    {
        // Without rules nobody knows yet whether it is for one of its events.
        if (_program?.Events.Any(one => IsFor(one, signal)) != false)
        {
            at += (long)Math.Round(Math.Clamp(signal.After, 0, PlayTime.Longest) * 1e6);
            _news.Add((Ticks == 0 ? Math.Max(at, Now) : Math.Max(at, Now + 1), signal));
        }
    }

    public void Tell(ScriptSignal signal)
    {
        Tell(signal, Now);
    }

    private static bool IsFor(EventCode one, ScriptSignal signal)
    {
        return one.Event.When == ScriptWhen.Signal && one.Event.On == signal.Kind;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Rules
    // ---------------------------------------------------------------------------------------------------------

    public void Use(IPlayProgram? program)
    {
        Remember();
        _program = null;
        _telling = null;
        Tracer?.Clear();
        (_due, _after) = ([], []); // They know the code.
        _frames = [];
        _next = [];
        if (program is not ScriptProgram next)
        {
            return;
        }

        var variables = next.Script.Variables;
        _slots = [.. variables.Select((variable, i) => variable.Per != ScriptPer.Script ? null : variable.IsShared ? Links!.SlotAt(i) : Slot.For(variable.Type, FirstValueOf(variable)))];
        _cells = new Array?[variables.Length];
        _nextCells = new Array?[variables.Length];
        _marks = new byte[]?[variables.Length];
        _adds = new Array?[variables.Length];
        _before = [];
        _frames = new ScriptFrame?[cores];
        foreach (var variable in variables.Where(variable => variable.Layer >= 0 && _filled.Add($"{variable.Name} {variable.Type}")))
        {
            Fill(Grid!.CellsOf(variable.Layer), variable.Default);
        }

        // An event that is new starts like all the others did.
        var events = next.Events.Select(one => one.Event.Name).ToHashSet(StringComparer.Ordinal);
        _areSo.RemoveWhere(name => !events.Contains(name));
        _news.RemoveAll(news => !next.Events.Any(one => IsFor(one, news.Signal)));
        foreach (var gone in _last.Keys.Where(name => !events.Contains(name)).ToList())
        {
            _last.Remove(gone);
        }

        _hasVanished = _shown.Keys.Any(key => !events.Contains(key.Event));
        _program = next;
        _next = [.. next.Events.Select(NextOf)];
        Point();
    }

    /// <summary>Finds what the script points at. Again when the level has changed.</summary>
    public void Point()
    {
        _items = _program is { Script.Items: { Length: > 0 } items } ? [.. items.Select(item => world.Point(item.Id, item.Name))] : [];
    }

    /// <summary>What it points at and is not there.</summary>
    public IEnumerable<CheckedItem> Missing => _program is { } program ? program.Script.Items.Where((_, i) => i < _items.Length && _items[i] < 0) : [];

    /// <summary>What a setting is now, or null when it has none of this name.</summary>
    public object? SettingOf(string name)
    {
        return Find(name) is >= 0 and var i ? _slots[i]!.Boxed : null;
    }

    /// <summary>Another script or somebody else sets it, within its limits.</summary>
    /// <returns>Whether it has a setting that can be this.</returns>
    public bool Give(string name, object value)
    {
        if (Find(name) is not (>= 0 and var i))
        {
            return false;
        }

        var variable = _program!.Script.Variables[i];
        object? fitting = value switch
        {
            double number when variable.Type.IsNumber => ScriptMath.Within(number, variable.Min ?? double.NegativeInfinity, variable.Max ?? double.PositiveInfinity) is var within && variable.Type == ScriptTypes.Whole ? (object)ScriptMath.ToWhole(within) : within,
            _ => value.GetType() == variable.Type.Clr ? value : null
        };
        if (fitting == null)
        {
            return false;
        }

        _slots[i]!.Boxed = fitting;
        _given.Add(name);
        return true;
    }

    private int Find(string name)
    {
        for (var i = 0; i < _slots.Length && _program != null; i++)
        {
            if (_slots[i] != null && _program.Script.Variables[i] is { IsSetting: true } variable && variable.Name == name)
            {
                return i;
            }
        }

        return -1;
    }

    public int ItemAt(int index)
    {
        return _items[index];
    }

    /// <summary>Keeps the variables by their names, for the next rules.</summary>
    private void Remember()
    {
        if (_program is not { } program)
        {
            return;
        }

        _kept = program.Script.Variables.Select((variable, i) => (variable, i)).Where(pair => _slots[pair.i] != null && !pair.variable.IsShared)
            .ToDictionary(pair => pair.variable.Name, pair => new Kept(pair.variable.Type, _slots[pair.i]!.Boxed, pair.variable.IsSet || _given.Contains(pair.variable.Name)), StringComparer.Ordinal);
    }

    private object FirstValueOf(CheckedVariable variable)
    {
        // One that the script has never set follows what is written in it.
        if (_kept.TryGetValue(variable.Name, out var kept) && kept.IsSet && kept.Type == variable.Type)
        {
            return kept.Value;
        }

        if (variable.Type == ScriptTypes.Block && variable.IsSetting)
        {
            return PointedItem.Read(settings[variable.Name]) is { } item && world.Point(item.Id, item.Name, !item.Id.IsNone) is >= 0 and var number ? new ScriptBlock(number) : variable.Default;
        }

        var value = variable.IsSetting && settings[variable.Name] is { } json ? ScriptTypes.Read(variable.Type, json) : null;
        return value switch
        {
            null => variable.Default,
            double number => ScriptMath.Within(number, variable.Min ?? double.NegativeInfinity, variable.Max ?? double.PositiveInfinity),
            int whole => ScriptMath.ToWhole(ScriptMath.Within((double)whole, variable.Min ?? int.MinValue, variable.Max ?? int.MaxValue)),
            _ => value
        };
    }

    private static void Fill(Array cells, object value)
    {
        switch (cells)
        {
            case byte[] small:
                Array.Fill(small, (byte)(value is true ? 1 : 0));
                break;
            case int[] whole:
                Array.Fill(whole, (int)value);
                break;
            case float[] numbers:
                Array.Fill(numbers, ScriptMath.ToCell((double)value));
                break;
        }
    }

    /// <summary>When an event is next, or null for never.</summary>
    private long? NextOf(EventCode one)
    {
        if (!Happens(one.Event))
        {
            return null;
        }

        var frame = FrameOf(0);
        var hasHappened = _last.TryGetValue(one.Event.Name, out var last);
        var clock = new ScriptClock(hasHappened ? PlayTime.ToSeconds(last) : null, PlayTime.ToSeconds(Now), _program!.Script.Beat);
        if (one.Event.When is ScriptWhen.Signal or ScriptWhen.After)
        {
            return null; // Others say when.
        }

        frame.Seed = SeedOf(one);
        var seconds = one.Event.When == ScriptWhen.Change ? clock.Every(clock.Beat) ?? double.NaN : Guard(frame, () => one.Next(frame, clock));
        if (double.IsNaN(seconds) || seconds > PlayTime.Longest)
        {
            return null;
        }

        var time = (long)Math.Round(Math.Max(0, seconds) * 1e6);
        return Ticks == 0 ? time : Math.Max(time, Now + 1);
    }

    /// <summary>Whether something is so for an event that does not wait for a time.</summary>
    private bool IsSo(EventCode one, ScriptSignal? news)
    {
        var frame = FrameOf(0);
        (frame.Seed, frame.News) = (SeedOf(one), news);
        return Guard(frame, () => one.Next(frame, default)) > 0;
    }

    private ulong SeedOf(EventCode one)
    {
        return SeededDice.Mix(SeededDice.Mix(seed, (ulong)Now), one.Seed);
    }

    private ScriptFrame FrameOf(int worker)
    {
        if (_frames[worker] is { } known)
        {
            return known;
        }

        var variables = _program!.Script.Variables;
        Slot?[] slots = [.. _slots.Select((slot, i) => variables[i].Per == ScriptPer.Run ? Slot.For(variables[i].Type, variables[i].Default) : slot)];
        return _frames[worker] = new ScriptFrame(this, _program, slots, _cells, _nextCells, _marks, _adds);
    }

    // ---------------------------------------------------------------------------------------------------------
    // A moment
    // ---------------------------------------------------------------------------------------------------------

    public void Calculate()
    {
        _nowBefore = Now;
        Look();
        _before = [.. _slots.Select(slot => slot?.Boxed)];
        try
        {
            if (HasMore)
            {
                Calculate(_program!, [.. _after.Select(one => (one, (ScriptSignal?)null))]);
                return;
            }

            Now = Next!.Value;
            Calculate(_program!, Due(_program!, Now));
        }
        catch
        {
            GoBack();
            throw;
        }
    }

    /// <summary>Sees everything as it is now.</summary>
    private void Look()
    {
        Links?.Look();
        foreach (var forget in _frames.Where(frame => frame != null).SelectMany(frame => frame!.Forgets))
        {
            forget();
        }

        var variables = _program!.Script.Variables;
        for (var i = 0; i < _cells.Length; i++)
        {
            _cells[i] = variables[i].Layer is >= 0 and var layer ? Grid!.CellsOf(layer) : variables[i] is { IsShared: true, Per: ScriptPer.Cell } ? Links!.View(i)!.Cells : null;
        }
    }

    public void Finish()
    {
        try
        {
            Finish(_due, _written, Now);
        }
        catch
        {
            GoBack();
            throw;
        }

        if (HasMore)
        {
            _after = [];
            return;
        }

        Ticks++;
        _news.RemoveAll(news => news.At <= Now);
        foreach (var (name, isSo) in _asked)
        {
            _ = isSo ? _areSo.Add(name) : _areSo.Remove(name);
        }

        for (var i = 0; i < _next.Length; i++)
        {
            if (_next[i] == Now)
            {
                _last[_program!.Events[i].Event.Name] = Now;
            }
        }

        _next = [.. _program!.Events.Select(NextOf)];
        _after = _due.Count == 0 ? [] : [.. _program.Events.Where(one => one.Event.When == ScriptWhen.After && Happens(one.Event) && IsSo(one, null))];
    }

    /// <summary>Which events happen in this moment, in the order of their names, and those that wait for news once for each.</summary>
    private List<(EventCode Event, ScriptSignal? News)> Due(ScriptProgram program, long now)
    {
        var due = new List<(EventCode Event, ScriptSignal? News)>();
        _asked = [];
        for (var i = 0; i < program.Events.Count; i++)
        {
            var one = program.Events[i];
            switch (one.Event.When)
            {
                case ScriptWhen.Signal:
                    foreach (var (at, signal) in _news)
                    {
                        if (at <= now && IsFor(one, signal) && IsSo(one, signal))
                        {
                            due.Add((one, signal));
                        }
                    }

                    break;
                case ScriptWhen.Change when _next[i] == now:
                    var isSo = IsSo(one, null);
                    _asked.Add((one.Event.Name, isSo));
                    if (isSo && !_areSo.Contains(one.Event.Name))
                    {
                        due.Add((one, null));
                    }

                    break;
                case ScriptWhen.Time when _next[i] == now:
                    due.Add((one, null));
                    break;
            }
        }

        // Who takes something over does so before the keys, and who gives it back after them, whatever the boxes are called.
        return due.Exists(one => Turn(one.News) != 0) ? [.. due.OrderBy(one => Turn(one.News))] : due;

        static int Turn(ScriptSignal? news)
        {
            return news?.Kind switch { ScriptSignal.TakenOver => -1, ScriptSignal.GivenBack => 1, _ => 0 };
        }
    }

    /// <summary>Makes everything as it was after the last whole moment.</summary>
    private void GoBack()
    {
        Now = _nowBefore;
        for (var i = 0; i < _slots.Length; i++)
        {
            if (_slots[i] is { } slot)
            {
                slot.Boxed = _before[i]!;
            }
        }
    }

    private void Calculate(ScriptProgram program, List<(EventCode Event, ScriptSignal? News)> due)
    {
        _partsUsed = 0;
        BeginTelling();
        var parts = new List<(EventCode Event, int From, int To)>();
        foreach (var (one, news) in due.Where(one => one.Event.Event.Each == ScriptEach.Once))
        {
            var from = _partsUsed;
            Share(one, news, 1, 1, []);
            Add(one, from);
        }

        var written = due.SelectMany(one => one.Event.Writes).Distinct().Order().ToList();
        foreach (var variable in written)
        {
            if (program.Script.Variables[variable].IsShared)
            {
                var buffer = Links!.BufferOf(variable);
                (_nextCells[variable], _marks[variable], _adds[variable]) = (buffer.Values, buffer.Marks, buffer.Adds);
                continue;
            }

            var cells = _cells[variable]!;
            var next = _nextCells[variable] ??= Array.CreateInstance(cells.GetType().GetElementType()!, cells.Length);
            Array.Copy(cells, next, cells.Length);
        }

        int[]? blocks = null;
        foreach (var (one, news) in due.Where(one => one.Event.Event.Each != ScriptEach.Once))
        {
            var from = _partsUsed;
            if (one.Event.Each == ScriptEach.Cell)
            {
                Share(one, news, Grid == null ? 0 : (int)Grid.Info.CellCount, CellsPerPart, []);
            }
            else
            {
                blocks ??= [.. world.All()];
                Share(one, news, blocks.Length, BlocksPerPart, blocks);
            }

            Add(one, from);
        }

        EndTelling();
        (_due, _written) = (parts, written);

        // One that happens several times, because there are several news, is one event for what it shows.
        void Add(EventCode one, int from)
        {
            if (parts.Count > 0 && parts[^1].Event == one)
            {
                parts[^1] = (one, parts[^1].From, _partsUsed);
            }
            else
            {
                parts.Add((one, from, _partsUsed));
            }
        }
    }

    /// <summary>Runs an event for everything it is for, on as many cores as are worth it.</summary>
    private void Share(EventCode one, ScriptSignal? news, int count, int size, int[] ids)
    {
        if (count == 0)
        {
            return;
        }

        Trace(one, news, ids);
        var parts = (count + size - 1) / size;
        var first = _partsUsed;
        for (var i = 0; i < parts; i++)
        {
            if (_partsUsed == _parts.Count)
            {
                _parts.Add(new ScriptPart());
            }

            _parts[_partsUsed].Clear(_slots.Length);
            _parts[_partsUsed].Index = _partsUsed++;
        }

        var expected = count * one.Cost;
        var helpers = expected < WorthSharing ? 1 : (int)Math.Min(cores, 1 + expected / (WorthSharing / 2));
        var seedOfAll = first == 0 || news == null ? SeedOf(one) : SeededDice.Mix(SeedOf(one), (ulong)first);
        var busy = 0L;
        scheduler.Run(parts, helpers, (part, worker) =>
        {
            Stopping.ThrowIfCancellationRequested();
            var frame = FrameOf(worker);
            (frame.Seed, frame.Ids, frame.Part, frame.News) = (seedOfAll, ids, _parts[first + part], news);
            var started = Stopwatch.GetTimestamp();
            Guard(frame, () =>
            {
                Run(one, frame, part * size, Math.Min(count, (part + 1) * size));
                return 0;
            });
            Interlocked.Add(ref busy, Stopwatch.GetTimestamp() - started);
        });
        one.Cost = one.Cost * 0.7 + busy * 1e9 / Stopwatch.Frequency / count * 0.3;
        lock (_statistics)
        {
            _spent[one.Event.Name] = _spent.GetValueOrDefault(one.Event.Name) + busy;
        }
    }

    private void Run(EventCode one, ScriptFrame frame, int from, int to)
    {
        if (one.Event is not { Near: >= 0 and var near, Each: ScriptEach.Cell })
        {
            RunAll(from, to);
            return;
        }

        foreach (var (start, end) in (frame.Near ??= new NearCells()).Among(Grid!.Info, _cells[near]!, from, to))
        {
            RunAll(start, end);
        }

        void RunAll(int start, int end)
        {
            one.Run(frame, start, end);
            foreach (var variable in one.Writes)
            {
                if (_marks[variable] != null)
                {
                    Links!.BufferOf(variable).Touch(start, end);
                }
            }
        }
    }

    /// <summary>Turns everything that goes wrong into a message that names the box.</summary>
    private T Guard<T>(ScriptFrame frame, Func<T> run)
    {
        frame.IsWorking = true;
        try
        {
            return run();
        }
        catch (OperationCanceledException) when (Stopping.IsCancellationRequested)
        {
            throw;
        }
        catch (ScriptException exception)
        {
            throw new ScriptException(frame.Label, exception.Message, exception.Hint);
        }
        catch (Exception exception)
        {
            // Only the text. The exception itself knows the code of the box and would keep its module in memory.
            throw new ScriptException(frame.Label, $"{exception.GetType().Name}: {exception.Message}", "This is a fault in the box, and not in the script.");
        }
        finally
        {
            frame.IsWorking = false;
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // The end of the moment
    // ---------------------------------------------------------------------------------------------------------

    private void Finish(List<(EventCode Event, int From, int To)> events, List<int> written, long now)
    {
        var parts = _parts.GetRange(0, _partsUsed);
        var requests = parts.SelectMany(part => part.Requests).ToList();
        CheckCount(parts, requests.Count);
        var shown = Shown(events, requests);
        var seedOfEnd = SeededDice.Mix(SeededDice.Mix(seed, (ulong)now), 0x7153);
        var change = world.Decide(requests, seedOfEnd, limits);
        Stopping.ThrowIfCancellationRequested();

        // Nothing fails from here on.
        var variables = _program!.Script.Variables;
        foreach (var variable in written.Where(variable => !variables[variable].IsShared))
        {
            _nextCells[variable] = Grid!.Exchange(variables[variable].Layer, _nextCells[variable]!);
        }

        for (var i = 0; i < variables.Length; i++)
        {
            if (variables[i].Layer >= 0)
            {
                WriteElsewhere(i, variables[i].Layer, parts, seedOfEnd);
            }

            // In the order of the parts, because sums of numbers depend on it in the last bit.
            foreach (var part in parts.Where(part => part.Adds[i] != 0))
            {
                if (variables[i].IsShared)
                {
                    _slots[i]!.Raise(part.Adds[i]);
                }
                else
                {
                    _slots[i]!.Add(part.Adds[i]);
                }
            }
        }

        foreach (var part in parts.Where(part => part.Shared.Count > 0))
        {
            Links!.Elsewhere.AddRange(part.Shared);
        }

        change();
        Know(parts);
        foreach (var part in parts)
        {
            foreach (var block in part.Takes)
            {
                Home?.TakeOver(block);
            }

            if (part.Camera is { } camera)
            {
                Home?.Follow(camera.Block, camera.Distance, camera.Height, camera.Soft);
            }

            foreach (var signal in part.Signals)
            {
                if (Home != null)
                {
                    Home.Tell(signal);
                }
                else
                {
                    Tell(signal);
                }
            }
        }

        foreach (var (item, name, value) in parts.SelectMany(part => part.Gives))
        {
            Home?.Give(item, name, value);
        }

        foreach (var (key, isShown) in shown)
        {
            if (isShown)
            {
                _shown[key] = true;
            }
            else
            {
                _shown.Remove(key);
            }
        }

        _hasVanished = false;
        _pieces.AddRange(parts.SelectMany(part => part.Pieces));
    }

    /// <summary>Puts the numbers that new objects have got into everything that stays.</summary>
    private void Know(List<ScriptPart> parts)
    {
        if (!parts.Exists(part => part.Requests.Exists(request => request.Kind == WorldRequestKind.Place)))
        {
            return;
        }

        var starts = new int[parts.Count];
        for (var i = 1; i < starts.Length; i++)
        {
            starts[i] = starts[i - 1] + parts[i - 1].Requests.Count;
        }

        for (var i = 0; i < _slots.Length; i++)
        {
            switch (_slots[i])
            {
                case Slot<ScriptBlock> one:
                    one.Value = Known(one.Value);
                    break;
                case Slot<ScriptList<ScriptBlock>> many when many.Value.Any(block => NewBlocks.PlaceOf(block) != null):
                    many.Value = new ScriptList<ScriptBlock>([.. many.Value.Select(Known)]);
                    break;
            }
        }

        foreach (var part in parts)
        {
            for (var i = 0; i < part.Takes.Count; i++)
            {
                part.Takes[i] = Known(part.Takes[i]);
            }

            if (part.Camera is { } camera)
            {
                part.Camera = camera with { Block = Known(camera.Block) };
            }

            for (var i = 0; i < part.Signals.Count; i++)
            {
                part.Signals[i] = part.Signals[i] with { To = Known(part.Signals[i].To), From = Known(part.Signals[i].From), About = Known(part.Signals[i].About) };
            }

            for (var i = 0; i < part.Gives.Count; i++)
            {
                part.Gives[i] = part.Gives[i] with { Item = Known(part.Gives[i].Item) };
            }
        }

        ScriptBlock Known(ScriptBlock block)
        {
            return NewBlocks.PlaceOf(block) is var (part, index) ? part < starts.Length ? new ScriptBlock(world.MadeFor(starts[part] + index)) : ScriptBlock.None : block;
        }
    }

    private void CheckCount(List<ScriptPart> parts, int requests)
    {
        if (requests + parts.Sum(part => (long)part.Shows.Count) > limits.WaitingThings)
        {
            var most = parts.SelectMany(part => part.Requests.Select(request => request.Box).Concat(part.Shows.Select(show => show.Box))).GroupBy(name => name).MaxBy(group => group.Count())!.Key;
            throw new ScriptException(most, $"More than {limits.WaitingThings} things would change at once.", RunLimits.Hint);
        }

        if (_pieces.Count + parts.Sum(part => (long)part.Pieces.Count) > limits.Pieces)
        {
            throw FrameOf(0).TooManyPieces(parts.SelectMany(part => part.Pieces).GroupBy(piece => piece.Box).MaxBy(group => group.Count())!.Key);
        }
    }

    /// <summary>
    ///     Adds what is shown. A box shows its things as long as its event happens and it still wants to: what it does not show
    ///     again is taken away.
    /// </summary>
    private List<((string Event, string Box) Key, bool IsShown)> Shown(List<(EventCode Event, int From, int To)> events, List<WorldRequest> requests)
    {
        var shown = new List<((string Event, string Box) Key, bool IsShown)>();
        if (_shown.Count == 0 && !_hasVanished && !_parts.Exists(part => part.Shows.Count > 0))
        {
            return shown;
        }

        foreach (var (one, from, to) in events)
        {
            var shapes = new Dictionary<string, List<WorldShape>>(StringComparer.Ordinal);
            foreach (var (box, shape) in _parts.GetRange(from, to - from).SelectMany(part => part.Shows))
            {
                if (!shapes.TryGetValue(box, out var list))
                {
                    shapes.Add(box, list = []);
                }

                list.Add(shape);
            }

            foreach (var gone in _shown.Keys.Where(key => key.Event == one.Event.Name && !shapes.ContainsKey(key.Box)))
            {
                shown.Add((gone, false));
            }

            shown.AddRange(shapes.Select(pair => ((one.Event.Name, pair.Key), true)));
            requests.AddRange(shapes.Select(pair => new WorldRequest(WorldRequestKind.Show, pair.Key, Shapes: Joined(pair.Value)) { Key = KeyOf((one.Event.Name, pair.Key)) }));
        }

        if (_hasVanished)
        {
            var known = _program!.Events.Select(one => one.Event.Name).ToHashSet(StringComparer.Ordinal);
            shown.AddRange(_shown.Keys.Where(key => !known.Contains(key.Event)).Select(key => (key, false)));
        }

        requests.AddRange(shown.Where(one => !one.IsShown).Select(one => new WorldRequest(WorldRequestKind.Show, one.Key.Box, Shapes: []) { Key = KeyOf(one.Key) }));
        return shown;

        static string KeyOf((string Event, string Box) key)
        {
            return $"{key.Event}>{key.Box}";
        }
    }

    /// <summary>Boxes that cover a cell each and are made of the same become larger boxes where they lie beside each other.</summary>
    private List<WorldShape> Joined(List<WorldShape> shapes)
    {
        if (Grid?.Info is not { } grid)
        {
            return shapes;
        }

        var cells = new Dictionary<int, WorldShape>();
        var others = new List<WorldShape>();
        foreach (var shape in shapes)
        {
            // Only the same values that the grid calculates, so nothing moves by a rounding error. Those of another height can only lie beside each other.
            var size = shape.Size;
            if (shape is { Prefab.Length: 0, Pose.Direction: 0 } && size.X == grid.CellSize && size.Z == grid.CellSize && (size.Y == grid.CellSize || grid.Up == 1)
                && grid.CellAt(new Vector3(shape.Pose.Position.X, shape.Pose.Position.Y - size.Y / 2 + grid.CellSize / 2, shape.Pose.Position.Z)) is var cell and >= 0
                && grid.StandingIn(cell, size.Y) == shape.Pose.Position)
            {
                cells[cell] = shape with { Pose = default };
            }
            else
            {
                others.Add(shape);
            }
        }

        foreach (var box in grid.TakeBoxes(cells))
        {
            var size = new Vector3(box.East * grid.CellSize, box.Up == 1 ? box.Value.Size.Y : box.Up * grid.CellSize, box.South * grid.CellSize);
            others.Add(box.Value with { Pose = new UprightPose(box.Corner + size * 0.5f, 0), Size = size });
        }

        return others;
    }

    private void WriteElsewhere(int variable, int layer, List<ScriptPart> parts, ulong seedOfEnd)
    {
        var writes = new List<CellBatch>();
        foreach (var part in parts)
        {
            if (part.Cells.TryGetValue(variable, out var output) && output.Count > 0)
            {
                writes.Add(output.Look());
            }
        }

        Grid!.Write(layer, writes, SeededDice.Mix(seedOfEnd, (ulong)layer), (count, work) => scheduler.Run(count, count < 4 ? 1 : cores, work));
        foreach (var (_, cell, by) in parts.SelectMany(part => part.CellAdds).Where(add => add.Variable == variable))
        {
            switch (Grid.CellsOf(layer))
            {
                case int[] whole when (uint)cell < (uint)whole.Length:
                    whole[cell] = ScriptMath.ToWhole(whole[cell] + by);
                    break;
                case float[] numbers when (uint)cell < (uint)numbers.Length:
                    numbers[cell] = ScriptMath.ToCell(numbers[cell] + by);
                    break;
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // To look at
    // ---------------------------------------------------------------------------------------------------------

    public string Fingerprint()
    {
        var print = world.AddTo(SeededDice.Mix(SeededDice.Mix(seed, (ulong)Now), (ulong)Ticks));
        foreach (var variable in Variables(true).Where(variable => !variable.IsPerCell).OrderBy(variable => variable.Name, StringComparer.Ordinal))
        {
            print = SeededDice.Mix(SeededDice.Mix(print, variable.Name), variable.Value);
        }

        for (var layer = 0; layer < (Grid?.Info.Layers.Length ?? 0); layer++)
        {
            print = SeededDice.Mix(print, BitConverter.ToUInt64(SHA256.HashData(Grid!.Save(layer))));
        }

        return print.ToString("x16", CultureInfo.InvariantCulture);
    }

    /// <summary>How long every event took so far.</summary>
    public IReadOnlyList<BoxStatus> Boxes()
    {
        lock (_statistics)
        {
            return [.. _spent.OrderBy(one => one.Key, StringComparer.Ordinal).Select(one => new BoxStatus(one.Key, Math.Round(one.Value * 1000.0 / Stopwatch.Frequency, 3)))];
        }
    }

    public IReadOnlyList<VariableStatus> Variables(bool isStill)
    {
        if (_program is not { } program)
        {
            return [.. _kept.Select(pair => new VariableStatus(pair.Key, pair.Value.Type.Name, ScriptTypes.Write(pair.Value.Value)))];
        }

        var found = new List<VariableStatus>();
        var (values, variables) = (_before, program.Script.Variables);
        for (var i = 0; i < variables.Length; i++)
        {
            if (_slots[i] is { } slot && !ScriptFiles.IsFunctionElsewhere(variables[i].Name, out _, out _))
            {
                // While it calculates, what they were before this moment.
                found.Add(new VariableStatus(variables[i].Name, variables[i].Type.Name, ScriptTypes.Write(isStill || values.Length == 0 ? slot.Boxed : values[i]!)));
            }
            else if (variables[i].Layer >= 0 && Grid is { } cells)
            {
                found.Add(new VariableStatus(variables[i].Name, variables[i].Type.Name, CountOf(cells.CellsOf(variables[i].Layer)).ToString(CultureInfo.InvariantCulture), true));
            }
        }

        return found;
    }

    internal static int CountOf(Array cells)
    {
        return cells switch
        {
            byte[] small => small.Length - small.AsSpan().Count((byte)0),
            int[] whole => whole.Length - whole.AsSpan().Count(0),
            float[] numbers => numbers.Length - numbers.AsSpan().Count(0f),
            _ => 0
        };
    }

    private sealed record Kept(ScriptType Type, object Value, bool IsSet);
}
