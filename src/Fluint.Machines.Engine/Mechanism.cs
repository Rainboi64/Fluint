//
// Mechanism.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Engine;

/// <summary>A part of a machine as the calculation sees it. Parts that are fixed to each other are links with the same <see cref="Path" />.</summary>
internal sealed class Link
{
    /// <summary>What it hangs on, or null for the level.</summary>
    public Link? Parent;

    /// <summary>Its place in <see cref="Mechanism.Links" />, or -1 for the level.</summary>
    public int Index = -1;

    /// <summary>How hard it and what it hangs on pull or push at each other, in N. See <see cref="Dynamics.Weigh" />.</summary>
    public double Load;

    /// <summary>The way in which it moves on its parent, or null when it is fixed to it.</summary>
    public Way? Way;

    /// <summary>The ways between the level and this part, from the level outwards.</summary>
    public Way[] Path = [];

    public RigidMotion Motion = RigidMotion.None;

    /// <summary>For the part that carries a machine which nothing joins to the level: how that moves as a whole.</summary>
    public FreeBase? Base;
}

/// <summary>One way to move, which is one unknown number: the angle of a hinge or the place of a slider.</summary>
/// <param name="joint">The joint it comes from.</param>
/// <param name="forward">Whether the farther link is the part of the joint, or else what the part moves on.</param>
internal sealed class Way(MechanismJoint joint, bool forward)
{
    public int Index;

    /// <summary>The number of the link that it moves.</summary>
    public int Link;

    public MechanismJoint Joint => joint;

    public bool Slides => joint.Kind == JointKind.Slider;

    /// <summary>1 when the farther link moves with the number, -1 when it moves against it.</summary>
    public double Sign => forward ? 1 : -1;

    // The axis where it is now.
    public Double3 Axis, Point;

    /// <summary>How fast a point on a farther link moves when this number changes.</summary>
    public Double3 Pull(Double3 point)
    {
        return Slides ? Axis * Sign : Double3.Cross(Axis, point - Point) * Sign;
    }

    /// <summary>How fast a direction on a farther link turns when this number changes.</summary>
    public Double3 Turn(Double3 direction)
    {
        return Slides ? Double3.Zero : Double3.Cross(Axis, direction) * Sign;
    }
}

/// <summary>A joint with everything as it is at rest, in the world.</summary>
internal sealed class MechanismJoint
{
    public required string Name;
    public required JointKind Kind;
    public required Double3 Point, Axis;
    public Link Part = null!, On = null!;
    public (double Least, double Most)? Limits;

    /// <summary>Where the number of the joint is, when it is not simply that of a <see cref="Way" />.</summary>
    public Loop? Loop;

    public Way? Way;
}

/// <summary>
///     Everything that is joined with each other, directly or through other parts. Independent of all other mechanisms.
/// </summary>
/// <remarks>
///     <para>
///         Where a part is, is never added up from small movements. The joints that lead from the level to each part give it from one number per
///         joint, and those numbers are solved again at every step so that all remaining joints, gears and cables fit. So no error can grow, however
///         long a machine runs. (<i>Joint coordinates on a spanning tree, with loop closure on the level of positions by Newton's method.</i>)
///     </para>
///     <para>
///         Forces need the same numbers and the same <see cref="Rule" /> derivatives. See <see cref="Dynamics" />.
///     </para>
/// </remarks>
internal sealed class Mechanism
{
    // The largest turn that is made in one go. Beyond that, a mechanism with two solutions might jump to the other one.
    private const double LargestTurn = 0.25, LargestJump = 0.6;
    private const int MostTries = 24;
    private const double Exact = 1e-12;

    /// <summary>How far off a joint may be when the level itself is not exact, in metres.</summary>
    private const double Acceptable = 1e-5;

    private readonly double[] _start, _before;
    private readonly double[] _values;
    private Schedule? _schedule;
    private double[] _a = [], _b = [], _x = [];

    public Mechanism(Link ground, Link[] links, Way[] ways, Rule[] rules, MechanismJoint[] joints, CamRule[] cams, FreeBase? freeBase = null)
    {
        (Ground, Links, Ways, Rules, Joints, Cams, Base) = (ground, links, ways, rules, joints, cams, freeBase);
        for (var i = 0; i < ways.Length; i++)
        {
            ways[i].Index = i;
        }

        for (var i = 0; i < links.Length; i++)
        {
            links[i].Index = i;
            if (links[i].Way is { } way)
            {
                way.Link = i;
            }
        }

        (_values, _start, _before) = (new double[ways.Length], new double[ways.Length], new double[ways.Length]);
        Place();
    }

    public Link Ground { get; }

    /// <summary>Each after the one it hangs on.</summary>
    public Link[] Links { get; }

    public Way[] Ways { get; }

    public Rule[] Rules { get; }

    public MechanismJoint[] Joints { get; }

    /// <summary>What rides on an outline and can lift off from it, so that it is not one of the <see cref="Rules" />.</summary>
    public CamRule[] Cams { get; }

    /// <summary>How it moves as a whole, or null when something joins it to the level.</summary>
    public FreeBase? Base { get; }

    /// <summary>One number for each way.</summary>
    public double[] Values => _values;

    /// <summary>Whether <see cref="MoveTo" /> fails beyond the limits of a joint. Not where the joint is held there by a force.</summary>
    public bool StopsAtLimits { get; set; } = true;

    /// <summary>The joint that stopped the last movement at its limit, or null.</summary>
    public MechanismJoint? AtLimit { get; private set; }

    /// <summary>The rule that was farthest from being kept when the last movement failed, or null.</summary>
    public Rule? Broken { get; private set; }

    /// <summary>Puts all links where the numbers say.</summary>
    public void Place()
    {
        Place(Links);
    }

    // Only these, each after the one it hangs on.
    private void Place(Link[] links)
    {
        foreach (var link in links)
        {
            var parent = link.Parent!.Motion;
            if (link.Way is not { } way)
            {
                link.Motion = parent;
                continue;
            }

            var joint = way.Joint;
            (way.Axis, way.Point) = (parent.Turned(joint.Axis), parent.Moved(joint.Point));
            var value = _values[way.Index] * way.Sign;
            link.Motion = parent.After(way.Slides ? RigidMotion.Along(joint.Axis * value) : RigidMotion.About(joint.Point, joint.Axis, value));
            if (link.Base is { } free)
            {
                link.Motion = link.Motion.After(free.Before);
            }
        }
    }

    /// <summary>How far a joint has turned or moved.</summary>
    public double ValueOf(MechanismJoint joint)
    {
        return joint.Way is { } way ? _values[way.Index] : joint.Loop?.ValueNow(this) ?? 0;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Moving
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Moves some joints to where they should be, and everything else along.</summary>
    /// <returns>False when it got stuck. Then everything is as far as it came.</returns>
    public bool MoveTo(IReadOnlyList<(MechanismJoint Joint, double Value)> drives)
    {
        (AtLimit, Broken) = (null, null);
        var schedule = ScheduleFor(drives);
        var from = new double[drives.Count];
        var largest = 0.0;
        for (var i = 0; i < from.Length; i++)
        {
            from[i] = ValueOf(drives[i].Joint);
            largest = Math.Max(largest, Math.Abs(drives[i].Value - from[i]));
        }

        var step = schedule.IsLinear ? 1 : 1 / Math.Max(1, Math.Ceiling(largest / LargestTurn));
        var (done, part, smallest) = (0.0, step, step * 1e-4);
        while (done < 1)
        {
            // The last piece ends exactly at the target, not next to it.
            var next = done + part > 1 - 1e-9 ? 1 : done + part;
            _values.CopyTo(_start, 0);
            for (var i = 0; i < from.Length; i++)
            {
                schedule.Targets[i] = next >= 1 ? drives[i].Value : from[i] + (drives[i].Value - from[i]) * next;
            }

            if (Solve(schedule))
            {
                foreach (var rule in Rules)
                {
                    rule.Keep();
                }

                done = next;
                part = Math.Min(part * 2, step);
                continue;
            }

            _start.CopyTo(_values, 0);
            Place();
            part /= 2;
            if (part < smallest)
            {
                return false;
            }
        }

        (AtLimit, Broken) = (null, null);
        return true;
    }

    private Schedule ScheduleFor(IReadOnlyList<(MechanismJoint Joint, double Value)> drives)
    {
        if (_schedule is not { } schedule || !schedule.IsFor(drives))
        {
            _schedule = schedule = new Schedule(this, [.. drives.Select(drive => drive.Joint)]);
        }

        return schedule;
    }

    private bool Solve(Schedule schedule)
    {
        AtLimit = null;
        for (var i = 0; i < schedule.Drives.Length; i++)
        {
            if (schedule.Drives[i].Way is { } way)
            {
                _values[way.Index] = schedule.Targets[i];
            }
            else if (schedule.Loops[i] is { } loop)
            {
                loop.Target = schedule.Targets[i];
            }
        }

        foreach (var sum in schedule.Sums)
        {
            var value = 0.0;
            foreach (var (way, factor) in sum.Parts)
            {
                value += _values[way] * factor;
            }

            _values[sum.Way] = value;
        }

        // Then each group of rules only moves what hangs on its own numbers.
        Place();
        foreach (var block in schedule.Blocks)
        {
            if (!Solve(schedule, block))
            {
                return false;
            }
        }

        foreach (var rule in schedule.Checks)
        {
            Grow(ref _b, rule.Count);
            rule.Residual(this, _b.AsSpan(0, rule.Count));
            if (!(Largest(_b.AsSpan(0, rule.Count)) <= Acceptable))
            {
                Broken = rule;
                return false;
            }
        }

        foreach (var joint in StopsAtLimits ? Joints : [])
        {
            // Being at the limit already is no reason not to go back.
            if (joint.Limits is { } limits && ValueOf(joint) is var value && (value < limits.Least - 1e-9 || value > limits.Most + 1e-9)
                && Math.Abs(value - Math.Clamp(value, limits.Least, limits.Most)) >= Math.Abs(ValueAtStart(joint) - Math.Clamp(ValueAtStart(joint), limits.Least, limits.Most)))
            {
                AtLimit = joint;
                return false;
            }
        }

        return true;
    }

    private double ValueAtStart(MechanismJoint joint)
    {
        return joint.Way is { } way ? _start[way.Index] : joint.Loop?.Kept ?? 0;
    }

    private static double Largest(ReadOnlySpan<double> numbers)
    {
        var largest = 0.0;
        foreach (var number in numbers)
        {
            // A number that is none must not look like a small one.
            largest = Math.Abs(number) <= largest ? largest : Math.Abs(number);
        }

        return largest;
    }

    private bool Solve(Schedule schedule, Block block)
    {
        var (rows, columns) = (block.Rows, block.Ways.Length);
        for (var i = 0; i < columns; i++)
        {
            _before[i] = _values[block.Ways[i]];
        }

        var best = double.PositiveInfinity;
        for (var tries = 0; tries < MostTries; tries++)
        {
            if (tries > 0)
            {
                Place(block.Links);
            }

            Grow(ref _b, rows);
            var row = 0;
            foreach (var rule in block.Rules)
            {
                rule.Residual(this, _b.AsSpan(row, rule.Count));
                row += rule.Count;
            }

            var wrong = Largest(_b.AsSpan(0, rows));
            Broken = wrong > Exact ? Worst(block, wrong) : Broken;
            if (!double.IsFinite(wrong))
            {
                return false;
            }

            if (wrong <= Exact)
            {
                return IsNear(block);
            }

            // The rest is what single precision has left behind, or it does not go at all.
            if (tries > 3 && wrong > best * 0.5)
            {
                return wrong <= Acceptable && IsNear(block);
            }

            best = Math.Min(best, wrong);
            Fill(block, _a = Sized(_a, rows * columns));
            Grow(ref _x, columns);
            LeastSquares.Solve(_a.AsSpan(0, rows * columns), rows, columns, _b.AsSpan(0, rows), _x.AsSpan(0, columns));
            var step = 0.0;
            for (var i = 0; i < columns; i++)
            {
                step = Math.Max(step, Math.Abs(_x[i]));
            }

            // A long step comes from a place where the mechanism can hardly move, and leads to nowhere.
            var size = step > 0.5 ? 0.5 / step : 1;
            for (var i = 0; i < columns; i++)
            {
                _values[block.Ways[i]] -= _x[i] * size;
            }

            if (step <= Exact + LargestValue(block) * 4e-16)
            {
                Place(block.Links);
                return wrong <= Acceptable && IsNear(block);
            }
        }

        return false;
    }

    private Rule Worst(Block block, double wrong)
    {
        var row = 0;
        foreach (var rule in block.Rules)
        {
            if (Largest(_b.AsSpan(row, rule.Count)) >= wrong)
            {
                return rule;
            }

            row += rule.Count;
        }

        return block.Rules[^1];
    }

    private double LargestValue(Block block)
    {
        var largest = 0.0;
        foreach (var way in block.Ways)
        {
            largest = Math.Max(largest, Math.Abs(_values[way]));
        }

        return largest;
    }

    // Two solutions of the same mechanism are far apart, so whoever arrives far away has taken the wrong one.
    private bool IsNear(Block block)
    {
        for (var i = 0; i < block.Ways.Length; i++)
        {
            if (block.Bends[i] && Math.Abs(_values[block.Ways[i]] - _before[i]) > LargestJump)
            {
                return false;
            }
        }

        return true;
    }

    private void Fill(Block block, double[] a)
    {
        var (rows, columns) = (block.Rows, block.Ways.Length);
        Array.Clear(a, 0, rows * columns);
        var row = 0;
        foreach (var rule in block.Rules)
        {
            for (var i = 0; i < rule.Ways.Length; i++)
            {
                var column = block.ColumnOf(rule.Ways[i].Index);
                if (column >= 0)
                {
                    rule.Slope(this, i, a.AsSpan(column * rows + row, rule.Count));
                }
            }

            row += rule.Count;
        }
    }

    private static void Grow(ref double[] numbers, int size)
    {
        numbers = Sized(numbers, size);
    }

    private static double[] Sized(double[] numbers, int size)
    {
        return numbers.Length >= size ? numbers : new double[Math.Max(size, 16)];
    }

    // ---------------------------------------------------------------------------------------------------------
    // Speeds, and what can move at all
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>How fast every number changes when some joints move with these speeds.</summary>
    /// <param name="drives">The joints and their speeds.</param>
    /// <param name="speeds">Gets a speed for each way.</param>
    /// <param name="rules">All rules, or some of them to find out which are to blame.</param>
    /// <returns>How much the rules contradict the speeds. More than nearly nothing means that it is locked.</returns>
    public double Speeds(IReadOnlyList<(MechanismJoint Joint, double Speed)> drives, double[] speeds, IReadOnlyList<Rule>? rules = null)
    {
        rules ??= Rules;
        Array.Clear(speeds);
        var isKnown = new bool[Ways.Length];
        var waiting = rules.ToList();
        foreach (var (joint, speed) in drives)
        {
            if (joint.Way is { } way)
            {
                (isKnown[way.Index], speeds[way.Index]) = (true, speed);
            }
            else if (joint.Loop is { } loop)
            {
                waiting.Add(new Drive(loop) { Speed = speed });
            }
        }

        // One after the other as long as only one number is missing, and the rest together. A long row of gears is quick this way.
        var worst = 0.0;
        for (var found = true; found;)
        {
            found = false;
            for (var i = 0; i < waiting.Count; i++)
            {
                if (waiting[i].Factors is not { } factors)
                {
                    continue;
                }

                var (missing, sum) = (-1, 0.0);
                for (var k = 0; k < factors.Length && missing != -2; k++)
                {
                    var way = waiting[i].Ways[k].Index;
                    if (Math.Abs(factors[k]) < 1e-9)
                    {
                        continue;
                    }

                    sum += isKnown[way] ? factors[k] * speeds[way] : 0;
                    missing = isKnown[way] ? missing : missing == -1 ? k : -2;
                }

                if (missing == -2)
                {
                    continue;
                }

                if (missing >= 0)
                {
                    var way = waiting[i].Ways[missing].Index;
                    (speeds[way], isKnown[way]) = (-sum / factors[missing], true);
                }
                else
                {
                    worst = Math.Max(worst, Math.Abs(sum));
                }

                waiting.RemoveAt(i--);
                found = true;
            }
        }

        var columns = Ways.Where(way => !isKnown[way.Index]).ToArray();
        var columnOf = new int[Ways.Length];
        Array.Fill(columnOf, -1);
        for (var i = 0; i < columns.Length; i++)
        {
            columnOf[columns[i].Index] = i;
        }

        foreach (var rule in waiting.Where(rule => rule.Ways.All(way => isKnown[way.Index])).ToList())
        {
            // Nothing is left that could give way.
            var (sum, slope) = (new double[rule.Count], new double[rule.Count]);
            for (var i = 0; i < rule.Ways.Length; i++)
            {
                rule.Slope(this, i, slope);
                for (var k = 0; k < sum.Length; k++)
                {
                    sum[k] += slope[k] * speeds[rule.Ways[i].Index];
                }
            }

            sum[0] -= rule.Push;
            worst = Math.Max(worst, Largest(sum));
            waiting.Remove(rule);
        }

        foreach (var (together, unknown) in Schedule.Together(waiting, columnOf, columns.Length))
        {
            var rows = together.Sum(rule => rule.Count);
            var place = unknown.Select((column, index) => (column, index)).ToDictionary(pair => pair.column, pair => pair.index);
            var (a, b, x, slope) = (new double[rows * unknown.Count], new double[rows], new double[unknown.Count], new double[6]);
            var row = 0;
            foreach (var rule in together)
            {
                b[row] += rule.Push;
                for (var i = 0; i < rule.Ways.Length; i++)
                {
                    rule.Slope(this, i, slope.AsSpan(0, rule.Count));
                    Enter(rule.Ways[i].Index, rule.Count);
                }

                row += rule.Count;
            }

            var rank = LeastSquares.Solve(a, rows, unknown.Count, b, x);
            worst = Math.Max(worst, Largest(b.AsSpan(rank)));
            foreach (var (column, index) in place)
            {
                speeds[columns[column].Index] = x[index];
            }

            void Enter(int way, int count)
            {
                for (var k = 0; k < count; k++)
                {
                    if (columnOf[way] < 0)
                    {
                        b[row + k] -= slope[k] * speeds[way];
                    }
                    else
                    {
                        a[place[columnOf[way]] * rows + row + k] = slope[k];
                    }
                }
            }
        }

        return worst;
    }

    /// <summary>The independent ways in which everything can move from here, each with a speed for every way.</summary>
    public double[][] Freedom(IReadOnlyList<Rule>? rules = null)
    {
        rules ??= Rules;
        return LeastSquares.Freedom(Slopes(rules), rules.Sum(rule => rule.Count), Ways.Length);
    }

    /// <summary>How much every expression of some rules changes with every number, column after column as in <see cref="LeastSquares" />.</summary>
    public double[] Slopes(IReadOnlyList<Rule> rules)
    {
        var rows = rules.Sum(rule => rule.Count);
        var a = new double[rows * Ways.Length];
        var row = 0;
        foreach (var rule in rules)
        {
            for (var i = 0; i < rule.Ways.Length; i++)
            {
                rule.Slope(this, i, a.AsSpan(rule.Ways[i].Index * rows + row, rule.Count));
            }

            row += rule.Count;
        }

        return a;
    }

    /// <summary>How fast a joint moves when the ways have these speeds.</summary>
    public double SpeedOf(MechanismJoint joint, double[] speeds)
    {
        return joint.Way is { } way ? speeds[way.Index]
            : joint.Loop is { } loop ? loop.Ways.Select((other, i) => loop.ValueSlope(i) * speeds[other.Index]).Sum() : 0;
    }

    // ---------------------------------------------------------------------------------------------------------
    // By hand
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Brings a point of a link as near to a target as everything allows.</summary>
    /// <param name="link">What is held.</param>
    /// <param name="point">Where it is held, at rest.</param>
    /// <param name="target">Where that should go.</param>
    /// <returns>How far away it still is.</returns>
    public double Pull(Link link, Double3 point, Double3 target)
    {
        const int mostSteps = 60;
        const double farthest = 0.15, enough = 1e-6;
        (AtLimit, Broken) = (null, null);
        var none = Array.Empty<(MechanismJoint, double)>();
        var distance = (target - link.Motion.Moved(point)).Length;
        for (var tries = 0; tries < mostSteps && distance > enough; tries++)
        {
            var place = link.Motion.Moved(point);
            var free = Freedom();
            // A little resistance, so that pulling straight at an axis does not make it spin.
            var (rows, columns) = (3 + free.Length, free.Length);
            if (columns == 0)
            {
                break;
            }

            var (a, b, x) = (new double[rows * columns], new double[rows], new double[columns]);
            var strongest = 0.0;
            for (var j = 0; j < columns; j++)
            {
                var pull = Double3.Zero;
                foreach (var way in link.Path)
                {
                    pull += way.Pull(place) * free[j][way.Index];
                }

                (a[j * rows], a[j * rows + 1], a[j * rows + 2]) = (pull.X, pull.Y, pull.Z);
                strongest = Math.Max(strongest, pull.Length);
            }

            if (strongest < 1e-9)
            {
                break;
            }

            for (var j = 0; j < columns; j++)
            {
                a[j * rows + 3 + j] = strongest * 0.01;
            }

            var wanted = target - place;
            (b[0], b[1], b[2]) = (wanted.X, wanted.Y, wanted.Z);
            LeastSquares.Solve(a, rows, columns, b, x);
            var change = new double[Ways.Length];
            for (var i = 0; i < change.Length; i++)
            {
                for (var j = 0; j < columns; j++)
                {
                    change[i] += free[j][i] * x[j];
                }
            }

            var longest = Largest(change);
            var size = longest > farthest ? farthest / longest : 1;
            var better = false;
            var before = (double[])_values.Clone();
            for (var half = 0; half < 8 && !better; half++, size /= 2)
            {
                for (var i = 0; i < change.Length; i++)
                {
                    _values[i] = before[i] + change[i] * size;
                }

                before.CopyTo(_start, 0);
                if (Solve(ScheduleFor(none)))
                {
                    var now = (target - link.Motion.Moved(point)).Length;
                    // Less than this is not worth a step: it is as near as it gets.
                    if (now < distance - 1e-9)
                    {
                        better = true;
                        distance = now;
                        continue;
                    }
                }

                before.CopyTo(_values, 0);
                Place();
            }

            if (!better)
            {
                break;
            }

            foreach (var rule in Rules)
            {
                rule.Keep();
            }
        }

        AtLimit = distance > enough ? AtLimit : null;
        Broken = null;
        return distance;
    }

    /// <summary>Goes back to numbers from before.</summary>
    /// <param name="values">For each way.</param>
    /// <param name="around">For each rule. See <see cref="Rule.Around" />.</param>
    public void Restore(double[] values, double[] around)
    {
        values.CopyTo(_values, 0);
        for (var i = 0; i < Rules.Length; i++)
        {
            Rules[i].Around = around[i];
        }

        Place();
    }
}
