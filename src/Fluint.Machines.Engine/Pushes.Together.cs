//
// Pushes.Together.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Engine;

// A free machine stands on more points than it needs: a wheel on two, four wheels on eight, and each of them also holds sideways. Going through them one by one never ends
// then, because they hand the same weight to each other. Here all rows are sorted at once into those that are at a limit and those that are not, the latter are solved, and
// so on until nothing changes its place. (A semi-smooth Newton method. It mostly takes two to five times.)
internal sealed partial class Pushes
{
    // How much everything gives way, as a share of how light it is. It says how points share a weight that fewer of them could carry. Something that stands gives way by a
    // ten-thousandth of the speed that it would get by falling for one part of a step.
    private const double Gives = 1e-4;

    // A brake gives way much more, so that it only holds what nothing else does.
    private const double BrakeGives = 1e-3;

    private const int Tries = 6;

    // Where that goes in circles: how often it goes on more carefully, with how much more giving way, how many times each, and how often it goes through the rows one by one.
    private const int CarefulTries = 5, CarefulRounds = 4, Sweeps = 2;

    private const double CarefulGives = 0.03;

    // In metres or radians per second. The second is for what has no better answer after all tries: within one part of a step that is two thousandths of a millimetre.
    private const double EnoughTogether = 1e-9, NearlyEnough = 1e-3;

    private double[] _all = [], _start = [], _pushes = [], _best = [], _careful = [];
    private sbyte[] _places = [];

    // The numbers of _all column after column, and what the pushes make of them.
    private double[] _turned = [], _speeds = [];
    private readonly List<int> _held = [];

    private static bool IsFree(IReadOnlyList<Dynamics> machines)
    {
        foreach (var machine in machines)
        {
            if (machine.Mechanism.Base != null)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Solves all rows, and returns whether it could. If not, the pushes are the nearest it has found, from where <see cref="Solve(ReadOnlySpan{TouchingThing}, long)" /> can go on.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private bool SolveTogether(ReadOnlySpan<TouchingThing> things)
    {
        var size = _count;
        if (size is 0 or > MostAtOnce)
        {
            return size == 0;
        }

        if (_start.Length < size)
        {
            var room = RoomFor(size);
            (_all, _start, _places) = (new double[room * room], new double[room], new sbyte[room]);
            (_turned, _speeds) = (new double[room * room], new double[room]);
            (_pushes, _best, _careful) = (new double[room], new double[room], new double[room]);
        }

        var all = _all.AsSpan(0, size * size);
        for (var i = 0; i < size; i++)
        {
            ref readonly var row = ref _rows[i];
            var speed = Missing(row);
            for (var j = 0; j < size; j++)
            {
                ref var known = ref _between[i * size + j];
                known = row.Ease > 0 && _rows[j].Ease > 0 ? Between(row, _rows[j], things) : 0;
                all[i * size + j] = known;
                speed -= known * _rows[j].Push;
            }

            _start[i] = speed - row.Soft * row.Push;
            _pushes[i] = row.Push;
            all[i * size + i] += row.Soft + row.Ease * (row is { Kind: BrakeKind, Joint: not null } ? BrakeGives : Gives);
        }

        for (var i = 0; i < size; i++)
        {
            for (var j = 0; j < size; j++)
            {
                _turned[j * size + i] = all[i * size + j];
            }
        }

        var isSolved = Find(all, size);
        for (var i = 0; i < size; i++)
        {
            ref var row = ref _rows[i];
            if (row.Ease > 0 && _pushes[i] != row.Push)
            {
                Apply(row, _pushes[i] - row.Push, things);
                row.Push = _pushes[i];
            }
        }

        return isSolved;
    }

    // Finds _pushes. Sorting can go in circles, or jump away from what was nearly right: where many points share a weight, a tiny change of one means a big one of another.
    // So then each row may at first only move away from what it was at against a resistance, which makes the way there smooth, and from there it is tried again without.
    // (A proximal point method around the Newton method.)
    private bool Find(Span<double> all, int size)
    {
        var pushes = _pushes.AsSpan(0, size);
        var best = _best.AsSpan(0, size);
        var careful = _careful.AsSpan(0, size);
        pushes.CopyTo(careful);
        var least = double.PositiveInfinity;
        if (Try(all, size, Tries, ref least))
        {
            return true;
        }

        for (var i = 0; i < CarefulTries; i++)
        {
            careful.CopyTo(pushes);
            Resist(all, size, 1);
            for (var round = 0; round < CarefulRounds && Sort(all, size) > EnoughTogether; round++)
            {
                SolveOpen(all, size);
            }

            Resist(all, size, -1);
            for (var sweep = 0; sweep < Sweeps; sweep++)
            {
                Sweep(all, size);
            }

            pushes.CopyTo(careful);
            if (Try(all, size, 2, ref least))
            {
                return true;
            }
        }

        best.CopyTo(pushes);
        return least <= NearlyEnough;
    }

    // Remembers the best on the way.
    private bool Try(ReadOnlySpan<double> all, int size, int rounds, ref double least)
    {
        for (var round = 0; ; round++)
        {
            var away = Sort(all, size);
            if (away < least)
            {
                least = away;
                _pushes.AsSpan(0, size).CopyTo(_best);
            }

            if (away <= EnoughTogether || round == rounds)
            {
                return away <= EnoughTogether;
            }

            SolveOpen(all, size);
        }
    }

    // Lets each row give way more, but around what it is in _careful instead of around nothing. Or takes that away again.
    private void Resist(Span<double> all, int size, int way)
    {
        for (var i = 0; i < size; i++)
        {
            var more = _rows[i].Ease * CarefulGives;
            if (more > 0)
            {
                all[i * size + i] += way * more;
                _turned[i * size + i] = all[i * size + i];
                _start[i] -= way * more * _careful[i];
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void Sweep(ReadOnlySpan<double> all, int size)
    {
        for (var i = 0; i < size; i++)
        {
            ref readonly var row = ref _rows[i];
            if (row.Ease > 0)
            {
                var (low, high) = LimitsOf(row);
                _pushes[i] = Math.Clamp(_pushes[i] - SpeedOf(all, i, size) / all[i * size + i], low, high);
            }
        }
    }

    private double SpeedOf(ReadOnlySpan<double> all, int index, int size)
    {
        var speed = _start[index];
        var line = all.Slice(index * size, size);
        for (var i = 0; i < size; i++)
        {
            speed += line[i] * _pushes[i];
        }

        return speed;
    }

    private (double Low, double High) LimitsOf(in Row row)
    {
        var grip = row.Normal < 0 ? 0 : row.Grip * Math.Max(0, _pushes[row.Normal]);
        return row.Normal < 0 ? (row.Low, row.High) : (-grip, grip);
    }

    // Which rows are at a limit: -1 at the least, 1 at the most, 0 at none. Returns how far the worst one is from where it should be, as a speed.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private double Sort(ReadOnlySpan<double> all, int size)
    {
        // As in SpeedOf and in the same order, but for all rows at once.
        var speeds = _speeds.AsSpan(0, size);
        _start.AsSpan(0, size).CopyTo(speeds);
        for (var i = 0; i < size; i++)
        {
            if (_pushes[i] != 0)
            {
                LeastSquares.Subtract(-_pushes[i], _turned.AsSpan(i * size, size), speeds);
            }
        }

        var most = 0.0;
        for (var i = 0; i < size; i++)
        {
            ref readonly var row = ref _rows[i];
            if (row.Ease <= 0)
            {
                _places[i] = 2;
                continue;
            }

            var speed = speeds[i];
            var (low, high) = LimitsOf(row);
            var ease = all[i * size + i];
            var wanted = _pushes[i] - speed / ease;
            // Without the first, a joint at its end would let its brake begin to push for nothing but rounding.
            var rests = row is { Kind: BrakeKind, Joint: not null } && _pushes[i] == 0 && Math.Abs(speed) < Backwards;
            _places[i] = (sbyte)(rests ? low == 0 ? -1 : 1 : wanted <= low ? -1 : wanted >= high ? 1 : 0);
            most = rests ? most : Math.Max(most, Math.Abs(Math.Clamp(wanted, low, high) - _pushes[i]) * ease);
        }

        return most;
    }

    // The pushes with which all that are at no limit are as fast as they should be, while the others stay at theirs. Friction at its limit follows the push of its contact.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void SolveOpen(ReadOnlySpan<double> all, int size)
    {
        _free.Clear();
        _held.Clear();
        for (var i = 0; i < size; i++)
        {
            ref readonly var row = ref _rows[i];
            if (_places[i] == 0)
            {
                _free.Add(i);
            }
            else if (_places[i] != 2)
            {
                _pushes[i] = row.Normal >= 0 ? 0 : _places[i] < 0 ? row.Low : row.High;
                if (_pushes[i] != 0)
                {
                    _held.Add(i);
                }
            }
        }

        var open = _free.Count;
        if (_right.Length < open)
        {
            var room = RoomFor(open);
            (_table, _right) = (new double[room * room], new double[room]);
        }

        _columns = _columns.Length >= open ? _columns : new (int, double, double)[open * 2];
        var columns = _columns.AsSpan(0, open);
        for (var j = 0; j < open; j++)
        {
            var other = _free[j];
            columns[j] = _rows[other].IsContact ? (other, Slides(other + 1), Slides(other + 2)) : (other, 0, 0);
        }

        var table = _table.AsSpan(0, open * open);
        var right = _right.AsSpan(0, open);
        for (var i = 0; i < open; i++)
        {
            var line = all.Slice(_free[i] * size, size);
            var sum = -_start[_free[i]];
            foreach (var j in _held)
            {
                sum -= line[j] * _pushes[j];
            }

            right[i] = sum;
            for (var j = 0; j < open; j++)
            {
                var (other, first, second) = columns[j];
                table[i * open + j] = first == 0 && second == 0 ? line[other] : line[other] + line[other + 1] * first + line[other + 2] * second;
            }
        }

        Elimination.Solve(table, right, open);
        for (var i = 0; i < open; i++)
        {
            _pushes[_free[i]] = right[i];
        }

        for (var i = 0; i < size; i++)
        {
            ref readonly var row = ref _rows[i];
            if (row.Normal >= 0 && (_places[i] is -1 or 1))
            {
                _pushes[i] = _places[i] * row.Grip * Math.Max(0, _pushes[row.Normal]);
            }
        }

        return;

        double Slides(int row)
        {
            return _places[row] is -1 or 1 ? _places[row] * _rows[row].Grip : 0;
        }
    }
}
