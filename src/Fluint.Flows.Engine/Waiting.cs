//
// Waiting.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Flows;

namespace Fluint.Flows.Engine;

/// <summary>What arrives later, sorted by the moment.</summary>
internal sealed class Waiting
{
    private readonly Dictionary<long, Moment> _moments = [];
    private readonly Stack<Moment> _spare = [];
    private readonly PriorityQueue<long, long> _times = new();

    /// <summary>How many things wait.</summary>
    public long Count
    {
        get;
        private set;
    }

    public long? Next => _times.TryPeek(out var time, out _) ? time : null;

    public void Add(long time, PlanPort port, int id, double value, in FlowPose pose)
    {
        ref var output = ref At(time).PortOf(port.Index);
        (output ??= new FlowOutput(port.Label, port.Kind, int.MaxValue)).Send(id, value, pose);
        Count++;
    }

    public void Wake(long time, PlanNode node)
    {
        At(time).Wakes.Add(node.Index);
    }

    /// <summary>Takes out what arrives in this moment, or null. Give it back with <see cref="Return" />.</summary>
    public Moment? Take(long time)
    {
        if (Next != time)
        {
            return null;
        }

        _times.Dequeue();
        _moments.Remove(time, out var moment);
        Count -= moment!.Ports.Sum(output => output?.Count ?? 0);
        return moment;
    }

    public void Return(Moment moment)
    {
        moment.Wakes.Clear();
        Array.Clear(moment.Ports); // The next one may be of another kind.
        if (_spare.Count < 1024)
        {
            _spare.Push(moment);
        }
    }

    /// <summary>Everything, for boxes that have other numbers now. What waited for a box that is gone is left out.</summary>
    public Waiting MoveTo(PlanNames from, FlowPlan to)
    {
        var moved = new Waiting();
        var ports = to.Ports.Where(port => port.IsLater).ToDictionary(port => port.Label);
        var nodes = to.Nodes.ToDictionary(node => node.Name);
        foreach (var (time, moment) in _moments.OrderBy(pair => pair.Key))
        {
            for (var i = 0; i < moment.Ports.Length; i++)
            {
                if (moment.Ports[i] is not { Count: > 0 } output || !ports.TryGetValue(from.Ports[i], out var port))
                {
                    continue;
                }

                // A block is also a place, and everything is a number, but not the other way round.
                if (port.Kind == output.Kind || port.Kind == FlowKind.Number || (port.Kind == FlowKind.Place && output.Kind == FlowKind.Block))
                {
                    var things = output.Look();
                    for (var thing = 0; thing < things.Count; thing++)
                    {
                        moved.Add(time, port, things.IdOf(thing), things.Values[thing], things.Poses.IsEmpty ? default : things.Poses[thing]);
                    }
                }
            }

            foreach (var name in moment.Wakes.Select(index => from.Nodes[index]))
            {
                if (nodes.TryGetValue(name, out var node))
                {
                    moved.Wake(time, node);
                }
            }
        }

        return moved;
    }

    public ulong AddTo(ulong print)
    {
        foreach (var (time, moment) in _moments.OrderBy(pair => pair.Key))
        {
            print = Dice.Mix(print, (ulong)time);
            foreach (var wake in moment.Wakes.Order())
            {
                print = Dice.Mix(print, (ulong)wake);
            }

            for (var i = 0; i < moment.Ports.Length; i++)
            {
                if (moment.Ports[i]?.Look() is not { Count: > 0 } things)
                {
                    continue;
                }

                print = Dice.Mix(print, (ulong)i);
                for (var thing = 0; thing < things.Count; thing++)
                {
                    print = Dice.Mix(Dice.Mix(print, (ulong)things.IdOf(thing)), BitConverter.DoubleToUInt64Bits(things.Values[thing]));
                    print = things.Poses.IsEmpty ? print : World.AddTo(print, things.Poses[thing]);
                }
            }
        }

        return print;
    }

    private Moment At(long time)
    {
        if (!_moments.TryGetValue(time, out var moment))
        {
            _moments.Add(time, moment = _spare.TryPop(out var spare) ? spare : new Moment());
            _times.Enqueue(time, time);
        }

        return moment;
    }

    internal sealed class Moment
    {
        /// <summary>By <see cref="PlanPort.Index" />, only as long as needed.</summary>
        public FlowOutput?[] Ports
        {
            get;
            private set;
        } = [];

        public HashSet<int> Wakes
        {
            get;
        } = [];

        public ref FlowOutput? PortOf(int index)
        {
            if (index >= Ports.Length)
            {
                var ports = Ports;
                Array.Resize(ref ports, index + 1);
                Ports = ports;
            }

            return ref Ports[index];
        }
    }
}
