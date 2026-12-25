//
// FlowBatch.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;

namespace Fluint.Layer.Playing;

/// <summary>
///     Things on their way over a wire: a part of all there are, some thousand at once. Most boxes use
///     <see cref="FlowExtensions.Read{T}" /> and never see it; a box that calculates with whole ranges works on
///     <see cref="Values" />.
/// </summary>
/// <remarks>
///     The numbers are kept as columns and not as one object per thing. That is what makes it possible to send every cell of
///     a grid over a wire: between two boxes there is one call for thousands of cells.
/// </remarks>
public readonly struct FlowBatch
{
    private readonly int[]? _ids;
    private readonly SpaceForm[]? _forms;
    private readonly UprightPose[]? _poses;
    private readonly double[]? _values;
    private readonly int _offset;

    /// <summary>Neighbouring numbers, such as all cells of a grid. Their values are 0.</summary>
    public FlowBatch(FlowKind kind, int first, int count) : this(kind, null, null, null, first, 0, count)
    {
    }

    /// <param name="kind">What the things are.</param>
    /// <param name="ids">Their numbers, or null when they count up from <paramref name="first" />.</param>
    /// <param name="values">Their values, or null when all are 0.</param>
    /// <param name="poses">Where they are, or null for cells and numbers.</param>
    /// <param name="first">See <paramref name="ids" />.</param>
    /// <param name="offset">Where to start in the lists.</param>
    /// <param name="count">How many there are.</param>
    /// <param name="forms">What only spaces have.</param>
    public FlowBatch(FlowKind kind, int[]? ids, double[]? values, UprightPose[]? poses, int first, int offset, int count, SpaceForm[]? forms = null)
    {
        Kind = kind;
        First = first;
        Count = count;
        _ids = ids;
        _values = values;
        _poses = poses;
        _forms = forms;
        _offset = offset;
    }

    public FlowKind Kind
    {
        get;
    }

    public int Count
    {
        get;
    }

    /// <summary>Whether the numbers simply count up from <see cref="First" />.</summary>
    public bool IsRange => _ids == null;

    /// <summary>The first number of a range.</summary>
    public int First
    {
        get;
    }

    /// <summary>The numbers of the things. Empty for a range.</summary>
    public ReadOnlySpan<int> Ids => _ids == null ? default : _ids.AsSpan(_offset, Count);

    /// <summary>The values. Empty when all are 0.</summary>
    public ReadOnlySpan<double> Values => _values == null ? default : _values.AsSpan(_offset, Count);

    /// <summary>Where the things are. Empty for cells and numbers.</summary>
    public ReadOnlySpan<UprightPose> Poses => _poses == null ? default : _poses.AsSpan(_offset, Count);

    /// <summary>What only spaces have. Empty for all others.</summary>
    public ReadOnlySpan<SpaceForm> Forms => _forms == null ? default : _forms.AsSpan(_offset, Count);

    public int IdOf(int index)
    {
        return _ids == null ? First + index : _ids[_offset + index];
    }

    /// <summary>A part of it. Nothing is copied.</summary>
    public FlowBatch Slice(int start, int count)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)start, (uint)Count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)count, (uint)(Count - start));
        return new FlowBatch(Kind, _ids, _values, _poses, First + start, _offset + start, count, _forms);
    }

    /// <summary>The same things for a port that wants less of them. Every thing is a number, and a block is a place.</summary>
    public FlowBatch As(FlowKind kind)
    {
        return new FlowBatch(kind, _ids, _values, _poses, First, _offset, Count, _forms);
    }
}

/// <summary>What a box sends out of one of its ports. Get it with <c>flow.Output("out")</c>.</summary>
/// <param name="name">What it is called in messages, for example <c>count.out</c>.</param>
/// <param name="kind">The kind of things that go through it.</param>
/// <param name="limit">With more than this the run ends. It protects the memory from a box that never stops sending.</param>
public sealed class FlowOutput(string name, FlowKind kind, int limit)
{
    private const int Smallest = 4;

    private readonly bool _hasPoses = kind is FlowKind.Place or FlowKind.Block;
    private readonly bool _hasForms = kind is FlowKind.Space;
    private int _capacity;
    private int _first;
    private SpaceForm[]? _forms;
    private int[]? _ids;
    private bool _isRange;
    private UprightPose[]? _poses;
    private double[]? _values;

    public FlowKind Kind => kind;

    public int Count
    {
        get;
        private set;
    }

    /// <summary>Sends a thing on as it is.</summary>
    public void Send<T>(in T thing) where T : struct, IFlowThing<T>
    {
        Send(thing, thing.Value);
    }

    /// <summary>Sends a thing on with another value.</summary>
    public void Send<T>(in T thing, double value) where T : struct, IFlowThing<T>
    {
        if (thing.Kind != kind && kind is not (FlowKind.Place or FlowKind.Number) || (kind == FlowKind.Place && thing.Kind is FlowKind.Number or FlowKind.Space))
        {
            throw Mistake($"{name} sends {kind} and not {thing.Kind}.");
        }

        if (_hasPoses)
        {
            Send(thing.Id, value, thing.Pose);
        }
        else if (_hasForms)
        {
            Send(thing.Form!, value);
        }
        else
        {
            Send(thing.Id, value);
        }
    }

    /// <summary>Sends a thing on from another place.</summary>
    public void Send<T>(in T thing, in UprightPose pose) where T : struct, IFlowThing<T>
    {
        if (!_hasPoses || (kind == FlowKind.Block && thing.Kind != kind))
        {
            throw Mistake($"{name} sends {kind}, and a {thing.Kind} cannot be moved in it.");
        }

        Send(thing.Id, thing.Value, pose);
    }

    /// <summary>Sends a space.</summary>
    public void Send(SpaceForm form, double value)
    {
        if (!_hasForms)
        {
            throw Mistake($"{name} sends {kind} and not {FlowKind.Space}.");
        }

        var count = Count;
        if (count == _capacity || _isRange)
        {
            MakeRoom(1);
        }

        _ids![count] = form.Id;
        _values![count] = value;
        _forms![count] = form;
        Count = count + 1;
    }

    /// <summary>Sends a cell or a number by its number.</summary>
    public void Send(int id, double value)
    {
        if (_hasPoses || _hasForms)
        {
            throw Mistake($"{name} sends {kind}, which has to be somewhere.");
        }

        var count = Count;
        if (count == _capacity || _isRange)
        {
            MakeRoom(1);
        }

        _ids![count] = id;
        _values![count] = value;
        Count = count + 1;
    }

    /// <summary>Sends a place or a block by its number.</summary>
    public void Send(int id, double value, in UprightPose pose)
    {
        if (!_hasPoses)
        {
            Send(id, value);
            return;
        }

        var count = Count;
        if (count == _capacity || _isRange)
        {
            MakeRoom(1);
        }

        _ids![count] = id;
        _values![count] = value;
        _poses![count] = pose;
        Count = count + 1;
    }

    /// <summary>
    ///     Sends all these things on and returns their values to be changed. This is how a box works on a whole range at once:
    ///     <c>foreach (ref var value in flow.Output("out").SendAll(flow.Input("in"))) value *= 2;</c>
    /// </summary>
    public Span<double> SendAll(in FlowBatch things)
    {
        var start = Count;
        if (things.Count == 0)
        {
            return default;
        }

        if ((_hasPoses && things.Poses.IsEmpty) || (_hasForms && things.Forms.IsEmpty))
        {
            throw Mistake($"{name} sends {kind}, and a {things.Kind} is nowhere.");
        }

        // A range that stays one needs no list of numbers, and boxes that read the grid are much faster with it.
        var stays = things.IsRange && (start == 0 || (_isRange && things.First == _first + start));
        if (stays ? start + things.Count > (_values?.Length ?? 0) || _capacity != 0 : start + things.Count > _capacity || _isRange)
        {
            MakeRoom(things.Count, stays);
        }

        if (stays)
        {
            _isRange = true;
            _first = start == 0 ? things.First : _first;
        }
        else
        {
            var ids = _ids.AsSpan(start, things.Count);
            if (things.IsRange)
            {
                Fill(ids, things.First);
            }
            else
            {
                things.Ids.CopyTo(ids);
            }
        }

        var values = _values.AsSpan(start, things.Count);
        if (things.Values.IsEmpty)
        {
            values.Clear();
        }
        else
        {
            things.Values.CopyTo(values);
        }

        if (_hasPoses)
        {
            things.Poses.CopyTo(_poses.AsSpan(start, things.Count));
        }

        if (_hasForms)
        {
            things.Forms.CopyTo(_forms.AsSpan(start, things.Count));
        }

        Count = start + things.Count;
        return values;
    }

    /// <summary>
    ///     Makes room for this many cells or numbers more and gives the free places, which <see cref="Advance" /> then counts. For
    ///     boxes that sort whole ranges into several ports.
    /// </summary>
    public void Reserve(int count, out Span<int> ids, out Span<double> values)
    {
        if (_hasPoses || _hasForms)
        {
            throw Mistake($"{name} sends {kind}, which has to be somewhere.");
        }

        if (Count + count > _capacity || _isRange)
        {
            MakeRoom(count);
        }

        ids = _ids.AsSpan(Count, count);
        values = _values.AsSpan(Count, count);
    }

    /// <summary>Says how many of the reserved places were used.</summary>
    public void Advance(int count)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)count, (uint)(_capacity - Count));
        Count += count;
    }

    /// <summary>For the engine: what was sent so far. It is valid until <see cref="Clear" />.</summary>
    public FlowBatch Look()
    {
        return new FlowBatch(kind, _isRange ? null : _ids, _values, _poses, _first, 0, Count, _forms);
    }

    /// <summary>For the engine: forgets what was sent and keeps the memory for the next call.</summary>
    public void Clear()
    {
        Count = 0;
        _isRange = false;
    }

    private static void Fill(Span<int> ids, int first)
    {
        for (var i = 0; i < ids.Length; i++)
        {
            ids[i] = first + i;
        }
    }

    private void MakeRoom(int more, bool asRange = false)
    {
        var needed = (long)Count + more;
        if (needed > limit)
        {
            throw new ScriptException(name, $"More than {limit} things are on the wire from {name}.",
                "Is it sending without end? The limit is in the settings of flows.");
        }

        var size = _values?.Length ?? 0;
        if (needed > size)
        {
            size = (int)Math.Min(Math.Max(needed, Math.Max(Smallest, 2L * size)), Math.Max(limit, Smallest));
            _values = Larger(_values, size);
            _poses = _hasPoses ? Larger(_poses, size) : null;
            _forms = _hasForms ? Larger(_forms, size) : null;
        }

        if (asRange)
        {
            _capacity = 0; // Whoever sends a single thing next has to come here first, to write the numbers down.
            return;
        }

        if (_ids == null || _ids.Length < needed)
        {
            _ids = Larger(_isRange ? null : _ids, size);
        }

        if (_isRange)
        {
            Fill(_ids.AsSpan(0, Count), _first);
            _isRange = false;
        }

        _capacity = Math.Min(_ids.Length, size);
    }

    private T[] Larger<T>(T[]? list, int size)
    {
        var larger = GC.AllocateUninitializedArray<T>(size);
        list?.AsSpan(0, Count).CopyTo(larger);
        return larger;
    }

    private ScriptException Mistake(string message)
    {
        return new ScriptException(name, message, "This is a mistake in the box.");
    }
}

/// <summary>What <c>foreach</c> walks through in a box. See <see cref="FlowExtensions.Read{T}" />.</summary>
public readonly ref struct FlowReader<T>(IFlow flow, FlowBatch batch) where T : struct, IFlowThing<T>
{
    public int Count => batch.Count;

    public Enumerator GetEnumerator()
    {
        return new Enumerator(flow, batch);
    }

    public ref struct Enumerator(IFlow flow, FlowBatch batch)
    {
        private readonly int _count = batch.Count;
        private readonly int _first = batch.First;
        private readonly ReadOnlySpan<SpaceForm> _forms = batch.Forms;
        private readonly ReadOnlySpan<int> _ids = batch.Ids;
        private readonly FlowKind _kind = batch.Kind;
        private readonly ReadOnlySpan<UprightPose> _poses = batch.Poses;
        private readonly ReadOnlySpan<double> _values = batch.Values;
        private int _index = -1;

        public readonly T Current => _forms.IsEmpty
            ? T.Create(flow, _kind, _ids.IsEmpty ? _first + _index : _ids[_index], _values.IsEmpty ? 0 : _values[_index], _poses.IsEmpty ? default : _poses[_index])
            : T.Create(flow, _kind, _ids[_index], _values.IsEmpty ? 0 : _values[_index], default, _forms[_index]);

        public bool MoveNext()
        {
            // So that a box that is slow for every thing can still be stopped in the middle.
            if ((++_index & 255) == 255)
            {
                flow.Stopping.ThrowIfCancellationRequested();
            }

            return _index < _count;
        }
    }
}
