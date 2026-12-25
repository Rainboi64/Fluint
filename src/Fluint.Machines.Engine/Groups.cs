//
// Groups.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Engine;

/// <summary>Machines and loose things that touch each other, directly or through others, and none that touch only what stands still.</summary>
internal sealed class Group
{
    private readonly List<int> _things = [], _points = [];

    public List<Dynamics> Machines { get; } = [];

    public Touching Touching { get; } = new();

    public void Clear()
    {
        Machines.Clear();
        _things.Clear();
        _points.Clear();
        Touching.Things.Clear();
        Touching.Points.Clear();
    }

    public int Add(int number, in TouchingThing thing)
    {
        _things.Add(number);
        Touching.Things.Add(thing);
        return _things.Count - 1;
    }

    public void Add(int number, in TouchingPoint point)
    {
        _points.Add(number);
        Touching.Points.Add(point);
    }

    /// <summary>Gives back what has become of the things, and the pushes.</summary>
    public void Return(Touching all)
    {
        var points = CollectionsMarshal.AsSpan(all.Points);
        for (var i = 0; i < _things.Count; i++)
        {
            all.Things[_things[i]] = Touching.Things[i];
        }

        for (var i = 0; i < _points.Count; i++)
        {
            points[_points[i]].Push = Touching.Points[i].Push;
        }
    }
}

/// <summary>Finds out which free machines have to be calculated together. All that has nothing to do with one stays in a single group, as in a level without any.</summary>
internal sealed class Groups
{
    private readonly List<Group> _known = [], _used = [];
    private readonly Dictionary<int, Group> _of = [];
    private int[] _leader = [], _place = [];

    /// <param name="touching">Everything that touches.</param>
    /// <param name="machines">All machines in it, in their order.</param>
    /// <param name="linkOf">Which machine a part is in.</param>
    public IReadOnlyList<Group> Of(Touching touching, List<Dynamics> machines, Func<MovingPart, (Dynamics Machine, Link Link)?> linkOf)
    {
        // First the machines, then the things.
        var count = machines.Count + touching.Things.Count;
        if (_leader.Length < count)
        {
            (_leader, _place) = (new int[count * 2], new int[count * 2]);
        }

        for (var i = 0; i < count; i++)
        {
            (_leader[i], _place[i]) = (i, -1);
        }

        var points = CollectionsMarshal.AsSpan(touching.Points);
        foreach (ref readonly var point in points)
        {
            var one = Of(point);
            if (point.Part != null && Machine(point.Part) is >= 0 and var part)
            {
                Join(one, part);
            }

            if (point.Other >= 0)
            {
                Join(one, machines.Count + point.Other);
            }
        }

        _used.Clear();
        _of.Clear();
        for (var i = 0; i < machines.Count; i++)
        {
            // Those without a free machine come together under -1.
            var leader = Find(i);
            if (machines[i].Mechanism.Base != null)
            {
                GroupOf(leader);
            }
        }

        for (var i = 0; i < machines.Count; i++)
        {
            GroupOf(_of.ContainsKey(Find(i)) ? Find(i) : -1).Machines.Add(machines[i]);
        }

        for (var i = 0; i < points.Length; i++)
        {
            var point = points[i];
            var leader = Find(Of(point));
            var group = GroupOf(_of.ContainsKey(leader) ? leader : -1);
            point.Thing = Place(point.Thing, group);
            point.Other = Place(point.Other, group);
            group.Add(i, point);
        }

        return _used;

        int Of(in TouchingPoint point)
        {
            return point.Own != null ? Math.Max(0, Machine(point.Own)) : machines.Count + point.Thing;
        }

        int Machine(MovingPart part)
        {
            return linkOf(part) is var (machine, _) ? machines.IndexOf(machine) : -1;
        }

        int Place(int thing, Group group)
        {
            if (thing < 0)
            {
                return -1;
            }

            ref var place = ref _place[machines.Count + thing];
            return place = place < 0 ? group.Add(thing, touching.Things[thing]) : place;
        }

        Group GroupOf(int leader)
        {
            if (!_of.TryGetValue(leader, out var group))
            {
                if (_known.Count == _used.Count)
                {
                    _known.Add(new Group());
                }

                _of.Add(leader, group = _known[_used.Count]);
                group.Clear();
                _used.Add(group);
            }

            return group;
        }
    }

    private int Find(int one)
    {
        while (_leader[one] != one)
        {
            one = _leader[one] = _leader[_leader[one]];
        }

        return one;
    }

    // The smaller number leads, so that it does not matter in which order they are found.
    private void Join(int a, int b)
    {
        (a, b) = (Find(a), Find(b));
        _leader[Math.Max(a, b)] = Math.Min(a, b);
    }
}
