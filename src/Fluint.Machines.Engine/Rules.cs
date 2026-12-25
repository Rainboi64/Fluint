//
// Rules.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Linq;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Engine;

/// <summary>
///     What a joint demands of the numbers when they alone do not see to it: one or more expressions that have to be 0, as they are at rest.
///     They are about where things are and not about how fast they move, so nothing can creep away.
/// </summary>
internal abstract class Rule
{
    protected Rule(MechanismJoint joint, Link part, Link on, int count)
    {
        (Joint, Part, On, Count) = (joint, part, on, count);
        var shared = 0;
        while (shared < part.Path.Length && shared < on.Path.Length && part.Path[shared] == on.Path[shared])
        {
            shared++;
        }

        // What moves both of them the same way does not matter.
        Ways = [.. part.Path.Skip(shared), .. on.Path.Skip(shared)];
        OfPart = part.Path.Length - shared;
        Frame = part;
        while (Frame.Path.Length > shared)
        {
            Frame = Frame.Parent!;
        }
    }

    public MechanismJoint Joint { get; }

    public Link Part { get; }

    public Link On { get; }

    /// <summary>The last link that both sides hang on. For the rule it stands still.</summary>
    public Link Frame { get; }

    /// <summary>The numbers it is about: first those that move the part, then those that move the other side.</summary>
    public Way[] Ways { get; }

    /// <summary>How many of <see cref="Ways" /> move the part.</summary>
    public int OfPart { get; }

    /// <summary>The number of expressions.</summary>
    public int Count { get; protected init; }

    /// <summary>For a rule with one expression that is a plain sum: what each number is multiplied with. Otherwise null.</summary>
    public double[]? Factors { get; protected init; }

    /// <summary>For a rule with one expression: what it changes by per second. Only a motor wants anything but 0.</summary>
    public virtual double Push => 0;

    /// <summary>An angle that keeps counting after a whole turn, as it was after the last movement.</summary>
    public double Around { get; set; }

    protected double Latest { get; set; }

    /// <summary>The expressions with the links where they are now.</summary>
    public abstract void Residual(Mechanism mechanism, Span<double> into);

    /// <summary>How much the expressions change when one of <see cref="Ways" /> does.</summary>
    public abstract void Slope(Mechanism mechanism, int way, Span<double> into);

    /// <summary>The force with which the rule holds the part, when it pushes with these strengths along its expressions. It pulls the other side as much the other way.</summary>
    /// <param name="strengths">One for each expression.</param>
    /// <param name="force">In N.</param>
    /// <param name="torque">About the origin of the world, in N·m.</param>
    public abstract void Wrench(ReadOnlySpan<double> strengths, out Double3 force, out Double3 torque);

    /// <summary>What an engineer calls the load of it. See <see cref="JointForces.Load" />.</summary>
    /// <param name="strength">The first of the strengths.</param>
    /// <param name="force">From <see cref="Wrench" />.</param>
    public virtual double LoadOf(double strength, Double3 force)
    {
        return force.Length;
    }

    /// <summary>The movement has succeeded.</summary>
    public virtual void Keep()
    {
        Around = Latest;
    }

    protected double Sum(double[] values)
    {
        var sum = 0.0;
        for (var i = 0; i < Ways.Length; i++)
        {
            sum += Factors![i] * values[Ways[i].Index];
        }

        return sum;
    }

    /// <summary>How much one of the ways turns its side about an axis. 0 for a slider, and null when it is a hinge with another direction.</summary>
    protected double? TurnAbout(int way, Double3 axis)
    {
        return Ways[way].Slides ? 0 : Along(Ways[way].Joint.Axis, axis) is { } direction ? direction * Ways[way].Sign : null;
    }

    /// <summary>1 when two directions are the same, -1 when they are opposite, null otherwise.</summary>
    protected static double? Along(Double3 a, Double3 b)
    {
        var same = Double3.Dot(a, b);
        return Math.Abs(same) > 1 - 1e-12 ? Math.Sign(same) : null;
    }

    protected bool Goes(int way, Double3 point)
    {
        var joint = Ways[way].Joint;
        return !Ways[way].Slides && Double3.Cross(point - joint.Point, joint.Axis).Length < 1e-5;
    }

    /// <summary>The same angle, but counted on from another one.</summary>
    protected static double CountOn(double angle, double from)
    {
        return angle + Math.Tau * Math.Round((from - angle) / Math.Tau);
    }
}

/// <summary>
///     A hinge, slider or fixed joint between two parts that already have their place through other joints: a crank, a rod and a piston are such
///     a loop.
/// </summary>
internal sealed class Loop : Rule
{
    private enum Form
    {
        // All turns are about the same direction, so two numbers say it all.
        FlatHinge, FlatSlider, Hinge, Slider, Fixed
    }

    private readonly Form _form;
    private readonly Double3 _u, _v;
    private readonly double[]? _turns;

    public Loop(MechanismJoint joint, Link part, Link on) : base(joint, part, on, 6)
    {
        (_u, _v) = PolygonMath.PlaneAxes(joint.Axis);
        var hinges = Ways.Where(way => !way.Slides).ToList();
        var flat = joint.Kind == JointKind.Slider ? hinges.FirstOrDefault()?.Joint.Axis ?? _v : joint.Axis;
        var isFlat = joint.Kind != JointKind.Fixed && hinges.TrueForAll(way => Along(way.Joint.Axis, flat) != null)
                     && Ways.Where(way => way.Slides).All(way => Math.Abs(Double3.Dot(way.Joint.Axis, flat)) < 1e-9)
                     && (joint.Kind == JointKind.Hinge || Math.Abs(Double3.Dot(joint.Axis, flat)) < 1e-9);
        if (isFlat && joint.Kind == JointKind.Slider)
        {
            (_u, _v) = (Double3.Cross(flat, joint.Axis).Normalized(), flat);
        }

        _form = joint.Kind switch
        {
            JointKind.Hinge => isFlat ? Form.FlatHinge : Form.Hinge,
            JointKind.Slider => isFlat ? Form.FlatSlider : Form.Slider,
            _ => Form.Fixed
        };
        Count = _form switch { Form.FlatHinge or Form.FlatSlider => 2, Form.Hinge or Form.Slider => 5, _ => 6 };
        if (isFlat)
        {
            _turns = [.. Ways.Select((_, i) => TurnAbout(i, flat)!.Value * (i < OfPart ? 1 : -1))];
        }
    }

    /// <summary>The number of the joint after the last movement.</summary>
    public double Kept => Around;

    /// <summary>The angle of the hinge or the place of the slider.</summary>
    public double ValueNow(Mechanism mechanism)
    {
        if (_form == Form.FlatHinge)
        {
            return Turned(mechanism.Values);
        }

        if (_form == Form.Hinge)
        {
            var (own, x, y) = (Part.Motion.Turned(_u), On.Motion.Turned(_u), On.Motion.Turned(_v));
            return Latest = CountOn(Math.Atan2(Double3.Dot(own, y), Double3.Dot(own, x)), Around);
        }

        return Latest = Double3.Dot(On.Motion.Turned(Joint.Axis), Part.Motion.Moved(Joint.Point) - On.Motion.Moved(Joint.Point));
    }

    public double ValueSlope(int way)
    {
        var sign = way < OfPart ? 1 : -1;
        var axis = On.Motion.Turned(Joint.Axis);
        return Joint.Kind == JointKind.Slider
            ? sign * Double3.Dot(axis, Ways[way].Pull((way < OfPart ? Part : On).Motion.Moved(Joint.Point)))
            : _form == Form.FlatHinge ? _turns![way]
            : Ways[way].Slides ? 0 : sign * Ways[way].Sign * Double3.Dot(axis, Ways[way].Axis);
    }

    public override void Residual(Mechanism mechanism, Span<double> into)
    {
        if (_form != Form.FlatHinge && Joint.Kind != JointKind.Fixed)
        {
            ValueNow(mechanism);
        }

        var away = Part.Motion.Moved(Joint.Point) - On.Motion.Moved(Joint.Point);
        switch (_form)
        {
            case Form.FlatHinge:
                Latest = Turned(mechanism.Values);
                into[0] = Double3.Dot(Frame.Motion.Turned(_u), away);
                into[1] = Double3.Dot(Frame.Motion.Turned(_v), away);
                break;
            case Form.FlatSlider:
                into[0] = Turned(mechanism.Values);
                into[1] = Double3.Dot(On.Motion.Turned(_u), away);
                break;
            case Form.Hinge:
                (into[0], into[1], into[2]) = (away.X, away.Y, away.Z);
                into[3] = Double3.Dot(On.Motion.Turned(_u), Part.Motion.Turned(Joint.Axis));
                into[4] = Double3.Dot(On.Motion.Turned(_v), Part.Motion.Turned(Joint.Axis));
                break;
            default:
                into[0] = Double3.Dot(On.Motion.Turned(_u), Part.Motion.Turned(Joint.Axis));
                into[1] = Double3.Dot(On.Motion.Turned(_v), Part.Motion.Turned(Joint.Axis));
                into[2] = Double3.Dot(On.Motion.Turned(_u), Part.Motion.Turned(_v));
                if (_form == Form.Slider)
                {
                    into[3] = Double3.Dot(On.Motion.Turned(_u), away);
                    into[4] = Double3.Dot(On.Motion.Turned(_v), away);
                }
                else
                {
                    (into[3], into[4], into[5]) = (away.X, away.Y, away.Z);
                }

                break;
        }
    }

    public override void Slope(Mechanism mechanism, int way, Span<double> into)
    {
        var (own, other) = (Part.Motion.Moved(Joint.Point), On.Motion.Moved(Joint.Point));
        var isOfPart = way < OfPart;
        var moves = isOfPart ? Ways[way].Pull(own) : -Ways[way].Pull(other);
        switch (_form)
        {
            case Form.FlatHinge:
                into[0] = Double3.Dot(Frame.Motion.Turned(_u), moves);
                into[1] = Double3.Dot(Frame.Motion.Turned(_v), moves);
                break;
            case Form.FlatSlider:
                into[0] = _turns![way];
                into[1] = Across(_u);
                break;
            case Form.Hinge:
                (into[0], into[1], into[2]) = (moves.X, moves.Y, moves.Z);
                (into[3], into[4]) = (Between(_u, Joint.Axis), Between(_v, Joint.Axis));
                break;
            default:
                (into[0], into[1], into[2]) = (Between(_u, Joint.Axis), Between(_v, Joint.Axis), Between(_u, _v));
                if (_form == Form.Slider)
                {
                    (into[3], into[4]) = (Across(_u), Across(_v));
                }
                else
                {
                    (into[3], into[4], into[5]) = (moves.X, moves.Y, moves.Z);
                }

                break;
        }

        return;

        // Of the angle between a direction on the other side and one on the part.
        double Between(Double3 fixedToOn, Double3 fixedToPart)
        {
            var (a, b) = (On.Motion.Turned(fixedToOn), Part.Motion.Turned(fixedToPart));
            return isOfPart ? Double3.Dot(a, Ways[way].Turn(b)) : Double3.Dot(Ways[way].Turn(a), b);
        }

        double Across(Double3 fixedToOn)
        {
            var a = On.Motion.Turned(fixedToOn);
            return Double3.Dot(a, moves) + (isOfPart ? 0 : Double3.Dot(Ways[way].Turn(a), own - other));
        }
    }

    public override void Wrench(ReadOnlySpan<double> strengths, out Double3 force, out Double3 torque)
    {
        var (u, v) = (On.Motion.Turned(_u), On.Motion.Turned(_v));
        var axis = Part.Motion.Turned(Joint.Axis);
        (force, torque) = (Double3.Zero, Double3.Zero);
        switch (_form)
        {
            case Form.FlatHinge:
                force = Frame.Motion.Turned(_u) * strengths[0] + Frame.Motion.Turned(_v) * strengths[1];
                break;
            case Form.FlatSlider:
                (force, torque) = (u * strengths[1], Frame.Motion.Turned(_v) * strengths[0]);
                break;
            case Form.Hinge:
                (force, torque) = (new Double3(strengths[0], strengths[1], strengths[2]), Double3.Cross(axis, u) * strengths[3] + Double3.Cross(axis, v) * strengths[4]);
                break;
            default:
                torque = Double3.Cross(axis, u) * strengths[0] + Double3.Cross(axis, v) * strengths[1] + Double3.Cross(Part.Motion.Turned(_v), u) * strengths[2];
                force = _form == Form.Slider ? u * strengths[3] + v * strengths[4] : new Double3(strengths[3], strengths[4], strengths[5]);
                break;
        }

        torque += Double3.Cross(Part.Motion.Moved(Joint.Point), force);
    }

    private double Turned(double[] values)
    {
        var sum = 0.0;
        for (var i = 0; i < Ways.Length; i++)
        {
            sum += _turns![i] * values[Ways[i].Index];
        }

        return sum;
    }
}

/// <summary>A motor or a hand on a joint that closes a loop, so that its number is not one of the unknowns.</summary>
internal sealed class Drive(Loop loop) : Rule(loop.Joint, loop.Part, loop.On, 1)
{
    public double Target { get; set; }

    public double Speed { get; init; }

    public override double Push => Speed;

    public override void Residual(Mechanism mechanism, Span<double> into)
    {
        into[0] = loop.ValueNow(mechanism) - Target;
    }

    public override void Slope(Mechanism mechanism, int way, Span<double> into)
    {
        into[0] = loop.ValueSlope(way);
    }

    // It is never among the rules of a mechanism, and what a motor gives is asked elsewhere.
    public override void Wrench(ReadOnlySpan<double> strengths, out Double3 force, out Double3 torque)
    {
        throw new NotSupportedException();
    }

    public override void Keep()
    {
    }
}

/// <summary>What gears and cables have in common: two round things with parallel axes, and the line between their middles.</summary>
internal abstract class Wheels : Rule
{
    protected Wheels(MechanismJoint joint, Link part, Link on, Double3 center, Double3 other) : base(joint, part, on, 1)
    {
        (Center, Other) = (center, other);
        (U, V) = PolygonMath.PlaneAxes(joint.Axis);
        Turns = [.. Ways.Select((_, i) => TurnAbout(i, joint.Axis))];
        IsParallel = Turns.All(turn => turn != null);
    }

    /// <summary>Whether everything turns about the direction of the joint. Otherwise the wheels do not stay in one plane.</summary>
    public bool IsParallel { get; }

    protected Double3 Center { get; }

    protected Double3 Other { get; }

    protected Double3 U { get; }

    protected Double3 V { get; }

    protected double?[] Turns { get; }

    protected Double3 Between => On.Motion.Moved(Other) - Part.Motion.Moved(Center);

    /// <summary>How the line from middle to middle moves when a number changes.</summary>
    protected Double3 MovesBetween(int way)
    {
        return way < OfPart ? -Ways[way].Pull(Part.Motion.Moved(Center)) : Ways[way].Pull(On.Motion.Moved(Other));
    }

    /// <summary>The line in the plane of the wheels.</summary>
    protected (double X, double Y) Flat(Double3 line)
    {
        return (Double3.Dot(line, Frame.Motion.Turned(U)), Double3.Dot(line, Frame.Motion.Turned(V)));
    }
}

/// <summary>Two gears. Each turns by as many teeth as the other, seen from the line between their middles.</summary>
internal sealed class Gears : Wheels
{
    private readonly double _own, _others, _line, _start;

    public Gears(MechanismJoint joint, Link part, Link on, Double3 center, Double3 other, int teeth, int onTeeth, bool isInside) : base(joint, part, on, center, other)
    {
        // Gears that touch from outside turn against each other, and one in a ring turns with it.
        double all = teeth + onTeeth;
        (_own, _others) = (teeth / all, (isInside ? -onTeeth : onTeeth) / all);
        _line = -_own - _others;
        var (x, y) = Flat(Between);
        _start = Math.Atan2(y, x);
        if (IsParallel && LineTurns() is { } line)
        {
            Factors = [.. Turns.Select((turn, i) => turn!.Value * (i < OfPart ? _own : _others) + line[i] * _line)];
        }
    }

    // How the line turns, when that is a plain sum. It is when each axis goes through one of the two middles: a planet that goes around a sun.
    private double[]? LineTurns()
    {
        var turns = new double[Ways.Length];
        var isPartStill = Enumerable.Range(0, OfPart).All(i => Goes(i, Center));
        var isOtherStill = Enumerable.Range(OfPart, Ways.Length - OfPart).All(i => Goes(i, Other));
        if (isPartStill && isOtherStill)
        {
            return turns;
        }

        var (moving, still) = isPartStill ? (OfPart..Ways.Length, Center) : (0..OfPart, Other);
        if (!isPartStill && !isOtherStill)
        {
            return null;
        }

        var own = isPartStill ? Other : Center;
        var isAround = true;
        for (var i = moving.Start.Value; i < moving.End.Value; i++)
        {
            // From the frame outwards: first those around the gear that stands still, then those of the gear itself.
            isAround &= Goes(i, still);
            if (!isAround && !Goes(i, own))
            {
                return null;
            }

            turns[i] = isAround ? Turns[i]!.Value : 0;
        }

        return turns;
    }

    public override void Residual(Mechanism mechanism, Span<double> into)
    {
        if (Factors != null)
        {
            into[0] = Sum(mechanism.Values);
            return;
        }

        var (x, y) = Flat(Between);
        Latest = CountOn(Math.Atan2(y, x) - _start, Around);
        into[0] = Latest * _line;
        for (var i = 0; i < Ways.Length; i++)
        {
            into[0] += Turns[i]!.Value * (i < OfPart ? _own : _others) * mechanism.Values[Ways[i].Index];
        }
    }

    public override void Wrench(ReadOnlySpan<double> strengths, out Double3 force, out Double3 torque)
    {
        var (x, y) = Flat(Between);
        force = (Frame.Motion.Turned(U) * y - Frame.Motion.Turned(V) * x) * (strengths[0] * _line / (x * x + y * y));
        torque = Frame.Motion.Turned(Joint.Axis) * (strengths[0] * _own) + Double3.Cross(Part.Motion.Moved(Center), force);
    }

    public override void Slope(Mechanism mechanism, int way, Span<double> into)
    {
        if (Factors != null)
        {
            into[0] = Factors[way];
            return;
        }

        var ((x, y), (dx, dy)) = (Flat(Between), Flat(MovesBetween(way)));
        into[0] = Turns[way]!.Value * (way < OfPart ? _own : _others) + (x * dy - y * dx) / (x * x + y * y) * _line;
    }
}

/// <summary>
///     A tight cable that does not slip: what one wheel lets go, the other one takes or the piece between them becomes longer.
/// </summary>
internal sealed class CableRule : Wheels
{
    private readonly double _own, _others, _start, _length;
    private readonly bool _isTiedTwice;

    /// <param name="joint">The joint.</param>
    /// <param name="part">What the first end is on.</param>
    /// <param name="on">What the other end is on.</param>
    /// <param name="center">The middle of the first wheel, or where the cable is tied.</param>
    /// <param name="other">The same for the other end.</param>
    /// <param name="radius">See <see cref="Cable.Radius" />.</param>
    /// <param name="onRadius">See <see cref="Cable.OnRadius" />.</param>
    public CableRule(MechanismJoint joint, Link part, Link on, Double3 center, Double3 other, double radius, double onRadius) : base(joint, part, on, center, other)
    {
        (_own, _others, _isTiedTwice) = (radius, onRadius, radius == 0 && onRadius == 0);
        if (_isTiedTwice)
        {
            _length = Between.Length;
            return;
        }

        (_length, _start) = Straight();
        if (IsParallel && Enumerable.Range(0, Ways.Length).All(i => Goes(i, i < OfPart ? Center : Other)))
        {
            Factors = [.. Turns.Select((turn, i) => turn!.Value * (i < OfPart ? -_own : _others))];
        }
    }

    /// <summary>Whether a cable fits: the wheels are far enough apart.</summary>
    public bool Fits => double.IsFinite(_length) && _length > 1e-6;

    /// <summary>A cable between two points needs no common plane.</summary>
    public bool IsUsable => IsParallel || _isTiedTwice;

    public override void Residual(Mechanism mechanism, Span<double> into)
    {
        if (Factors != null)
        {
            into[0] = Sum(mechanism.Values);
            return;
        }

        if (_isTiedTwice)
        {
            into[0] = Between.Length - _length;
            return;
        }

        var (length, angle) = Straight();
        Latest = CountOn(angle - _start, Around);
        into[0] = length - _length + (_own - _others) * Latest;
        for (var i = 0; i < Ways.Length; i++)
        {
            into[0] += Turns[i]!.Value * (i < OfPart ? -_own : _others) * mechanism.Values[Ways[i].Index];
        }
    }

    public override void Slope(Mechanism mechanism, int way, Span<double> into)
    {
        if (Factors != null)
        {
            into[0] = Factors[way];
            return;
        }

        if (_isTiedTwice)
        {
            into[0] = Double3.Dot(Between.Normalized(), MovesBetween(way));
            return;
        }

        var (_, angle) = Straight();
        var (sin, cos) = Math.SinCos(angle);
        var (dx, dy) = Flat(MovesBetween(way));
        into[0] = dx * cos + dy * sin + Turns[way]!.Value * (way < OfPart ? -_own : _others);
    }

    public override void Wrench(ReadOnlySpan<double> strengths, out Double3 force, out Double3 torque)
    {
        var (sin, cos) = _isTiedTwice ? default : Math.SinCos(Straight().Angle);
        var along = _isTiedTwice ? Between.Normalized() : Frame.Motion.Turned(U) * cos + Frame.Motion.Turned(V) * sin;
        force = along * -strengths[0];
        torque = Frame.Motion.Turned(Joint.Axis) * (_isTiedTwice ? 0 : -_own * strengths[0]) + Double3.Cross(Part.Motion.Moved(Center), force);
    }

    // It holds its two ends together with its strength, so one that is pulled has less than 0.
    public override double LoadOf(double strength, Double3 force)
    {
        return -strength;
    }

    // The piece that touches neither wheel, and its direction.
    private (double Length, double Angle) Straight()
    {
        var (x, y) = Flat(Between);
        var (far, side) = (x * x + y * y, _others - _own);
        return (Math.Sqrt(far - side * side), Math.Atan2(y, x) - Math.Asin(side / Math.Sqrt(far)));
    }
}
