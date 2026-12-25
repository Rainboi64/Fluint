//
// Pushes.Together.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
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

    // For each point that slides: in which direction its friction pushes, in the plane of its two sideways rows, and how much the rest gives way across that. By the first of the two.
    private (double First, double Second, double Soft)[] _slides = [];
    private Unknown[] _unknowns = [];
    private double[] _across = [];

    // Where a row is in the sorting.
    private const sbyte AtLeast = -1, Open = 0, AtMost = 1, Nowhere = 2, Slides = 3, Follows = 4;

    /// <summary>A push that is looked for. With it go others: what slides on a contact is pushed harder when the contact is.</summary>
    /// <param name="Row">Whose push it is, or for a point that slides the first of its two sideways rows.</param>
    /// <param name="Own">How much of it is in that row.</param>
    /// <param name="First">The first sideways row for a contact, and the second for what slides. -1 for none.</param>
    /// <param name="AtFirst">How much of it is there.</param>
    /// <param name="AtSecond">The same for the row after that one.</param>
    private readonly record struct Unknown(int Row, double Own, int First, double AtFirst, double AtSecond);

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
            (_slides, _unknowns, _across) = (new (double, double, double)[room], new Unknown[room], new double[room]);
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

    private void Sweep(ReadOnlySpan<double> all, int size)
    {
        for (var i = 0; i < size; i++)
        {
            ref readonly var row = ref _rows[i];
            if (row.Ease <= 0)
            {
                continue;
            }

            if (row.Normal >= 0)
            {
                var ease = EaseOfPair(all, i, size);
                (_pushes[i], _pushes[i + 1]) = InGrip(_pushes[i] - SpeedOf(all, i, size) / ease, _pushes[i + 1] - SpeedOf(all, i + 1, size) / ease, GripOf(row));
                i++;
                continue;
            }

            _pushes[i] = Math.Clamp(_pushes[i] - SpeedOf(all, i, size) / all[i * size + i], row.Low, row.High);
        }
    }

    // The two sideways rows of a point share one grip, whichever way it goes: what drives a wheel is missing where it holds sideways. (Coulomb's cone.)
    private static (double First, double Second) InGrip(double first, double second, double grip)
    {
        var length = Math.Sqrt(first * first + second * second);
        return length <= grip ? (first, second) : (first * (grip / length), second * (grip / length));
    }

    private double GripOf(in Row row)
    {
        return row.Grip * Math.Max(0, _pushes[row.Normal]);
    }

    private static double EaseOfPair(ReadOnlySpan<double> all, int first, int size)
    {
        return Math.Max(all[first * size + first], all[(first + 1) * size + first + 1]);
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

    // Which rows are at a limit. Returns how far the worst one is from where it should be, as a speed.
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
                _places[i] = Nowhere;
                continue;
            }

            if (row.Normal >= 0)
            {
                most = Math.Max(most, SortPair(speeds, EaseOfPair(all, i, size), i++));
                continue;
            }

            var speed = speeds[i];
            var (low, high) = (row.Low, row.High);
            var ease = all[i * size + i];
            var wanted = _pushes[i] - speed / ease;
            // Without the first, a joint at its end would let its brake begin to push for nothing but rounding.
            var rests = row is { Kind: BrakeKind, Joint: not null } && _pushes[i] == 0 && Math.Abs(speed) < Backwards;
            _places[i] = (sbyte)(rests ? low == 0 ? AtLeast : AtMost : wanted <= low ? AtLeast : wanted >= high ? AtMost : Open);
            most = rests ? most : Math.Max(most, Math.Abs(Math.Clamp(wanted, low, high) - _pushes[i]) * ease);
        }

        return most;
    }

    private double SortPair(ReadOnlySpan<double> speeds, double ease, int first)
    {
        var grip = GripOf(_rows[first]);
        var (one, other) = (_pushes[first] - speeds[first] / ease, _pushes[first + 1] - speeds[first + 1] / ease);
        var length = Math.Sqrt(one * one + other * other);
        if (grip <= 0)
        {
            (_places[first], _places[first + 1]) = (AtLeast, AtLeast);
        }
        else if (length < grip)
        {
            (_places[first], _places[first + 1]) = (Open, Open);
        }
        else
        {
            // It slides with (length - grip) · ease. When the way it slides turns a little, the push turns with it, and that is as if it gave way across it.
            (_places[first], _places[first + 1]) = (Slides, Follows);
            _slides[first] = (one / length, other / length, (length / grip - 1) * ease);
        }

        var (now, then) = InGrip(one, other, grip);
        return Math.Max(Math.Abs(now - _pushes[first]), Math.Abs(then - _pushes[first + 1])) * ease;
    }

    // The pushes with which all that are at no limit are as fast as they should be, while the others stay at theirs. What slides follows the push of its contact.
    private void SolveOpen(ReadOnlySpan<double> all, int size)
    {
        _held.Clear();
        var open = 0;
        for (var i = 0; i < size; i++)
        {
            ref readonly var row = ref _rows[i];
            switch (_places[i])
            {
                case Open when row.IsContact:
                    var (first, second, _) = _places[i + 1] == Slides ? _slides[i + 1] : default;
                    _unknowns[open++] = new Unknown(i, 1, i + 1, first * _rows[i + 1].Grip, second * _rows[i + 1].Grip);
                    break;
                case Open:
                    _unknowns[open++] = new Unknown(i, 1, -1, 0, 0);
                    break;
                case Slides:
                    _unknowns[open++] = new Unknown(i, -_slides[i].Second, i + 1, _slides[i].First, 0);
                    break;
                case AtLeast or AtMost:
                    _pushes[i] = row.Normal >= 0 ? 0 : _places[i] == AtLeast ? row.Low : row.High;
                    if (_pushes[i] != 0)
                    {
                        _held.Add(i);
                    }

                    break;
            }
        }

        if (_right.Length < open)
        {
            var room = RoomFor(open);
            (_table, _right) = (new double[room * room], new double[room]);
        }

        var unknowns = _unknowns.AsSpan(0, open);
        var table = _table.AsSpan(0, open * open);
        var right = _right.AsSpan(0, open);
        for (var i = 0; i < open; i++)
        {
            ref readonly var own = ref unknowns[i];
            var line = all.Slice(own.Row * size, size);
            var sum = -_start[own.Row];
            if (_places[own.Row] == Slides)
            {
                // What slides must not get faster across the way that it slides.
                var other = all.Slice(own.First * size, size);
                var across = _across.AsSpan(0, size);
                for (var j = 0; j < size; j++)
                {
                    across[j] = line[j] * own.Own + other[j] * own.AtFirst;
                }

                line = across;
                sum = -_start[own.Row] * own.Own - _start[own.First] * own.AtFirst;
            }

            foreach (var j in _held)
            {
                sum -= line[j] * _pushes[j];
            }

            right[i] = sum;
            var into = table.Slice(i * open, open);
            for (var j = 0; j < open; j++)
            {
                ref readonly var one = ref unknowns[j];
                into[j] = one.AtFirst == 0 && one.AtSecond == 0 ? line[one.Row] * one.Own
                    : line[one.Row] * one.Own + line[one.First] * one.AtFirst + (one.AtSecond == 0 ? 0 : line[one.First + 1] * one.AtSecond);
            }

            into[i] += _places[own.Row] == Slides ? _slides[own.Row].Soft : 0;
        }

        Elimination.Solve(table, right, open);
        for (var i = 0; i < open; i++)
        {
            if (_places[unknowns[i].Row] == Open)
            {
                _pushes[unknowns[i].Row] = right[i];
            }
        }

        for (var i = 0; i < open; i++)
        {
            var (at, own, next, across, _) = unknowns[i];
            if (_places[at] == Slides)
            {
                var ((first, second, _), grip) = (_slides[at], GripOf(_rows[at]));
                (_pushes[at], _pushes[next]) = (first * grip + own * right[i], second * grip + across * right[i]);
            }
        }
    }
}
