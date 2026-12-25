//
// Pushes.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Engine;

/// <summary>
///     Finds what works suddenly or only up to a limit: motors with a strongest force, friction, the ends of joints, hands, and loose things that touch a part. All of
///     them at once, because each depends on the others: a crate that is pressed against a wall stops the motor behind it in the same moment.
/// </summary>
/// <remarks>
///     Each is a row: a speed that should become something, and the least and the most it may be pushed with for that. (<i>A mixed linear complementarity problem.
///     Going through the rows one by one finds which are at their limit, by projected Gauss-Seidel; then the others are solved exactly in one go. Without the second, a
///     heavy machine that presses on something light would take thousands of rounds.</i>)
/// </remarks>
internal sealed partial class Pushes
{
    // Slower than this, nothing bounces. The loose things do the same among themselves.
    private const double LeastBounce = 0.4;

    // What is a little inside of something else is pushed out of it, but not shot.
    private const double Slack = 0.0005, FastestOut = 0.3, OutPerStep = 0.1;

    // What a part of a free machine will still be farther away from than this at the end does not push it. In metres.
    private const double Far = 0.005;

    // With more rows, solving them in one go takes longer than it is worth.
    private const int MostAtOnce = 160;

    private const int MostRounds = 40;

    private const int BrakeKind = 1;

    // In metres or radians per second.
    private const double Enough = 1e-10;

    // In newtons, at one point. Only what an exact motor presses against something that cannot move gets there, and nothing would stop it.
    private const double Hardest = 1e9;

    // How much faster a motor makes its joint in a second when it takes it back from a hand, in metres or radians per second. More than any weight takes, but the end of
    // the joint is stronger.
    private const double Return = 5000;

    // A throw is as good as exact. It has to give way a little, because a point on a hinge cannot go in all three directions.
    private const double ThrowGives = 1e-6;

    // Slower than this, nothing pulls a motor backwards. Where a joint is at its end already, its brake must not begin to push against that: only rounding would
    // say how hard, a little more at each step.
    private const double Backwards = 1e-9;

    private struct Row
    {
        public Dynamics? Machine;

        // Where in _numbers its own numbers and those of the answer are, one for each open way of the machine; and where the machine's changes of speed are.
        public int Own, Answer, Open, Change;

        // The same for a second machine, where two of them touch.
        public Dynamics? Against;
        public int AgainstOwn, AgainstAnswer, AgainstOpen, AgainstChange;
        public int Thing, Other;
        public Double3 Along, Arm, OtherArm, Turn, OtherTurn;

        /// <summary>The speed without any pushes, and the one that it should have.</summary>
        public double Speed, Target;

        public double Low, High, Soft, Push, Ease;

        /// <summary>For friction in a contact: the row of the contact, and how much of its push this can have.</summary>
        public int Normal;

        public double Grip;

        public bool IsContact;

        /// <summary>While they are solved at once: how much its push changes, and for friction that is at its limit in which direction.</summary>
        public double Step;

        public int Slides;

        /// <summary>For something in a joint.</summary>
        public ForceJoint? Joint;

        /// <summary>For something that rides on an outline: where they touch at the end. <see cref="Kind" /> is the number of the place then.</summary>
        public CamRule? Cam;

        public CamPlace Place;

        /// <summary>For a hand. <see cref="Kind" /> is the axis then.</summary>
        public HandPull? Hand;

        public int Kind;
    }

    private readonly List<double> _numbers = [];
    private readonly List<int> _free = [];
    private Row[] _rows = new Row[64];
    private (Double3 Speed, Double3 Turning)[] _things = [];
    private double[] _table = [], _right = [];
    private int _count;

    // The first of the three rows of each point, or -1 when it does not matter.
    private int[] _firstOf = [];

    /// <summary>Changes the speeds of machines, and of the loose things that touch them, so that everything holds.</summary>
    /// <param name="machines">After <see cref="Dynamics.Fall" /> and <see cref="Dynamics.Settle" />.</param>
    /// <param name="touching">What touches them, or null.</param>
    /// <param name="partOf">Which link of which machine a part is.</param>
    /// <param name="time">How long the part of the step is.</param>
    /// <param name="before">For each point of a free machine how far apart both were when it began. The points say how far apart they would be at the end.</param>
    public void Solve(IReadOnlyList<Dynamics> machines, Touching? touching, Func<MovingPart, (Dynamics Machine, Link Link)?> partOf, double time, ReadOnlySpan<double> before = default)
    {
        _count = 0;
        _numbers.Clear();
        var changes = machines.Count <= 64 ? stackalloc int[machines.Count] : new int[machines.Count];
        for (var i = 0; i < machines.Count; i++)
        {
            changes[i] = Reserve(machines[i].Open);
            foreach (var joint in machines[i].Joints)
            {
                AddJoint(machines[i], changes[i], joint, false, time);
            }
        }

        for (var i = 0; i < machines.Count; i++)
        {
            foreach (var cam in machines[i].Mechanism.Cams)
            {
                AddCam(machines[i], changes[i], cam, time);
            }
        }

        // The brakes come after everything else in the machines, so that they only hold what the ends of the joints do not.
        for (var i = 0; i < machines.Count; i++)
        {
            foreach (var joint in machines[i].Joints)
            {
                AddJoint(machines[i], changes[i], joint, true, time);
            }
        }

        for (var i = 0; i < machines.Count; i++)
        {
            foreach (var hand in machines[i].Hands)
            {
                AddHand(machines[i], changes[i], hand, time);
            }
        }

        if (touching != null)
        {
            var points = CollectionsMarshal.AsSpan(touching.Points);
            _firstOf = _firstOf.Length >= points.Length ? _firstOf : new int[points.Length * 2];
            for (var i = 0; i < points.Length; i++)
            {
                var (side, change) = SideOf(points[i].Part, changes);
                var (own, ownChange) = SideOf(points[i].Own, changes);
                _firstOf[i] = own != null && points[i].Gap > Far ? -1 : _count;
                if (_firstOf[i] >= 0)
                {
                    AddPoint(CollectionsMarshal.AsSpan(touching.Things), points[i], side, change, own, ownChange, time, own == null ? 0 : before[i]);
                }
            }
        }

        var things = touching == null ? [] : CollectionsMarshal.AsSpan(touching.Things);
        _things = _things.Length >= things.Length ? _things : new (Double3, Double3)[things.Length * 2];
        Array.Clear(_things);
        for (var i = 0; i < _count; i++)
        {
            if (_rows[i].Ease > 0 && _rows[i].Push != 0)
            {
                Apply(_rows[i], _rows[i].Push, things);
            }
        }

        if (!IsFree(machines) || !SolveTogether(things))
        {
            Solve(things);
        }

        for (var i = 0; i < things.Length; i++)
        {
            things[i].Speed += _things[i].Speed;
            things[i].Turning += _things[i].Turning;
        }

        for (var i = 0; i < _count; i++)
        {
            ref var row = ref _rows[i];
            if (row.Joint is { } joint)
            {
                joint.Last[row.Kind] = row.Push;
                joint.AllPush += row.Push;
                joint.MotorPush += row.Kind == 0 ? row.Push : 0;
            }
            else if (row is { Cam: { } cam, Machine: { } pushed })
            {
                cam.Last[row.Kind] = row.Push;
                cam.AllPush += row.Push;
                cam.Pushes |= row.Push > 0;
                var (last, start) = (row.Place, IsSame(cam.Start, row.Place) ? cam.Start!.Value : row.Place);
                foreach (var place in (ReadOnlySpan<CamPlace>)[start, last])
                {
                    pushed.Note(cam.Part, place.Own, place.Push * (row.Push / 2));
                    pushed.Note(cam.On, place.Other, place.Push * (row.Push / -2));
                }
            }
            else if (row is { Hand: { } hand, Machine: { } held })
            {
                hand.Last[row.Kind] = row.Push;
                held.Note(hand.Link, hand.Link.Motion.Moved(hand.AtRest), row.Along * row.Push);
            }
        }

        if (touching != null)
        {
            var points = CollectionsMarshal.AsSpan(touching.Points);
            for (var i = 0; i < points.Length; i++)
            {
                var push = Double3.Zero;
                for (var k = 0; k < 3 && _firstOf[i] >= 0; k++)
                {
                    push += _rows[_firstOf[i] + k].Along * _rows[_firstOf[i] + k].Push;
                }

                points[i].Push = push;
                if (points[i].Part is { } part && partOf(part) is { } side)
                {
                    side.Machine.Note(side.Link, points[i].At, -push);
                }

                if (points[i].Own is { } own && partOf(own) is { } pushed)
                {
                    pushed.Machine.Note(pushed.Link, points[i].At, push);
                }
            }
        }

        for (var i = 0; i < machines.Count; i++)
        {
            machines[i].Push(CollectionsMarshal.AsSpan(_numbers).Slice(changes[i], machines[i].Open), time);
        }

        return;

        ((Dynamics Machine, Link Link)? Side, int Change) SideOf(MovingPart? part, ReadOnlySpan<int> changes)
        {
            var (side, change) = (part == null ? null : partOf(part), 0);
            for (var k = 0; k < machines.Count && side != null; k++)
            {
                change = machines[k] == side.Value.Machine ? changes[k] : change;
            }

            return (side, change);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // The rows
    // ---------------------------------------------------------------------------------------------------------

    private int Reserve(int count)
    {
        var at = _numbers.Count;
        CollectionsMarshal.SetCount(_numbers, at + count);
        CollectionsMarshal.AsSpan(_numbers)[at..].Clear();
        return at;
    }

    private ref Row Add()
    {
        if (_count == _rows.Length)
        {
            Array.Resize(ref _rows, _count * 2);
        }

        ref var row = ref _rows[_count++];
        row = new Row { Thing = -1, Other = -1, Normal = -1 };
        return ref row;
    }

    private void AddJoint(Dynamics machine, int change, ForceJoint joint, bool isBrake, double time)
    {
        var speed = machine.SpeedOf(joint.Joint);
        if (isBrake)
        {
            // What is too heavy for a motor stands still and does not pull it backwards. A hand may.
            if (machine.Hands.Count == 0 && !joint.IsReturning && joint is { Speed: { } way and not 0, IsExact: false } && joint.SpeedBefore * Math.Sign(way) > -1e-7)
            {
                Add(BrakeKind, 0, way > 0 ? 0 : double.NegativeInfinity, way > 0 ? double.PositiveInfinity : 0);
            }

            return;
        }

        if (joint is { Speed: { } wanted, IsExact: false })
        {
            var most = joint.IsReturning ? double.PositiveInfinity : joint.Strongest * time;
            Add(0, wanted, -most, most);
        }

        if (joint.Friction > 0)
        {
            Add(2, 0, -joint.Friction * time, joint.Friction * time);
        }

        if (joint.Damping > 0)
        {
            Add(3, 0, double.NegativeInfinity, double.PositiveInfinity, 1 / (joint.Damping * time));
        }

        if (joint.Joint.Limits is { } limits)
        {
            // Always, because the motors and what touches it can push it there. Only one of the two can be near.
            var (now, value) = (joint.Before, machine.Mechanism.ValueOf(joint.Joint));
            var (first, last) = (Math.Min(value, now + speed * time), Math.Max(value, now + speed * time));
            if (first - limits.Least < limits.Most - last)
            {
                Add(4, Math.Min(0, (limits.Least - now) / time), 0, double.PositiveInfinity);
            }
            else
            {
                Add(4, Math.Max(0, (limits.Most - now) / time), double.NegativeInfinity, 0);
            }
        }

        void Add(int kind, double target, double low, double high, double soft = 0)
        {
            ref var row = ref this.Add();
            (row.Joint, row.Kind, row.Speed, row.Target, row.Low, row.High, row.Soft) = (joint, kind, speed, target, low, high, soft);
            var ways = machine.Mechanism.Ways.Length;
            var slope = ways <= 128 ? stackalloc double[ways] : new double[ways];
            slope.Clear();
            Dynamics.AddSlope(joint.Joint, 1, slope);
            Connect(ref row, machine, change, slope);
            if (row.Machine == null)
            {
                // An exact motor moves it whatever this does, so it works with all it has against the movement.
                var missing = target - speed;
                row.Push = kind == 3 ? -speed / soft : Math.Abs(missing) < 1e-9 ? 0 : missing > 0 ? high : low;
                row.Push = double.IsFinite(row.Push) ? row.Push : 0;
                (row.Low, row.High) = (row.Push, row.Push);
                return;
            }

            if (double.IsInfinity(high) && joint.IsReturning && kind == 0)
            {
                (low, high) = (-Return * time / row.Ease, Return * time / row.Ease);
                (row.Low, row.High) = (low, high);
            }

            // A brake lets go by half each time and takes hold again of what nothing else holds. Otherwise it would stay clamped against the end of a joint.
            row.Push = Math.Clamp(joint.Last[kind] * (kind == BrakeKind ? 0.5 : 1), low, high);
        }
    }

    // Whether both are the same place a moment apart, and not another side of the outline.
    private static bool IsSame(CamPlace? before, in CamPlace now)
    {
        return before is { } place && Double3.Dot(place.Push, now.Push) > 0.9;
    }

    // An outline pushes what rides on it away, but never pulls it. All that time it pushes in the direction between the first and the last, and at the end nothing goes into
    // it any more. That way what goes around a bend keeps its energy, and not only nearly.
    private void AddCam(Dynamics machine, int change, CamRule cam, double time)
    {
        var ways = machine.Mechanism.Ways.Length;
        var slope = ways <= 128 ? stackalloc double[ways] : new double[ways];
        var push = ways <= 128 ? stackalloc double[ways] : new double[ways];
        var count = cam.Look(cam.Size * CamRule.Beside);
        for (var i = 0; i < count; i++)
        {
            ref var row = ref Add();
            var place = cam.Place(i);
            (row.Cam, row.Kind, row.Place, row.High) = (cam, i, place, Hardest * time);
            cam.SlopeAt(place, slope);
            slope.CopyTo(push);
            for (var k = 0; k < ways; k++)
            {
                row.Speed += slope[k] * machine.Speeds[k];
                push[k] = IsSame(cam.Start, place) ? (slope[k] + cam.StartSlope[k]) / 2 : slope[k];
            }

            // As fast as it takes to be just there at the end. It is never shot out.
            row.Target = Math.Min(0, row.Speed - 2 * place.Gap / time);
            Connect(ref row, machine, change, slope, push);
            row.Push = row.Machine == null ? 0 : Math.Clamp(cam.Last[i], 0, row.High);
        }
    }

    // A spring that is as strong in all three directions as what is held needs in the one where it is lightest. In the others the joints hold it.
    private void AddHand(Dynamics machine, int change, HandPull hand, double time)
    {
        var at = hand.Link.Motion.Moved(hand.AtRest);
        var ways = machine.Mechanism.Ways.Length;
        var slope = ways <= 128 ? stackalloc double[ways] : new double[ways];
        var (first, lightest) = (_count, 0.0);
        for (var axis = 0; axis < 3; axis++)
        {
            ref var row = ref Add();
            (row.Hand, row.Kind, row.Along) = (hand, axis, new Double3(axis == 0 ? 1 : 0, axis == 1 ? 1 : 0, axis == 2 ? 1 : 0));
            slope.Clear();
            foreach (var way in hand.Link.Path)
            {
                slope[way.Index] = Double3.Dot(row.Along, way.Pull(at));
                row.Speed += slope[way.Index] * machine.Speeds[way.Index];
            }

            Connect(ref row, machine, change, slope);
            lightest = Math.Max(lightest, row.Ease);
        }

        if (lightest <= 0)
        {
            return; // Held on its axis, or by something that no hand can move.
        }

        var (soft, target, most) = (lightest * ThrowGives, hand.Speed, double.PositiveInfinity);
        if (hand.Target is { } wanted)
        {
            // With the force that it has at the end of this part of the step, so that it never trembles.
            const double beat = HandFeel.Quickness * Math.Tau;
            var (stiff, calm) = (beat * beat / lightest, 2 * beat / lightest);
            soft = 1 / (time * (calm + time * stiff));
            target = (wanted - at) * (stiff / (calm + time * stiff));
            target = target.Length > HandFeel.Fastest ? target * (HandFeel.Fastest / target.Length) : target;
            most = HandFeel.Strength / lightest * time;
        }

        for (var axis = 0; axis < 3; axis++)
        {
            ref var row = ref _rows[first + axis];
            if (row.Machine != null)
            {
                (row.Target, row.Soft, row.Low, row.High) = (Double3.Dot(row.Along, target), soft, -most, most);
                row.Push = Math.Clamp(hand.Last[axis], -most, most);
            }
        }
    }

    // How the machine answers to a push along the row. Without a machine in the row it does not answer at all. It may be pushed in a slightly other direction than its speed is
    // looked at.
    private void Connect(ref Row row, Dynamics machine, int change, ReadOnlySpan<double> slope, ReadOnlySpan<double> push = default)
    {
        row.Open = machine.Open;
        row.Own = Reserve(row.Open);
        row.Answer = Reserve(row.Open);
        var numbers = CollectionsMarshal.AsSpan(_numbers);
        var own = numbers.Slice(row.Own, row.Open);
        var answer = numbers.Slice(row.Answer, row.Open);
        machine.ToOpen(slope, own);
        var (all, open) = (0.0, 0.0);
        foreach (var number in slope)
        {
            all += number * number;
        }

        foreach (var number in own)
        {
            open += number * number;
        }

        if (open <= all * 1e-12)
        {
            return;
        }

        if (push.IsEmpty)
        {
            own.CopyTo(answer);
        }
        else
        {
            machine.ToOpen(push, answer);
        }

        machine.Give(answer);
        (row.Machine, row.Change) = (machine, change);
        for (var i = 0; i < own.Length; i++)
        {
            row.Ease += own[i] * answer[i];
        }
    }

    private void AddPoint(ReadOnlySpan<TouchingThing> things, in TouchingPoint point, (Dynamics Machine, Link Link)? side, int change, (Dynamics Machine, Link Link)? own, int ownChange, double time, double before)
    {
        Double3 speed;
        if (own is { } free)
        {
            speed = free.Machine.SpeedAt(free.Link, point.At) - point.Speed;
        }
        else
        {
            ref readonly var thing = ref things[point.Thing];
            speed = thing.Speed + Double3.Cross(thing.Turning, point.At - thing.Middle) - point.Speed;
        }

        if (point.Other >= 0)
        {
            ref readonly var other = ref things[point.Other];
            speed -= other.Speed + Double3.Cross(other.Turning, point.At - other.Middle);
        }

        if (side is { } known)
        {
            foreach (var way in known.Link.Path)
            {
                speed -= way.Pull(point.At) * known.Machine.Speeds[way.Index];
            }
        }

        // The sideways push goes against the way it slides, and only the rest of it, if any, across.
        var normal = point.Normal;
        var toward = Double3.Dot(speed, normal);
        var slide = speed - normal * toward;
        var (first, second) = PolygonMath.PlaneAxes(normal);
        if (slide.Length > 1e-6)
        {
            first = slide / slide.Length;
            second = Double3.Cross(normal, first);
        }

        // A free machine is pushed so that it just touches at the end. The push works evenly all that time, so half of the speed that it gives counts.
        var target = own != null ? Math.Max(Math.Min(0, toward - 2 * point.Gap / time), OutOf(before)) : point.Gap > 0 ? -point.Gap / time : OutOf(point.Gap);
        if (point.Bounciness > 0 && toward < -LeastBounce && (own != null ? point.Gap : point.Gap + toward * time) < 0)
        {
            target = -toward * point.Bounciness;
        }

        var row = _count;
        Add(things, point, normal, toward, target, -1, 0);
        Add(things, point, first, Double3.Dot(speed, first), 0, row, point.Friction);
        Add(things, point, second, Double3.Dot(speed, second), 0, row, point.Friction);
        return;

        double OutOf(double gap)
        {
            return gap > 0 ? double.NegativeInfinity : Math.Min(FastestOut, Math.Max(0, -gap - Slack) * OutPerStep / time);
        }

        void Add(ReadOnlySpan<TouchingThing> things, in TouchingPoint point, Double3 along, double speed, double target, int contact, double grip)
        {
            ref var row = ref this.Add();
            (row.Along, row.Speed, row.Target, row.Normal, row.Grip, row.Thing, row.Other) = (along, speed, target, contact, grip, point.Thing, point.Other);
            (row.IsContact, row.High) = (contact < 0, contact < 0 ? Hardest * time : 0);
            if (side is { } known)
            {
                var ways = known.Machine.Mechanism.Ways.Length;
                var slope = ways <= 128 ? stackalloc double[ways] : new double[ways];
                slope.Clear();
                foreach (var way in known.Link.Path)
                {
                    slope[way.Index] = -Double3.Dot(along, way.Pull(point.At));
                }

                Connect(ref row, known.Machine, change, slope);
            }

            if (own is { } free)
            {
                (row.Against, row.AgainstOwn, row.AgainstAnswer, row.AgainstOpen, row.AgainstChange) = (row.Machine, row.Own, row.Answer, row.Open, row.Change);
                row.Machine = null;
                var ways = free.Machine.Mechanism.Ways.Length;
                var slope = ways <= 128 ? stackalloc double[ways] : new double[ways];
                slope.Clear();
                foreach (var way in free.Link.Path)
                {
                    slope[way.Index] = Double3.Dot(along, way.Pull(point.At));
                }

                Connect(ref row, free.Machine, ownChange, slope);
            }
            else
            {
                ref readonly var thing = ref things[point.Thing];
                row.Arm = Double3.Cross(point.At - thing.Middle, along);
                row.Turn = thing.Ease * row.Arm;
                row.Ease += thing.Lightness + Double3.Dot(row.Arm, row.Turn);
            }

            if (point.Other >= 0)
            {
                ref readonly var other = ref things[point.Other];
                row.OtherArm = Double3.Cross(point.At - other.Middle, along);
                row.OtherTurn = other.Ease * row.OtherArm;
                row.Ease += other.Lightness + Double3.Dot(row.OtherArm, row.OtherTurn);
            }

            row.Push = Double3.Dot(point.Push, along);
            row.Push = contact < 0 ? Math.Max(0, row.Push) : Math.Clamp(row.Push, -grip * _rows[contact].Push, grip * _rows[contact].Push);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Solving them
    // ---------------------------------------------------------------------------------------------------------

    private void Apply(in Row row, double push, ReadOnlySpan<TouchingThing> things)
    {
        if (row.Machine != null)
        {
            var numbers = CollectionsMarshal.AsSpan(_numbers);
            for (var i = 0; i < row.Open; i++)
            {
                numbers[row.Change + i] += numbers[row.Answer + i] * push;
            }
        }

        if (row.Against != null)
        {
            var numbers = CollectionsMarshal.AsSpan(_numbers);
            for (var i = 0; i < row.AgainstOpen; i++)
            {
                numbers[row.AgainstChange + i] += numbers[row.AgainstAnswer + i] * push;
            }
        }

        if (row.Thing >= 0)
        {
            ref var change = ref _things[row.Thing];
            change = (change.Speed + row.Along * (things[row.Thing].Lightness * push), change.Turning + row.Turn * push);
        }

        if (row.Other >= 0)
        {
            ref var change = ref _things[row.Other];
            change = (change.Speed - row.Along * (things[row.Other].Lightness * push), change.Turning - row.OtherTurn * push);
        }
    }

    // How far the speed of a row is from what it should be, with all pushes.
    private double Missing(in Row row)
    {
        var speed = row.Speed - row.Target + row.Soft * row.Push;
        if (row.Machine != null)
        {
            var numbers = CollectionsMarshal.AsSpan(_numbers);
            for (var i = 0; i < row.Open; i++)
            {
                speed += numbers[row.Own + i] * numbers[row.Change + i];
            }
        }

        if (row.Against != null)
        {
            var numbers = CollectionsMarshal.AsSpan(_numbers);
            for (var i = 0; i < row.AgainstOpen; i++)
            {
                speed += numbers[row.AgainstOwn + i] * numbers[row.AgainstChange + i];
            }
        }

        if (row.Thing >= 0)
        {
            speed += Double3.Dot(row.Along, _things[row.Thing].Speed) + Double3.Dot(row.Arm, _things[row.Thing].Turning);
        }

        if (row.Other >= 0)
        {
            speed -= Double3.Dot(row.Along, _things[row.Other].Speed) + Double3.Dot(row.OtherArm, _things[row.Other].Turning);
        }

        return speed;
    }

    // How much faster one row gets by a push of 1 in another.
    private double Between(in Row row, in Row pushed, ReadOnlySpan<TouchingThing> things)
    {
        var speed = 0.0;
        if (row.Machine != null && row.Machine == pushed.Machine)
        {
            var numbers = CollectionsMarshal.AsSpan(_numbers);
            for (var i = 0; i < row.Open; i++)
            {
                speed += numbers[row.Own + i] * numbers[pushed.Answer + i];
            }
        }

        if (row.Against != null || pushed.Against != null)
        {
            speed += BetweenAgainst(row, pushed);
        }

        speed += Side(row.Thing, row.Arm, pushed, things, row.Along);
        return speed - Side(row.Other, row.OtherArm, pushed, things, row.Along);

        static double Side(int thing, Double3 arm, in Row pushed, ReadOnlySpan<TouchingThing> things, Double3 along)
        {
            return thing < 0 ? 0
                : thing == pushed.Thing ? Double3.Dot(along, pushed.Along) * things[thing].Lightness + Double3.Dot(arm, pushed.Turn)
                : thing == pushed.Other ? -Double3.Dot(along, pushed.Along) * things[thing].Lightness - Double3.Dot(arm, pushed.OtherTurn)
                : 0;
        }
    }

    // The same for the second machines of both rows.
    private double BetweenAgainst(in Row row, in Row pushed)
    {
        var speed = 0.0;
        if (row.Machine != null && row.Machine == pushed.Against)
        {
            speed += Dot(row.Own, pushed.AgainstAnswer, row.Open);
        }

        if (row.Against != null && row.Against == pushed.Machine)
        {
            speed += Dot(row.AgainstOwn, pushed.Answer, row.AgainstOpen);
        }

        if (row.Against != null && row.Against == pushed.Against)
        {
            speed += Dot(row.AgainstOwn, pushed.AgainstAnswer, row.AgainstOpen);
        }

        return speed;

        double Dot(int own, int answer, int count)
        {
            var sum = 0.0;
            var numbers = CollectionsMarshal.AsSpan(_numbers);
            for (var i = 0; i < count; i++)
            {
                sum += numbers[own + i] * numbers[answer + i];
            }

            return sum;
        }
    }

    private void Solve(ReadOnlySpan<TouchingThing> things)
    {
        for (var round = 0; round < MostRounds; round++)
        {
            var change = Round(things);
            if (_count <= 1 || (change <= Enough && round > 0))
            {
                return;
            }

            Round(things);
            if (_count <= MostAtOnce)
            {
                AtOnce(things);
            }
        }
    }

    // One round through all rows. Returns the largest change of a speed.
    private double Round(ReadOnlySpan<TouchingThing> things)
    {
        var most = 0.0;
        for (var i = 0; i < _count; i++)
        {
            ref var row = ref _rows[i];
            if (row.Ease <= 0)
            {
                continue;
            }

            Limit(ref row);
            var missing = Missing(row);
            if (row is { Kind: BrakeKind, Joint: not null, Push: 0 } && Math.Abs(missing) < Backwards)
            {
                continue;
            }

            var change = Math.Clamp(row.Push - missing / (row.Ease + row.Soft), row.Low, row.High) - row.Push;
            if (change != 0)
            {
                row.Push += change;
                Apply(row, change, things);
                most = Math.Max(most, Math.Abs(change) * row.Ease);
            }
        }

        return most;
    }

    private void Limit(ref Row row)
    {
        if (row.Normal >= 0)
        {
            row.High = row.Grip * _rows[row.Normal].Push;
            row.Low = -row.High;
        }
    }

    // Solves those that are not at a limit exactly. When one comes to its limit on the way it stays there, and the others are solved again.
    private void AtOnce(ReadOnlySpan<TouchingThing> things)
    {
        _free.Clear();
        for (var i = 0; i < _count; i++)
        {
            ref var row = ref _rows[i];
            Limit(ref row);
            row.Slides = 0;
            if (row.Ease > 0 && row.Push > row.Low && row.Push < row.High)
            {
                _free.Add(i);
            }
            else if (row.Normal >= 0 && row.High > 0)
            {
                row.Slides = row.Push > 0 ? 1 : -1;
            }
        }

        for (var tries = _free.Count; tries > 0 && _free.Count > 0; tries--)
        {
            SolveFree(things);
            // How far it can go.
            var (part, first) = (1.0, -1);
            for (var i = 0; i < _free.Count; i++)
            {
                ref var row = ref _rows[_free[i]];
                var (low, high, less, more) = (row.Low, row.High, 0.0, 0.0);
                if (row.Normal >= 0)
                {
                    more = row.Grip * _rows[row.Normal].Step;
                    less = -more;
                }

                var room = row.Step > more ? (high - row.Push) / (row.Step - more) : row.Step < less ? (low - row.Push) / (row.Step - less) : 1;
                if (room < part)
                {
                    (part, first) = (Math.Max(0, room), i);
                }
            }

            for (var i = 0; i < _count; i++)
            {
                ref var row = ref _rows[i];
                if (row.Step != 0)
                {
                    row.Push += row.Step * part;
                    Apply(row, row.Step * part, things);
                }
            }

            if (first < 0)
            {
                return;
            }

            // Exactly at its limit, so that it is known there.
            ref var stopped = ref _rows[_free[first]];
            for (var i = 0; i < _count; i++)
            {
                Limit(ref _rows[i]);
            }

            var end = stopped.Step > 0 ? stopped.High : stopped.Low;
            Apply(stopped, end - stopped.Push, things);
            (stopped.Push, stopped.Slides) = (end, stopped.Normal >= 0 ? Math.Sign(stopped.Step) : 0);
            _free.RemoveAt(first);
        }
    }

    // Gaussian elimination with pivoting. Something on four feet has more pushes than equations; a hint of softness chooses one of the answers.
    private void SolveFree(ReadOnlySpan<TouchingThing> things)
    {
        var size = _free.Count;
        if (_right.Length < size)
        {
            (_table, _right) = (new double[size * 2 * (size * 2)], new double[size * 2]);
        }

        for (var i = 0; i < _count; i++)
        {
            _rows[i].Step = 0;
        }

        var table = _table.AsSpan(0, size * size);
        var right = _right.AsSpan(0, size);
        for (var i = 0; i < size; i++)
        {
            ref readonly var row = ref _rows[_free[i]];
            right[i] = -Missing(row);
            for (var j = 0; j < size; j++)
            {
                table[i * size + j] = Between(row, _rows[_free[j]], things);
                // What slides on a contact is pushed harder when the contact is.
                for (var k = 1; k <= 2 && _rows[_free[j]].IsContact; k++)
                {
                    ref readonly var sliding = ref _rows[_free[j] + k];
                    if (sliding.Slides != 0)
                    {
                        table[i * size + j] += Between(row, sliding, things) * (sliding.Slides * sliding.Grip);
                    }
                }
            }

            table[i * size + i] += row.Soft + row.Ease * 1e-10;
        }

        for (var k = 0; k < size; k++)
        {
            var best = k;
            for (var i = k + 1; i < size; i++)
            {
                best = Math.Abs(table[i * size + k]) > Math.Abs(table[best * size + k]) ? i : best;
            }

            if (best != k)
            {
                for (var j = k; j < size; j++)
                {
                    (table[k * size + j], table[best * size + j]) = (table[best * size + j], table[k * size + j]);
                }

                (right[k], right[best]) = (right[best], right[k]);
            }

            var pivot = table[k * size + k];
            for (var i = k + 1; i < size && pivot != 0; i++)
            {
                var factor = table[i * size + k] / pivot;
                if (factor == 0)
                {
                    continue;
                }

                for (var j = k + 1; j < size; j++)
                {
                    table[i * size + j] -= factor * table[k * size + j];
                }

                right[i] -= factor * right[k];
            }
        }

        for (var i = size - 1; i >= 0; i--)
        {
            var sum = right[i];
            for (var j = i + 1; j < size; j++)
            {
                sum -= table[i * size + j] * _rows[_free[j]].Step;
            }

            var step = table[i * size + i] != 0 ? sum / table[i * size + i] : 0;
            _rows[_free[i]].Step = double.IsFinite(step) ? step : 0;
        }

        for (var i = 0; i < _count; i++)
        {
            if (_rows[i].Slides != 0)
            {
                _rows[i].Step = _rows[i].Slides * _rows[i].Grip * _rows[_rows[i].Normal].Step;
            }
        }
    }
}
