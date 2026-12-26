//
// Dynamics.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Engine;

/// <summary>A hinge or a slider with what works in it besides its two parts: a motor with a limit, friction, an end.</summary>
internal sealed class ForceJoint(MechanismJoint joint)
{
    public MechanismJoint Joint => joint;

    /// <summary>The speed of its motor in radians or metres per second, or null without one.</summary>
    public double? Speed;

    /// <summary>Where a motor with a strongest force goes to and stays, or null when it goes on and on. Then <see cref="Speed" /> is the most that it goes there with.</summary>
    public double? To;

    /// <summary>The most that the motor can give in N·m or N, or 0 when it always keeps its speed.</summary>
    public double Strongest;

    /// <summary>In N·m or N, and per radian or metre per second.</summary>
    public double Friction, Damping;

    /// <summary>Faster than this its motor lets go, in radians or metres per second. 0 for never.</summary>
    public double LetsGo;

    /// <summary>It has. Then it has no <see cref="Speed" /> any more.</summary>
    public bool HasLetGo;

    /// <summary>Its spring: in N·m for each radian or N for each metre, and where it is relaxed. 0 without one.</summary>
    public double Stiffness, Relaxed;

    /// <summary>Somebody has thrown its machine, and its motor brings it back to its speed. Until then it gives way to the ends of the joints.</summary>
    public bool IsReturning;

    /// <summary>Whether its number is given and not calculated.</summary>
    public bool IsExact => Speed != null && Strongest <= 0 && !IsReturning;

    // What works in it in this step, as pushes in N·s or N·m·s: the motor alone, and all of it together.
    public double MotorPush, AllPush;

    /// <summary>What the motor gave in the last step, the most it has given, and how hard the two parts pull at each other.</summary>
    public double Motor, Most, Load;

    /// <summary>How far it had come at the beginning of the part of a step that is being made.</summary>
    public double Before;

    /// <summary>How fast it was there.</summary>
    public double SpeedBefore;

    /// <summary>The pushes of its rows the last time, to begin with.</summary>
    public readonly double[] Last = new double[5];
}

/// <summary>The air around the links of a machine.</summary>
/// <param name="look">Looks at the links. It is asked again after <see cref="Forget" />.</param>
internal sealed class LinkAir(Func<IAirShape?[]> look)
{
    private IAirShape?[]? _shapes;

    /// <summary>For each link its outside, or null. When several are fixed to each other, the first of them has that of all, because together they are one shape.</summary>
    public IAirShape?[] Shapes => _shapes ??= look();

    /// <summary>Lets go of the shapes that the air module has made, because another version of it comes.</summary>
    public void Forget()
    {
        _shapes = null;
    }

    /// <summary>What the air does now.</summary>
    public AirFlow Flow;
}

/// <summary>A hand on a point of a part. It is one more push among the others, see <see cref="Pushes" />.</summary>
/// <param name="Link">What it holds.</param>
/// <param name="AtRest">The point, as it is at rest.</param>
/// <param name="Target">Where the point should go, or null when it is thrown.</param>
/// <param name="Speed">For a throw: how fast the point should move.</param>
internal sealed record HandPull(Link Link, Double3 AtRest, Double3? Target, Double3 Speed)
{
    /// <summary>The pushes along the three axes the last time, to begin with.</summary>
    public readonly double[] Last = new double[3];
}

/// <summary>
///     How a mechanism moves by its weight, its motors and whatever pushes it. It changes the same numbers that <see cref="Mechanism" /> has, one for each
///     joint, so the parts cannot come apart.
/// </summary>
/// <remarks>
///     <para>
///         The ways that all rules and exact motors leave open are found first, and only those have an acceleration. (<i>The equations of motion in joint coordinates,
///         by the composite rigid body method, projected onto the null space of the constraints, with a fourth order Runge-Kutta step.</i>) At the end of
///         each part of a step the mechanism solves its rules for the places again, as it does without forces.
///     </para>
///     <para>What pushes suddenly or has a limit, such as contacts, friction and weak motors, is not in here but in <see cref="Pushes" />.</para>
/// </remarks>
internal sealed class Dynamics
{
    // Everything below is about this point and not about the origin of the world, because a machine can be far away from it. One that is free takes it along from step to step.
    private Double3 _origin;
    private readonly Mechanism _mechanism;
    private readonly Mass[] _atRest;
    private readonly int _ways, _rows;
    private readonly bool _isCurved;
    private readonly LinkState[] _links;
    private readonly (Double3 Turn, Double3 Go)[] _twists;
    private readonly double[] _mass, _bias, _start, _startSpeeds, _given, _against, _slope = new double[6];
    private readonly double[][] _stages;
    private readonly double[] _constraints, _split;
    private readonly int[] _order;
    private readonly double[] _factors;
    private readonly ForceJoint[] _exact, _springs;

    // The hinges for which it matters how far they have turned, and the motors with a limit that could make one of them fast.
    private readonly Way[] _turning;
    private readonly ForceJoint[] _starters;
    private double[] _stiff = [];
    private bool _isSplit;

    // It stops there instead of falling for ever. In metres under where it began.
    private const double Bottomless = 1000;

    // Only for a free machine.
    private readonly Quiet? _quiet;

    // Only when there is air. The most that it made the machine need in this step, and the strongest wind in which it has stayed where it is, in m/s.
    private readonly LinkAir? _air;
    private double? _airNeeds;
    private double _withstood;

    // For a free machine: where its common middle should be after the pushes, and how fast.
    private (Double3 Place, Double3 Speed)? _common;
    private double[] _free, _reduced;

    private struct LinkState
    {
        public double Kilograms;
        public Double3 Moment; // Mass times middle.
        public Inertia Inertia;
        public Double3 Turning, Speed, Turned, Sped; // Speeds, and accelerations.
        public Double3 Torque, Force; // Sums over everything that hangs on it.
        public Double3 PushTorque, Push; // By contacts, during one step.
        public AirPush Air, Before; // By the air when it was last looked at, and the time before that.
        public double AirLasts, AirLeft; // How long that is good enough, and for how long it still is.
    }

    public Dynamics(Mechanism mechanism, Mass[] masses, ForceJoint[] joints, LinkAir? air = null)
    {
        _air = air;
        (_mechanism, _atRest, Joints) = (mechanism, masses, joints);
        _exact = [.. joints.Where(joint => joint.IsExact)];
        _springs = [.. joints.Where(joint => joint.Stiffness > 0)];
        _ways = mechanism.Ways.Length;
        _origin = _ways == 0 ? default : mechanism.Base != null ? mechanism.Base.Point : mechanism.Ways.Aggregate(Double3.Zero, (sum, way) => sum + way.Joint.Point) / _ways;
        _rows = mechanism.Rules.Sum(rule => rule.Count) + _exact.Length;
        _isCurved = mechanism.Rules.Any(rule => rule.Factors == null) || _exact.Any(joint => joint.Joint.Way == null);
        (_links, _twists) = (new LinkState[mechanism.Links.Length], new (Double3, Double3)[_ways]);
        (_mass, _bias, _start, _startSpeeds, _given, _against) = (new double[_ways * _ways], new double[_ways], new double[_ways], new double[_ways], new double[_ways], new double[_rows]);
        _stages = [.. Enumerable.Range(0, 4).Select(_ => new double[_ways])];
        (_constraints, _split, _order, _factors) = (new double[_ways * _rows], new double[_ways * _rows], new int[_rows], new double[_rows]);
        (Speeds, SpeedChange, Open) = (new double[_ways], new double[_ways], _ways);
        (_free, _reduced) = ([], new double[_ways * _ways]);
        _turning = [.. mechanism.Ways.Where(DoesTurningMatter)];
        _quiet = mechanism.Base == null ? null : new Quiet(mechanism);
        _starters = [.. joints.Where(joint => joint is { IsExact: false, Strongest: > 0, Joint.Kind: JointKind.Hinge } && (joint.Joint.Way is not { } way || _turning.Contains(way)))];
    }

    // A crank or a pendulum is another machine a little later, but a wheel that is balanced and hangs on nothing that moves is always the same.
    private bool DoesTurningMatter(Way way)
    {
        const double balanced = 1e-4;
        if (way.Slides)
        {
            return false;
        }

        var (links, own) = (_mechanism.Links, _mechanism.Links[way.Link]);
        if (_mechanism.Base != null)
        {
            return !IsWheel(way);
        }

        if (own.Path.Length > 1 || _mechanism.Rules.Any(rule => rule.Factors == null && rule.Ways.Contains(way)) || Array.Exists(_mechanism.Cams, cam => cam.Ways.Contains(way)))
        {
            return true;
        }

        var mass = Mass.None;
        for (var i = 0; i < links.Length; i++)
        {
            if (links[i].Path.Contains(way))
            {
                if (links[i].Path.Length > 1)
                {
                    return true;
                }

                mass += _atRest[i];
            }
        }

        return Double3.Cross(mass.Middle - way.Joint.Point, way.Joint.Axis).Length > balanced;
    }

    // On something that moves by itself a wheel is the same machine however far it has turned, when nothing hangs on it and it is as heavy on all sides.
    private bool IsWheel(Way way)
    {
        const double balanced = 1e-4;
        var links = _mechanism.Links;
        if (_mechanism.Base!.Ways.Contains(way) || _mechanism.Rules.Any(rule => rule.Factors == null && rule.Ways.Contains(way)) || Array.Exists(_mechanism.Cams, cam => cam.Ways.Contains(way)))
        {
            return false;
        }

        var mass = Mass.None;
        for (var i = 0; i < links.Length; i++)
        {
            if (links[i].Path.Contains(way))
            {
                if (links[i].Path[^1] != way)
                {
                    return false;
                }

                mass += _atRest[i];
            }
        }

        var axis = way.Joint.Axis;
        var (u, v) = PolygonMath.PlaneAxes(axis);
        var (across, other, along) = (mass.Inertia * u, mass.Inertia * v, mass.Inertia * axis);
        var most = balanced * Math.Max(Double3.Dot(across, u), Double3.Dot(other, v));
        return Double3.Cross(mass.Middle - way.Joint.Point, axis).Length <= balanced
               && Math.Abs(Double3.Dot(across, u) - Double3.Dot(other, v)) <= most && Math.Abs(Double3.Dot(across, v)) <= most && Double3.Cross(along, axis).Length <= most;
    }

    public Mechanism Mechanism => _mechanism;

    public ForceJoint[] Joints { get; }

    /// <summary>The hands on it in this part of a step.</summary>
    public List<HandPull> Hands { get; } = [];

    /// <summary>In metres per second and second. 0 for a machine that does not feel its weight and only coasts.</summary>
    public double Gravity { get; init; } = Mass.Gravity;

    /// <summary>It is slower by two thirds after so many seconds. 0 for a machine that only slows down by what is in its joints.</summary>
    public double Coasts { get; init; }

    /// <summary>A hand has it, or had it until a moment ago. Then nothing that is in its way stops the time.</summary>
    public bool IsTaken { get; init; }

    /// <summary>For each way how fast its number changes.</summary>
    public double[] Speeds { get; }

    /// <summary>What <see cref="Pushes" /> has changed of <see cref="Speeds" /> in this step.</summary>
    public double[] SpeedChange { get; }

    /// <summary>In how many ways it can move where it is now.</summary>
    public int Open { get; private set; }

    /// <summary>Why it cannot go on, found in the part of a step that is being made, or null.</summary>
    public string? Stuck { get; set; }

    // ---------------------------------------------------------------------------------------------------------
    // Into how many pieces a part of a step is divided
    // ---------------------------------------------------------------------------------------------------------

    // In one piece nothing whose angle matters turns farther than this, 2 degrees.
    private const double FarthestTurn = 2 * Math.PI / 180;

    // And no spring gets farther through its swing than this, of the 2π that a whole one has. Then it loses less than a thousandth of its energy in 1000 swings.
    private const double FarthestSwing = 0.1;

    // With a swing of 1 in a piece the calculation is still near the truth. At 2.8 it would explode.
    private const double Farthest = 1 / FarthestSwing;

    /// <summary>In more pieces than this no part of a step is divided, so that a single machine cannot make the editor stand still.</summary>
    public const int MostPieces = 64;

    // Finding out how things push each other takes longest, and longer the more points there are. So with many of them there are fewer pieces.
    private const int MostPoints = 600;

    /// <summary>The most pieces when a machine is touched in so many points.</summary>
    public static int MostWith(int points)
    {
        return Math.Clamp(MostPoints / Math.Max(1, points), 4, MostPieces);
    }

    /// <summary>The most that there could have been the last time.</summary>
    public int Most { get; private set; } = MostPieces;

    /// <summary>In how many pieces it made the last part of a step.</summary>
    public int Pieces { get; private set; } = 1;

    /// <summary>How many times more it would have needed. Not more than 1 when all is well.</summary>
    public double Lacks { get; private set; }

    /// <summary>Whether that is because of its springs, and not because it is fast.</summary>
    public bool IsStiff { get; private set; }

    /// <summary>
    ///     Finds out in how many pieces it has to make the next part of a step. It only follows from where the machine is and how fast, so the same run always gives the same
    ///     pieces. A machine that is slow and has no spring always makes it in one.
    /// </summary>
    /// <param name="time">How long the part of the step is.</param>
    /// <param name="most">In no more than this, see <see cref="MostWith" />.</param>
    public int Divide(double time, int most)
    {
        (Pieces, Lacks, IsStiff, Most) = (1, 0, false, most);
        var fastest = 0.0;
        foreach (var way in _turning)
        {
            fastest = Math.Max(fastest, Math.Abs(Speeds[way.Index]));
        }

        // An exact motor has its speed at once, and a strong one may have it after this part.
        foreach (var joint in _exact)
        {
            fastest = joint.Joint.Kind == JointKind.Hinge && (joint.Joint.Way is not { } way || Array.IndexOf(_turning, way) >= 0) ? Math.Max(fastest, Math.Abs(joint.Speed!.Value)) : fastest;
        }

        var hasLooked = false;
        foreach (var joint in _starters)
        {
            if (joint.Speed is { } wanted && Math.Abs(wanted) > fastest && Math.Abs(wanted) * time > FarthestTurn)
            {
                LookOnce();
                fastest = Math.Max(fastest, Math.Min(Math.Abs(wanted), Math.Abs(SpeedOf(joint.Joint)) + joint.Strongest * time * EaseOf(joint)));
            }
        }

        var need = fastest * time / FarthestTurn;
        if (_air != null)
        {
            if (_airNeeds == null)
            {
                LookOnce();
                _airNeeds = NeedOfAir();
            }

            need = Math.Max(need, _airNeeds.Value * time);
        }

        if (_springs.Length > 0)
        {
            LookOnce();
            var swing = SwingOfSprings() * time / FarthestSwing;
            (need, IsStiff) = swing > need ? (swing, true) : (need, false);
        }

        if (need > 1)
        {
            (Pieces, Lacks) = ((int)Math.Min(most, Math.Ceiling(need)), need / most);
        }

        return Pieces;

        void LookOnce()
        {
            if (!hasLooked)
            {
                Look();
                hasLooked = true;
            }
        }
    }

    /// <summary>Why its springs are too stiff to be calculated at all, or null.</summary>
    public string? WhyTooStiff()
    {
        if (!IsStiff || Lacks <= Farthest)
        {
            return null;
        }

        var most = Farthest * FarthestSwing * Most * LevelMotion.PartsOfStep / LevelMotion.TimeStep / Math.Tau;
        var stiffest = _springs.MaxBy(joint => joint.Stiffness * EaseOf(joint))!.Joint.Name;
        return string.Create(CultureInfo.InvariantCulture,
            $"The spring in {stiffest} is too stiff for what it moves: that would swing {Lacks / Farthest * most:0} times in a second, and more than {most:0} cannot be calculated. Make the spring weaker or the part heavier.");
    }

    // A propeller is the same machine however far it has turned, but the air comes to its blades from another side then. In radians.
    private const double FarthestInAir = 12 * Math.PI / 180;

    // In one piece the air never takes more than about this part of a speed.
    private const double MostTaken = 0.5;

    // As long as what the air did a moment ago is taken for what it does now, it is less.
    private const double FarthestWhileHeld = 3 * Math.PI / 180, MostTakenWhileHeld = 0.1;

    // In how many pieces a second has to be divided for the air.
    private double NeedOfAir()
    {
        var links = _mechanism.Links;
        var need = 0.0;
        var (own, answer) = (new double[_ways], new double[_ways]);
        var (holds, needs) = (new double[links.Length], new double[links.Length]);
        for (var i = 0; i < links.Length; i++)
        {
            needs[i] = _air!.Shapes[i] == null ? 0 : TurningOf(links[i]).Length / FarthestWhileHeld;
        }

        foreach (var way in _mechanism.Ways)
        {
            var axis = way.Axis * way.Sign;
            var (hold, isFelt) = (0.0, false);
            Array.Clear(holds);
            for (var i = 0; i < links.Length; i++)
            {
                if (_air!.Shapes[i] is { } shape && Array.IndexOf(links[i].Path, way) >= 0)
                {
                    // About a point of the axis: from anywhere else the turning would look like going, and by far too much.
                    var here = shape.HoldOn(_air.Flow, links[i].Motion, way.Point, SpeedAt(links[i], way.Point), TurningOf(links[i]));
                    holds[i] = Double3.Dot(axis, (way.Slides ? here.Going : here.Turning) * axis);
                    (hold, isFelt) = (hold + holds[i], true);
                }
            }

            if (!isFelt)
            {
                continue;
            }

            if (!way.Slides)
            {
                need = Math.Max(need, Math.Abs(Speeds[way.Index]) / FarthestInAir);
            }

            // How easily it gets faster in this way, when nothing holds the others.
            var unit = new double[_ways];
            unit[way.Index] = 1;
            ToOpen(unit, own);
            own.CopyTo(answer, 0);
            Give(answer);
            var ease = Dot(own.AsSpan(0, Open), answer.AsSpan(0, Open));
            need = Math.Max(need, hold * ease / MostTaken);
            for (var i = 0; i < links.Length; i++)
            {
                needs[i] = Math.Max(needs[i], holds[i] * ease / MostTakenWhileHeld);
            }
        }

        for (var i = 0; i < links.Length; i++)
        {
            _links[i].AirLasts = Math.Min(LevelMotion.TimeStep, 1 / Math.Max(1e-9, needs[i]));
        }

        return need;
    }

    // How much faster a joint gets by a push of 1 in it.
    private double EaseOf(ForceJoint joint)
    {
        var slope = new double[_ways];
        var (own, answer) = (new double[_ways], new double[_ways]);
        AddSlope(joint.Joint, 1, slope);
        ToOpen(slope, own);
        own.CopyTo(answer, 0);
        Give(answer);
        return Dot(own.AsSpan(0, Open), answer.AsSpan(0, Open));
    }

    // The fastest that the springs could make it swing, in radians per second. Springs that move the same thing help each other, and others do not. (The largest eigenvalue
    // of the stiffness over the mass, never too small, by the largest sum of a row.)
    private double SwingOfSprings()
    {
        var count = _springs.Length;
        if (_stiff.Length < count * _ways * 2 + _ways)
        {
            _stiff = new double[count * _ways * 2 + _ways];
        }

        var slope = _stiff.AsSpan(count * _ways * 2, _ways);
        for (var i = 0; i < count; i++)
        {
            var own = _stiff.AsSpan(i * _ways, _ways);
            var answer = _stiff.AsSpan((count + i) * _ways, _ways);
            slope.Clear();
            AddSlope(_springs[i].Joint, Math.Sqrt(_springs[i].Stiffness), slope);
            ToOpen(slope, own);
            own.CopyTo(answer);
            Give(answer);
        }

        var most = 0.0;
        for (var i = 0; i < count; i++)
        {
            var sum = 0.0;
            for (var j = 0; j < count; j++)
            {
                sum += Math.Abs(Dot(_stiff.AsSpan(i * _ways, Open), _stiff.AsSpan((count + j) * _ways, Open)));
            }

            most = Math.Max(most, sum);
        }

        return Math.Sqrt(most);
    }

    private double SpringForce(ForceJoint joint)
    {
        return joint.Stiffness * (joint.Relaxed - _mechanism.ValueOf(joint.Joint));
    }

    // ---------------------------------------------------------------------------------------------------------
    // Where it is now: how heavy it is in every way in which it can move
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Calculates everything that depends on the places and not on the speeds.</summary>
    private void Look()
    {
        _mechanism.Place();
        for (var i = 0; i < _ways; i++)
        {
            var way = _mechanism.Ways[i];
            var axis = way.Axis * way.Sign;
            _twists[i] = way.Slides ? (Double3.Zero, axis) : (axis, Double3.Cross(way.Point - _origin, axis));
        }

        Split();
        var links = _mechanism.Links;
        for (var i = 0; i < links.Length; i++)
        {
            ref var link = ref _links[i];
            var mass = _atRest[i].Moved(links[i].Motion);
            var middle = mass.Middle - _origin;
            (link.Kilograms, link.Moment, link.Inertia) = (mass.Kilograms, middle * mass.Kilograms, mass.Inertia + Inertia.OfPoint(mass.Kilograms, middle));
        }

        // From the outside inwards: a joint moves all that hangs on it.
        Span<(double Kilograms, Double3 Moment, Inertia Inertia)> all = links.Length <= 64 ? stackalloc (double, Double3, Inertia)[links.Length] : new (double, Double3, Inertia)[links.Length];
        all.Clear();
        Array.Clear(_mass);
        for (var i = links.Length - 1; i >= 0; i--)
        {
            ref var sum = ref all[i];
            sum = (sum.Kilograms + _links[i].Kilograms, sum.Moment + _links[i].Moment, sum.Inertia + _links[i].Inertia);
            if (links[i].Way is { } way)
            {
                var (turn, go) = _twists[way.Index];
                var (torque, force) = Momentum(sum.Kilograms, sum.Moment, sum.Inertia, turn, go);
                foreach (var other in links[i].Path)
                {
                    var (otherTurn, otherGo) = _twists[other.Index];
                    _mass[way.Index * _ways + other.Index] = _mass[other.Index * _ways + way.Index] = Double3.Dot(otherTurn, torque) + Double3.Dot(otherGo, force);
                }
            }

            if (links[i].Parent!.Index is var parent and >= 0)
            {
                ref var outer = ref all[parent];
                outer = (outer.Kilograms + sum.Kilograms, outer.Moment + sum.Moment, outer.Inertia + sum.Inertia);
            }
        }

        Reduce();
    }

    private static (Double3 Torque, Double3 Force) Momentum(double kilograms, Double3 moment, in Inertia inertia, Double3 turning, Double3 speed)
    {
        return (inertia * turning + Double3.Cross(moment, speed), speed * kilograms + Double3.Cross(turning, moment));
    }

    // Which ways the rules and the exact motors leave open.
    private void Split()
    {
        if (_rows == 0 || (_isSplit && !_isCurved))
        {
            return; // Plain sums are always the same.
        }

        _isSplit = true;
        Array.Clear(_constraints);
        var row = 0;
        foreach (var rule in _mechanism.Rules)
        {
            for (var i = 0; i < rule.Ways.Length; i++)
            {
                rule.Slope(_mechanism, i, _slope.AsSpan(0, rule.Count));
                for (var k = 0; k < rule.Count; k++)
                {
                    _constraints[(row + k) * _ways + rule.Ways[i].Index] = _slope[k];
                }
            }

            row += rule.Count;
        }

        foreach (var joint in _exact)
        {
            AddSlope(joint.Joint, 1, _constraints.AsSpan(row++ * _ways, _ways));
        }

        _constraints.CopyTo(_split, 0);
        var rank = LeastSquares.Triangle(_split, _ways, _rows, _order, _factors);
        Open = _ways - rank;
        if (_free.Length < Open * _ways)
        {
            _free = new double[Open * _ways];
        }

        for (var i = 0; i < Open; i++)
        {
            var way = _free.AsSpan(i * _ways, _ways);
            way.Clear();
            way[rank + i] = 1;
            FromSplit(way);
        }
    }

    private int Rank => _ways - Open;

    private void FromSplit(Span<double> numbers)
    {
        for (var k = Rank - 1; k >= 0; k--)
        {
            LeastSquares.Reflect(_split.AsSpan(k * _ways + k, _ways - k), _factors[k], numbers[k..]);
        }
    }

    // The shortest numbers for which the rules have these values.
    private void Fit(ReadOnlySpan<double> wanted, Span<double> into)
    {
        into.Clear();
        for (var i = 0; i < Rank; i++)
        {
            var sum = wanted[_order[i]];
            for (var j = 0; j < i; j++)
            {
                sum -= _split[i * _ways + j] * into[j];
            }

            into[i] = sum / _split[i * _ways + i];
        }

        FromSplit(into);
    }

    /// <summary>How much a joint moves when each way does, times a factor, is added to some numbers.</summary>
    public static void AddSlope(MechanismJoint joint, double factor, Span<double> into)
    {
        if (joint.Way is { } way)
        {
            into[way.Index] += factor;
        }
        else if (joint.Loop is { } loop)
        {
            for (var i = 0; i < loop.Ways.Length; i++)
            {
                into[loop.Ways[i].Index] += factor * loop.ValueSlope(i);
            }
        }
    }

    public double SpeedOf(MechanismJoint joint)
    {
        return _mechanism.SpeedOf(joint, Speeds);
    }

    /// <summary>Numbers for each way as numbers for the open ways.</summary>
    public void ToOpen(ReadOnlySpan<double> numbers, Span<double> into)
    {
        if (_rows == 0)
        {
            numbers.CopyTo(into);
            return;
        }

        for (var i = 0; i < Open; i++)
        {
            into[i] = Dot(_free.AsSpan(i * _ways, _ways), numbers);
        }
    }

    private void AddOpen(ReadOnlySpan<double> open, double factor, Span<double> into)
    {
        for (var i = 0; i < Open; i++)
        {
            if (_rows == 0)
            {
                into[i] += open[i] * factor;
                continue;
            }

            var way = _free.AsSpan(i * _ways, _ways);
            for (var k = 0; k < _ways; k++)
            {
                into[k] += way[k] * (open[i] * factor);
            }
        }
    }

    // The mass in the open ways, as the lower half of its root. (Cholesky.)
    private void Reduce()
    {
        if (_rows == 0)
        {
            _mass.CopyTo(_reduced, 0);
        }
        else
        {
            Span<double> heavy = stackalloc double[_ways <= 128 ? _ways : 0];
            heavy = _ways <= 128 ? heavy : new double[_ways];
            for (var i = 0; i < Open; i++)
            {
                Heavy(_free.AsSpan(i * _ways, _ways), heavy);
                for (var j = 0; j < Open; j++)
                {
                    _reduced[i * Open + j] = Dot(heavy, _free.AsSpan(j * _ways, _ways));
                }
            }
        }

        var most = 0.0;
        for (var i = 0; i < Open; i++)
        {
            most = Math.Max(most, _reduced[i * Open + i]);
        }

        for (var i = 0; i < Open; i++)
        {
            for (var j = 0; j <= i; j++)
            {
                var sum = _reduced[i * Open + j];
                for (var k = 0; k < j; k++)
                {
                    sum -= _reduced[i * Open + k] * _reduced[j * Open + k];
                }

                // Something that weighs nothing in one of its ways must not become infinitely fast.
                _reduced[i * Open + j] = i == j ? Math.Sqrt(Math.Max(sum, most * 1e-14 + 1e-14)) : sum / _reduced[j * Open + j];
            }
        }
    }

    // The mass times speeds.
    private void Heavy(ReadOnlySpan<double> speeds, Span<double> into)
    {
        for (var i = 0; i < _ways; i++)
        {
            into[i] = Dot(_mass.AsSpan(i * _ways, _ways), speeds);
        }
    }

    /// <summary>From pushes in the open ways to the speeds that they give.</summary>
    public void Give(Span<double> open)
    {
        for (var i = 0; i < Open; i++)
        {
            var sum = open[i];
            for (var k = 0; k < i; k++)
            {
                sum -= _reduced[i * Open + k] * open[k];
            }

            open[i] = sum / _reduced[i * Open + i];
        }

        for (var i = Open - 1; i >= 0; i--)
        {
            var sum = open[i];
            for (var k = i + 1; k < Open; k++)
            {
                sum -= _reduced[k * Open + i] * open[k];
            }

            open[i] = sum / _reduced[i * Open + i];
        }
    }

    private static double Dot(ReadOnlySpan<double> a, ReadOnlySpan<double> b)
    {
        var sum = 0.0;
        for (var i = 0; i < a.Length; i++)
        {
            sum += a[i] * b[i];
        }

        return sum;
    }

    // ---------------------------------------------------------------------------------------------------------
    // How it moves by itself
    // ---------------------------------------------------------------------------------------------------------

    // Speeds that the rules allow, with the same momentum in all open ways. An exact motor has its speed at once.
    private void Allow(double[] speeds)
    {
        if (_rows == 0)
        {
            return;
        }

        var numbers = _ways <= 128 ? stackalloc double[_ways] : new double[_ways];
        var heavy = _ways <= 128 ? stackalloc double[_ways] : new double[_ways];
        var open = _ways <= 128 ? stackalloc double[_ways] : new double[_ways];
        Array.Clear(_against);
        for (var i = 0; i < _exact.Length; i++)
        {
            _against[_rows - _exact.Length + i] = _exact[i].Speed!.Value;
        }

        Fit(_against, _given);
        for (var i = 0; i < _ways; i++)
        {
            numbers[i] = speeds[i] - _given[i];
        }

        Heavy(numbers, heavy);
        ToOpen(heavy, open);
        Give(open);
        _given.CopyTo(speeds, 0);
        AddOpen(open, 1, speeds);
    }

    /// <summary>The accelerations at the numbers that the mechanism has now.</summary>
    /// <param name="speeds">How fast they change.</param>
    /// <param name="into">Gets an acceleration for each way.</param>
    /// <param name="isFirst">The speeds may not fit yet, and are changed so that they do.</param>
    /// <param name="stage">Which one of a part of a step, or -1 for a look in between.</param>
    /// <param name="time">How long that part is.</param>
    private void Accelerate(double[] speeds, double[] into, bool isFirst = false, int stage = -1, double time = 0)
    {
        if (isFirst)
        {
            Look();
            Allow(speeds);
        }

        if (_isCurved)
        {
            Curve(speeds);
        }

        if (!isFirst)
        {
            Look();
        }
        else if (_isCurved)
        {
            _mechanism.Place(); // Back from a little before and a little after. All the rest is still known.
        }

        // What it would do if no number changed its speed: turning parts pull outwards, and everything has its weight.
        for (var i = 0; i < _ways; i++)
        {
            into[i] = 0;
        }

        Forces(speeds, into, stage, time);
        for (var i = 0; i < _ways; i++)
        {
            _bias[i] = -Along(i);
        }

        foreach (var joint in _springs)
        {
            AddSlope(joint.Joint, SpringForce(joint), _bias);
        }

        var open = _ways <= 128 ? stackalloc double[_ways] : new double[_ways];
        if (_rows > 0)
        {
            var heavy = _ways <= 128 ? stackalloc double[_ways] : new double[_ways];
            if (_isCurved)
            {
                Fit(_against, into);
            }

            Heavy(into, heavy);
            for (var i = 0; i < _ways; i++)
            {
                heavy[i] = _bias[i] - heavy[i];
            }

            ToOpen(heavy, open);
        }
        else
        {
            _bias.CopyTo(open);
        }

        Give(open);
        AddOpen(open, 1, into);
    }

    // The rules change their direction on the way, and a mechanism has to follow that: how much, seen from a little before to a little after.
    private void Curve(double[] speeds)
    {
        var fastest = 0.0;
        foreach (var speed in speeds)
        {
            fastest = Math.Max(fastest, Math.Abs(speed));
        }

        Array.Clear(_against);
        if (fastest < 1e-12)
        {
            return;
        }

        var (little, numbers) = (1e-4 / fastest, _mechanism.Values);
        var here = _ways <= 128 ? stackalloc double[_ways] : new double[_ways];
        numbers.CopyTo(here);
        for (var side = -1; side <= 1; side += 2)
        {
            for (var i = 0; i < _ways; i++)
            {
                numbers[i] = here[i] + speeds[i] * little * side;
            }

            _mechanism.Place();
            var row = 0;
            foreach (var rule in _mechanism.Rules)
            {
                for (var i = 0; i < rule.Ways.Length && rule.Factors == null; i++)
                {
                    rule.Slope(_mechanism, i, _slope.AsSpan(0, rule.Count));
                    for (var k = 0; k < rule.Count; k++)
                    {
                        _against[row + k] -= _slope[k] * speeds[rule.Ways[i].Index] * side / (2 * little);
                    }
                }

                row += rule.Count;
            }

            foreach (var joint in _exact)
            {
                _against[row++] -= _mechanism.SpeedOf(joint.Joint, speeds) * side / (2 * little);
            }
        }

        here.CopyTo(numbers);
    }

    // For each link the force and the torque that its movement and its weight need, together with those of all that hangs on it.
    // The stage and the time are those of Accelerate.
    private void Forces(ReadOnlySpan<double> speeds, ReadOnlySpan<double> accelerations, int stage = -1, double time = 0)
    {
        var links = _mechanism.Links;
        for (var i = 0; i < links.Length; i++)
        {
            ref var link = ref _links[i];
            // Standing still in the pull of the earth is the same as being pulled up without it.
            var (turning, speed, turned, sped) = links[i].Parent!.Index is var parent and >= 0
                ? (_links[parent].Turning, _links[parent].Speed, _links[parent].Turned, _links[parent].Sped)
                : (Double3.Zero, Double3.Zero, Double3.Zero, new Double3(0, Gravity, 0));
            if (links[i].Way is { } way)
            {
                var (turn, go) = _twists[way.Index];
                var (rate, more) = (speeds[way.Index], accelerations[way.Index]);
                turned += turn * more + Double3.Cross(turning, turn) * rate;
                sped += go * more + (Double3.Cross(turning, go) + Double3.Cross(speed, turn)) * rate;
                turning += turn * rate;
                speed += go * rate;
            }

            (link.Turning, link.Speed, link.Turned, link.Sped) = (turning, speed, turned, sped);
            var (torque, force) = Momentum(link.Kilograms, link.Moment, link.Inertia, turned, sped);
            var (spin, momentum) = Momentum(link.Kilograms, link.Moment, link.Inertia, turning, speed);
            link.Torque = torque + Double3.Cross(turning, spin) + Double3.Cross(speed, momentum);
            link.Force = force + Double3.Cross(turning, momentum);
        }

        if (_air != null)
        {
            AddAir(stage, time);
        }

        Gather();
    }

    // What the air does for it nobody else has to. What the air does to a wing is nearly the same all through a step, so it is not looked at again before that can have changed. For the
    // blades of a propeller it is looked at in the beginning and in the middle of each part, and what it will be at the end follows from the two.
    private void AddAir(int stage, double time)
    {
        var links = _mechanism.Links;
        for (var i = 0; i < links.Length; i++)
        {
            if (_air!.Shapes[i] is not { } shape)
            {
                continue;
            }

            ref var link = ref _links[i];
            var isFast = link.AirLasts < time;
            var push = link.Air;
            if (stage < 0 || (stage == 0 && (isFast || link.AirLeft < time / 2)) || (stage == 1 && isFast))
            {
                push = shape.PushOn(_air.Flow, links[i].Motion, _origin, link.Speed, link.Turning);
                if (stage >= 0)
                {
                    (link.Before, link.Air) = (link.Air, push);
                    link.AirLeft = stage == 0 ? link.AirLasts : link.AirLeft;
                }
            }
            else if (stage == 3 && isFast)
            {
                push = new AirPush(push.Force * 2 - link.Before.Force, push.Torque * 2 - link.Before.Torque);
            }

            link.AirLeft -= stage == 3 ? time : 0;
            link.Torque -= push.Torque;
            link.Force -= push.Force;
        }
    }

    private void Gather()
    {
        var links = _mechanism.Links;
        for (var i = links.Length - 1; i >= 0; i--)
        {
            if (links[i].Parent!.Index is var parent and >= 0)
            {
                _links[parent].Torque += _links[i].Torque;
                _links[parent].Force += _links[i].Force;
            }
        }
    }

    // What of the force on a link goes in the direction in which its joint can move.
    private double Along(int way)
    {
        ref var link = ref _links[_mechanism.Ways[way].Link];
        return Double3.Dot(_twists[way].Turn, link.Torque) + Double3.Dot(_twists[way].Go, link.Force);
    }

    // ---------------------------------------------------------------------------------------------------------
    // One part of a step
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>For a free machine: it has come to rest, and nothing is calculated for it until it is woken.</summary>
    public bool IsAsleep { get; private set; }

    /// <summary>Whether it has any reason to stay awake, although it does not move.</summary>
    private bool IsBusy => IsTaken || Hands.Count > 0 || Stuck != null || Array.Exists(Joints, joint => joint.Speed is { } wanted and not 0 && !IsThere(joint));

    // A tenth of a millimetre, or as much of a turn.
    private bool IsThere(ForceJoint joint)
    {
        return joint.To is { } to && Math.Abs(to - _mechanism.ValueOf(joint.Joint)) < 1e-4;
    }

    /// <summary>After a step: falls asleep when it has stayed where it is for a while, or has fallen out of the world.</summary>
    public void Rest()
    {
        if (_quiet == null || IsAsleep)
        {
            return;
        }

        if (IsBusy)
        {
            _quiet.Forget();
        }
        else if (_quiet.Stays() || _mechanism.Base!.Point.Y < _mechanism.Base.AtRest.Y - Bottomless)
        {
            Sleep();
        }

        if (_air?.Flow.Wind.Length is { } wind)
        {
            _withstood = _quiet.HasMoved ? wind : Math.Max(_withstood, wind);
        }
    }

    public void Sleep()
    {
        IsAsleep = true;
        Array.Clear(Speeds);
    }

    /// <summary>What the air does now to each of its links, only to show it.</summary>
    public void AirOn(in AirFlow flow, MotionId what, ICollection<AirTouch> touches)
    {
        var links = _mechanism.Links;
        for (var i = 0; i < links.Length && _air != null; i++)
        {
            if (_air.Shapes[i] is { } shape)
            {
                shape.TouchesOn(flow, links[i].Motion, _origin, SpeedAt(links[i], _origin), TurningOf(links[i]), what, touches);
            }
        }
    }

    /// <inheritdoc cref="LinkAir.Forget" />
    public void ForgetAir()
    {
        _air?.Forget();
    }

    public void Wake()
    {
        IsAsleep = false;
        _quiet?.Forget();
    }

    /// <summary>Begins a step.</summary>
    /// <param name="flow">The air during this step.</param>
    public void Begin(AirFlow flow)
    {
        if (_air != null)
        {
            (_air.Flow, _airNeeds) = (flow, null);
            // A gust that is stronger than all in which it has stayed where it is.
            if (IsAsleep && flow.Wind.Length > _withstood * 1.01 + 0.01)
            {
                Wake();
            }
        }

        Array.Clear(SpeedChange);
        _origin = _mechanism.Base?.Point ?? _origin;
        for (var i = 0; i < _links.Length; i++)
        {
            (_links[i].Push, _links[i].PushTorque, _links[i].AirLeft) = (Double3.Zero, Double3.Zero, 0);
        }

        foreach (var joint in Joints)
        {
            (joint.MotorPush, joint.AllPush) = (0, 0);
        }

        foreach (var cam in _mechanism.Cams)
        {
            cam.AllPush = 0;
        }
    }

    /// <summary>Moves on as if nothing pushed and nothing held it back. The rules are not solved yet.</summary>
    public void Fall(double time)
    {
        var numbers = _mechanism.Values;
        foreach (var joint in Joints)
        {
            joint.Before = _mechanism.ValueOf(joint.Joint);
        }

        numbers.CopyTo(_start, 0);
        Accelerate(Speeds, _stages[0], true, 0, time);
        foreach (var cam in _mechanism.Cams)
        {
            (cam.Start, cam.Pushes) = (cam.Look() > 0 && cam.Place(0) is { Gap: < CamRule.Touching } place ? place : null, false);
            if (cam.Start is { } start)
            {
                cam.StartSlope = cam.StartSlope.Length == _ways ? cam.StartSlope : new double[_ways];
                cam.SlopeAt(start, cam.StartSlope);
            }
        }

        Speeds.CopyTo(_startSpeeds, 0);
        foreach (var joint in Joints)
        {
            joint.SpeedBefore = SpeedOf(joint.Joint);
        }

        var speeds = _ways <= 128 ? stackalloc double[_ways] : new double[_ways];
        var way = _ways <= 128 ? stackalloc double[_ways] : new double[_ways];
        Speeds.CopyTo(way);
        for (var stage = 1; stage < 4; stage++)
        {
            var part = stage == 3 ? time : time / 2;
            for (var i = 0; i < _ways; i++)
            {
                numbers[i] = _start[i] + Speeds[i] * part;
                speeds[i] = _startSpeeds[i] + _stages[stage - 1][i] * part;
            }

            speeds.CopyTo(Speeds);
            Accelerate(Speeds, _stages[stage], false, stage, time);
            for (var i = 0; i < _ways; i++)
            {
                way[i] += Speeds[i] * (stage == 3 ? 1 : 2);
            }
        }

        for (var i = 0; i < _ways; i++)
        {
            numbers[i] = _start[i] + way[i] * (time / 6);
            Speeds[i] = _startSpeeds[i] + (_stages[0][i] + 2 * _stages[1][i] + 2 * _stages[2][i] + _stages[3][i]) * (time / 6);
        }
    }

    /// <summary>Whether something in a joint could push now, or whether it just falls.</summary>
    /// <param name="time">How long the part of the step is.</param>
    public bool NeedsPushes(double time)
    {
        if (Hands.Count > 0)
        {
            return true;
        }

        foreach (var joint in Joints)
        {
            if (joint is { IsExact: false, Speed: not null } or { Friction: > 0 } or { Damping: > 0 })
            {
                return true;
            }

            if (joint.Joint.Limits is { } limits)
            {
                var (value, next) = (_mechanism.ValueOf(joint.Joint), joint.Before + SpeedOf(joint.Joint) * time);
                if (Math.Min(value, next) < limits.Least || Math.Max(value, next) > limits.Most)
                {
                    return true;
                }
            }
        }

        if (_mechanism.Cams.Length > 0)
        {
            _mechanism.Place();
            foreach (var cam in _mechanism.Cams)
            {
                if (cam.Look(cam.Size * CamRule.Beside) > 0 && cam.Place(0).Gap < 0)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Gets ready for <see cref="Pushes" /> where <see cref="Fall" /> has led to.</summary>
    public void Settle()
    {
        Look();
        Allow(Speeds);
    }

    /// <summary>Takes what <see cref="Pushes" /> has found.</summary>
    /// <param name="open">Changes of the speeds in the open ways.</param>
    /// <param name="time">How long the part of the step is. The pushes have worked evenly all that time.</param>
    public void Push(ReadOnlySpan<double> open, double time)
    {
        if (Hands.Count > 0)
        {
            open = Limited(open);
        }

        var before = _mechanism.Base == null ? default : Common();
        AddOpen(open, 1, Speeds);
        AddOpen(open, 1, SpeedChange);
        AddOpen(open, time / 2, _mechanism.Values);
        if (_mechanism.Base != null)
        {
            var speed = Common().Speed;
            _common = (before.Place + (speed - before.Speed) * (time / 2), speed);
        }

        // What stood still and still does has not moved. The last digits of falling and being pushed back would add up in hours.
        const double still = 1e-10;
        for (var i = 0; i < _ways; i++)
        {
            if (!(Math.Abs(_startSpeeds[i]) < still && Math.Abs(Speeds[i]) < still))
            {
                return;
            }
        }

        _start.CopyTo(_mechanism.Values, 0);
        Array.Clear(Speeds);
        _common = null;
    }

    // Where the common middle of all links is, and how fast it moves.
    private (Double3 Place, Double3 Speed) Common()
    {
        var (all, place, speed) = (0.0, Double3.Zero, Double3.Zero);
        for (var i = 0; i < _atRest.Length; i++)
        {
            if (_atRest[i].Kilograms > 0)
            {
                var link = _mechanism.Links[i];
                var middle = link.Motion.Moved(_atRest[i].Middle);
                all += _atRest[i].Kilograms;
                place += middle * _atRest[i].Kilograms;
                speed += SpeedAt(link, middle) * _atRest[i].Kilograms;
            }
        }

        return (place / all, speed / all);
    }

    // Near its axis a hand could make a wheel turn as fast as it likes, and a small gear still faster. What was that fast before may stay so.
    private double[] Limited(ReadOnlySpan<double> open)
    {
        var after = (double[])Speeds.Clone();
        AddOpen(open, 1, after);
        var part = 1.0;
        for (var i = 0; i < _ways; i++)
        {
            var most = Math.Max(_mechanism.Ways[i].Slides ? HandFeel.Fastest : HandFeel.FastestTurn, Math.Abs(_startSpeeds[i]));
            part = Math.Abs(after[i]) * part > most ? most / Math.Abs(after[i]) : part;
        }

        var less = open.ToArray();
        if (part < 1)
        {
            // All ways together, or the rules would not hold any more.
            var (heavy, now) = (new double[_ways], new double[Open]);
            Heavy(Speeds, heavy);
            ToOpen(heavy, now);
            Give(now);
            for (var i = 0; i < Open; i++)
            {
                less[i] = less[i] * part - now[i] * (1 - part);
            }
        }

        return less;
    }

    /// <summary>After a piece of a step that has succeeded, one that is free counts from where it is now.</summary>
    public void Settled()
    {
        if (_mechanism.Base is not { } free)
        {
            return;
        }

        if (_common is { } wanted)
        {
            // The pushes were counted with the places as they were before them. While the joints move by them the common middle would drift a little, always the same way.
            _mechanism.Place();
            var now = Common();
            var (place, speed) = (wanted.Place - now.Place, wanted.Speed - now.Speed);
            for (var i = 0; i < 3; i++)
            {
                var way = free.Ways[i];
                _mechanism.Values[way.Index] += Double3.Dot(way.Axis, place);
                Speeds[way.Index] += Double3.Dot(way.Axis, speed);
            }

            _mechanism.Place();
            _common = null;
        }

        free.Settle(_mechanism.Values, Speeds);
        _mechanism.Place();
    }

    /// <summary>It coasts and gets slower.</summary>
    public void Slow(double time)
    {
        if (Coasts > 0)
        {
            var calm = Math.Exp(-time / Coasts);
            for (var i = 0; i < _ways; i++)
            {
                Speeds[i] *= calm;
            }
        }
    }

    /// <summary>Motors that something else has made faster than they should ever go let go.</summary>
    public void LetGo()
    {
        foreach (var joint in Joints)
        {
            if (joint is not { LetsGo: > 0, Strongest: > 0, To: null, Speed: { } wanted })
            {
                continue;
            }

            // A motor that keeps its speed with all digits but the last ones is not faster than it.
            var speed = SpeedOf(joint.Joint);
            if ((wanted == 0 ? Math.Abs(speed) : speed * Math.Sign(wanted)) > joint.LetsGo * (1 + 1e-6))
            {
                (joint.Speed, joint.HasLetGo) = (null, true);
            }
        }
    }

    /// <summary>Notes a push from outside on a link, for the loads.</summary>
    public void Note(Link link, Double3 at, Double3 push)
    {
        if (link.Index < 0)
        {
            return; // The level holds everything.
        }

        ref var state = ref _links[link.Index];
        state.Push += push;
        state.PushTorque += Double3.Cross(at - _origin, push);
    }

    /// <summary>Something that has gone too far moves back to its end, and the rest along. No speed changes.</summary>
    /// <returns>False when nothing can give way, because an exact motor holds it.</returns>
    public bool Back(MechanismJoint joint, double by)
    {
        var slope = _ways <= 128 ? stackalloc double[_ways] : new double[_ways];
        var own = _ways <= 128 ? stackalloc double[_ways] : new double[_ways];
        var open = _ways <= 128 ? stackalloc double[_ways] : new double[_ways];
        slope.Clear();
        AddSlope(joint, 1, slope);
        ToOpen(slope, own);
        own[..Open].CopyTo(open);
        Give(open);
        if (!(Dot(own[..Open], own[..Open]) > Dot(slope, slope) * 1e-12))
        {
            return false;
        }

        AddOpen(open, by / Dot(own[..Open], open[..Open]), _mechanism.Values);
        return true;
    }

    /// <summary>The same for the ends of joints and for what rides on outlines, all at once, because each can push the others away. It does so again until everything fits.</summary>
    /// <param name="drives">Where the exact motors are.</param>
    /// <returns>Null when it fits, or what does not give way: the end of a joint, a rule, or what rides on an outline.</returns>
    public (MechanismJoint? Joint, Rule? Rule)? BackTogether(IReadOnlyList<(MechanismJoint, double)> drives)
    {
        const double enough = 1e-11, most = 1e-6;
        const int tries = 16;
        var ends = new List<(MechanismJoint Joint, double Value)>();
        var rows = new List<(double[] Own, double[] Answer, double Missing, MechanismJoint? Joint, CamRule? Cam)>();
        for (var round = 0;; round++)
        {
            if (!_mechanism.MoveTo(drives))
            {
                return (null, _mechanism.Broken);
            }

            rows.Clear();
            foreach (var joint in Joints)
            {
                if (joint.Joint.Limits is { } limits && _mechanism.ValueOf(joint.Joint) is var value && Math.Clamp(value, limits.Least, limits.Most) is var end && Math.Abs(end - value) > 1e-12
                    && !ends.Exists(one => one.Joint == joint.Joint))
                {
                    ends.Add((joint.Joint, end));
                }
            }

            foreach (var (joint, value) in ends)
            {
                var slope = new double[_ways];
                AddSlope(joint, 1, slope);
                Add(slope, value - _mechanism.ValueOf(joint), joint, null);
            }

            foreach (var cam in _mechanism.Cams)
            {
                if (cam.Look() > 0 && cam.Place(0) is var place && (cam.Pushes || place.Gap < 0))
                {
                    cam.Pushes = true;
                    var slope = new double[_ways];
                    cam.SlopeAt(place, slope);
                    Add(slope, -place.Gap, null, cam);
                }
            }

            var worst = rows.Count == 0 ? default : rows.MaxBy(row => Math.Abs(row.Missing));
            if (rows.Count == 0 || Math.Abs(worst.Missing) <= enough || round == tries)
            {
                // When the end of a joint is in the way of an outline, that end is what one has to know.
                return rows.Count == 0 || Math.Abs(worst.Missing) <= most ? null : (ends.Count > 0 ? ends[0].Joint : null, worst.Cam);
            }

            var count = rows.Count;
            var (table, push) = (new double[count * count], new double[count]);
            for (var i = 0; i < count; i++)
            {
                push[i] = rows[i].Missing;
                for (var j = 0; j < count; j++)
                {
                    table[j * count + i] = Dot(rows[i].Own, rows[j].Answer);
                }
            }

            var with = new double[count];
            LeastSquares.Solve(table, count, count, push, with);
            for (var i = 0; i < count; i++)
            {
                AddOpen(rows[i].Answer, with[i], _mechanism.Values);
            }

            _mechanism.Place();
        }

        void Add(double[] slope, double missing, MechanismJoint? joint, CamRule? cam)
        {
            var own = new double[Open];
            ToOpen(slope, own);
            var answer = (double[])own.Clone();
            Give(answer);
            rows.Add((own, answer, missing, joint, cam));
        }
    }

    /// <summary>Back to the beginning of the part of a step, and at rest.</summary>
    public void Undo()
    {
        _start.CopyTo(_mechanism.Values, 0);
        Array.Clear(Speeds);
        _mechanism.Place();
    }

    /// <summary>How fast a point of a link moves.</summary>
    public Double3 SpeedAt(Link link, Double3 point)
    {
        var speed = Double3.Zero;
        foreach (var way in link.Path)
        {
            speed += way.Pull(point) * Speeds[way.Index];
        }

        return speed;
    }

    /// <summary>How fast a link turns, as an axis in radians per second.</summary>
    public Double3 TurningOf(Link link)
    {
        var turning = Double3.Zero;
        foreach (var way in link.Path)
        {
            turning += way.Slides ? Double3.Zero : way.Axis * (way.Sign * Speeds[way.Index]);
        }

        return turning;
    }

    /// <summary>Where a link would be after a time if it just went on.</summary>
    public RigidMotion Ahead(Link link, double time)
    {
        var (turning, speed) = (Double3.Zero, Double3.Zero);
        foreach (var way in link.Path)
        {
            turning += way.Slides ? Double3.Zero : way.Axis * (way.Sign * Speeds[way.Index]);
            speed += way.Pull(_origin) * Speeds[way.Index];
        }

        var fast = turning.Length;
        var turned = fast > 1e-12 ? RigidMotion.About(_origin, turning / fast, fast * time).After(link.Motion) : link.Motion;
        return turned with { Shift = turned.Shift + speed * time };
    }

    // ---------------------------------------------------------------------------------------------------------
    // What is in the joints
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Whether a motor in it always keeps its speed. What it gives for that is only known from <see cref="Weigh" />.</summary>
    public bool HasExactMotor => _exact.Length > 0;

    /// <summary>Finds what each motor gave and how much each joint holds, in the middle of the step that has just been made.</summary>
    /// <param name="ruleLoads">Gets the load of each rule, in N.</param>
    public void Weigh(Dictionary<Rule, double> ruleLoads)
    {
        const double step = LevelMotion.TimeStep;
        var accelerations = _stages[0];
        Accelerate(Speeds, accelerations, true);
        for (var i = 0; i < _ways; i++)
        {
            accelerations[i] += SpeedChange[i] / step;
        }

        // The other way around: from the movement to the forces that it needs.
        Forces(Speeds, accelerations);
        var missing = new double[_ways];
        for (var i = 0; i < _ways; i++)
        {
            missing[i] = Along(i);
        }

        foreach (var joint in Joints)
        {
            AddSlope(joint.Joint, -joint.AllPush / step, missing);
        }

        foreach (var joint in _springs)
        {
            AddSlope(joint.Joint, -SpringForce(joint), missing);
        }

        var links = _mechanism.Links;
        for (var i = 0; i < links.Length; i++)
        {
            foreach (var way in links[i].Path)
            {
                var (turn, go) = _twists[way.Index];
                missing[way.Index] -= (Double3.Dot(turn, _links[i].PushTorque) + Double3.Dot(go, _links[i].Push)) / step;
            }
        }

        var held = new double[_rows];
        if (_rows > 0)
        {
            LeastSquares.Solve((double[])_constraints.Clone(), _ways, _rows, missing, held);
        }

        for (var i = 0; i < _exact.Length; i++)
        {
            _exact[i].MotorPush = held[_rows - _exact.Length + i] * step;
        }

        foreach (var joint in Joints)
        {
            joint.Motor = joint.MotorPush / step;
            joint.Most = Math.Max(joint.Most, Math.Abs(joint.Motor));
        }

        // What hangs on a joint pulls at it with all that it needs and does not get from elsewhere: contacts, and the rules, which pull at both of their sides.
        for (var i = 0; i < _links.Length; i++)
        {
            _links[i].Force = _links[i].Push * (-1 / step);
        }

        foreach (var cam in _mechanism.Cams)
        {
            ruleLoads[cam] = cam.AllPush / step;
        }

        var row = 0;
        foreach (var rule in _mechanism.Rules)
        {
            rule.Wrench(held.AsSpan(row, rule.Count), out var force, out _);
            if (rule.Joint.Kind == JointKind.Slider && Array.Find(Joints, joint => joint.Joint == rule.Joint) is { } slider)
            {
                // A slider in a loop holds sideways, and what works in it pushes along it.
                force += rule.On.Motion.Turned(rule.Joint.Axis) * ((slider.AllPush + (slider.IsExact ? slider.MotorPush : 0)) / step + (slider.Stiffness > 0 ? SpringForce(slider) : 0));
            }

            ruleLoads[rule] = rule.LoadOf(held[row], force);
            row += rule.Count;
            Pull(rule.Part, -force);
            Pull(rule.On, force);
        }

        Gather();
        var pulls = new Double3[_links.Length];
        for (var i = 0; i < _links.Length; i++)
        {
            pulls[i] = _links[i].Force;
        }

        Forces(Speeds, accelerations);
        foreach (var link in links)
        {
            link.Load = (_links[link.Index].Force + pulls[link.Index]).Length;
        }

        void Pull(Link link, Double3 force)
        {
            if (link.Index >= 0)
            {
                _links[link.Index].Force += force;
            }
        }
    }
}
