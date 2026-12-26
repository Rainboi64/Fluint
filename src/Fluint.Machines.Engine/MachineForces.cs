//
// MachineForces.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Engine;

/// <summary>What a joint should do at a moment.</summary>
/// <param name="Speed">Of its motor in radians or metres per second, or null without one.</param>
/// <param name="To">Where a motor with a strongest force goes to and stays, or null.</param>
/// <param name="Friction">In N·m or N.</param>
internal readonly record struct JointWish(double? Speed, double? To, double Friction);

/// <summary>All machines of a level that feel their weight, one part of a step after the other.</summary>
/// <remarks>
///     A step has <see cref="LevelMotion.PartsOfStep" /> parts. When there are loose things, whoever moves them calls <see cref="Move" /> for each, with what touches the
///     machines. What is left of the step is made at its end. A machine that is fast or has a stiff spring makes each part in several pieces, see <see cref="Dynamics.Divide" />.
///     <para>
///         It also moves machines without weight while a hand has them and until their motors have them back. Then there is no gravity in it, and what touches them does
///         not count.
///     </para>
/// </remarks>
internal sealed class MachineForces
{
    private const double Part = LevelMotion.TimeStep / LevelMotion.PartsOfStep;

    private readonly MachinePlan _plan;
    private readonly bool _haveWeight;
    private readonly List<Dynamics> _machines = [];
    private readonly Dictionary<Mechanism, Dynamics> _of = [];
    private readonly Dictionary<PlannedJoint, ForceJoint> _joints = [];
    private readonly Dictionary<Rule, double> _loads = [];
    // By which one it is. What is in it changes at every step.
    private readonly Dictionary<MovingPart, (Dynamics Machine, Link Link)> _parts = new(ReferenceEqualityComparer.Instance);
    private readonly List<Dynamics> _together = [];
    private readonly Dynamics[] _alone = new Dynamics[1];
    private readonly Pushes _pushes = new();
    private readonly Meets _meets = new();
    private readonly Groups _groups = new();
    private (Double3 Speed, Double3 Turning)[] _gains = [];
    private Double3[] _pushed = [];
    private Func<Dynamics, double, IReadOnlyList<(MechanismJoint, double)>> _drives = (_, _) => [];
    private int _made = LevelMotion.PartsOfStep;

    /// <param name="plan">What there is.</param>
    /// <param name="parts">The moving parts of the run, in the order of the plan.</param>
    /// <param name="wishOf">What a joint should do now.</param>
    /// <param name="isTaken">Whether a hand has a machine, or had it a moment ago.</param>
    /// <param name="haveWeight">Whether this is about the machines that feel their weight, or about those of the others that a hand has.</param>
    public MachineForces(MachinePlan plan, IReadOnlyList<MovingPart> parts, Func<PlannedJoint, JointWish> wishOf, Func<Mechanism, bool> isTaken, bool haveWeight = true)
    {
        (_plan, _haveWeight) = (plan, haveWeight);
        foreach (var mechanism in plan.Mechanisms.Where(mechanism => plan.Weighed.Contains(mechanism) == haveWeight && (haveWeight || isTaken(mechanism))))
        {
            var joints = new List<ForceJoint>();
            foreach (var joint in plan.Joints.Where(joint => joint.Mechanism == mechanism && joint is { Used: not null, Joint.Kind: JointKind.Hinge or JointKind.Slider }))
            {
                var wish = wishOf(joint);
                var own = new ForceJoint(joint.Used!)
                {
                    Speed = wish.Speed, To = wish.To, Strongest = joint.Strongest, LetsGo = joint.LetsGo, Stiffness = joint.Stiffness, Relaxed = joint.Relaxed,
                    Friction = wish.Friction, Damping = joint.Damping, IsReturning = joint.Strongest <= 0 && isTaken(mechanism)
                };
                _joints.Add(joint, own);
                joints.Add(own);
            }

            var machine = new Dynamics(mechanism, plan.MassesOf(mechanism), [.. joints], haveWeight ? plan.AirAround(mechanism) : null)
            {
                Gravity = haveWeight ? Mass.Gravity : 0, Coasts = haveWeight ? 0 : HandFeel.Coasts, IsTaken = isTaken(mechanism)
            };
            _machines.Add(machine);
            _of.Add(mechanism, machine);
            foreach (var cam in mechanism.Cams)
            {
                cam.Begin();
            }
        }

        // The others say where their parts are only at the end of a step.
        for (var i = 0; i < parts.Count && haveWeight; i++)
        {
            parts[i].FeelsWeight = _of.TryGetValue(plan.Parts[i].Mechanism, out var machine);
            if (machine != null)
            {
                _parts.Add(parts[i], (machine, plan.Parts[i].Link));
            }
        }
    }

    /// <summary>Gives a motor another speed, or another place to go to.</summary>
    /// <returns>False when more than that changes, because a joint is given now that was free before, or the other way around. Then <see cref="With" /> does it.</returns>
    public bool Drive(PlannedJoint joint, double? speed, double? to)
    {
        var own = _joints[joint];
        if (own.Strongest <= 0 && own.Speed == null != (speed == null))
        {
            return false;
        }

        (own.Speed, own.To, own.HasLetGo) = (speed, to, false);
        return true;
    }

    /// <summary>Gives a joint another friction.</summary>
    public void Brake(PlannedJoint joint, double friction)
    {
        if (_joints.TryGetValue(joint, out var own))
        {
            own.Friction = friction;
        }
    }

    /// <summary>Takes over what else is said about a motor, a spring and what resists. Whether there is one stays the same.</summary>
    public void Tune(PlannedJoint joint)
    {
        if (_joints.TryGetValue(joint, out var own))
        {
            (own.Strongest, own.LetsGo, own.Stiffness, own.Relaxed, own.Damping) = (joint.Strongest, joint.LetsGo, joint.Stiffness, joint.Relaxed, joint.Damping);
        }
    }

    /// <summary>Whether the motor in a joint has let go by itself.</summary>
    public bool HasLetGo(PlannedJoint joint)
    {
        return _joints.GetValueOrDefault(joint)?.HasLetGo == true;
    }

    /// <summary>How finely a machine is calculated at the moment, or null when it is none of these.</summary>
    public Dynamics? Of(Mechanism mechanism)
    {
        return _haveWeight ? _of.GetValueOrDefault(mechanism) : null;
    }

    /// <summary>A motor that always keeps its speed has another one in the next step.</summary>
    public void Return(PlannedJoint joint, double? speed)
    {
        _joints[joint].Speed = speed;
    }

    /// <summary>What hands do to a machine in the step that is made next.</summary>
    public void Take(Mechanism mechanism, IEnumerable<HandPull> hands)
    {
        var all = _of[mechanism].Hands;
        all.Clear();
        all.AddRange(hands);
    }

    /// <inheritdoc cref="Dynamics.AirOn" />
    public void AirOn(Mechanism mechanism, in AirFlow flow, MotionId what, ICollection<AirTouch> touches)
    {
        if (_of.TryGetValue(mechanism, out var machine))
        {
            machine.AirOn(flow, what, touches);
        }
    }

    /// <inheritdoc cref="LinkAir.Forget" />
    public void ForgetAir()
    {
        foreach (var machine in _machines)
        {
            machine.ForgetAir();
        }
    }

    /// <summary>The same in the same movement, with other motors.</summary>
    public MachineForces With(IReadOnlyList<MovingPart> parts, Func<PlannedJoint, JointWish> wishOf, Func<Mechanism, bool> isTaken)
    {
        var next = new MachineForces(_plan, parts, wishOf, isTaken, _haveWeight);
        foreach (var joint in _plan.Joints)
        {
            next.Continue(joint, RateOf(joint), ForcesOf(joint));
        }

        foreach (var (mechanism, machine) in _of)
        {
            if (mechanism.Base is { } free && next._of.TryGetValue(mechanism, out var same))
            {
                foreach (var way in free.Ways)
                {
                    same.Speeds[way.Index] = machine.Speeds[way.Index];
                }

                if (machine.IsAsleep)
                {
                    same.Sleep();
                }
            }
        }

        return next;
    }

    public bool Has(Mechanism mechanism)
    {
        return _of.ContainsKey(mechanism);
    }

    public bool IsEmpty => _machines.Count == 0;

    /// <summary>How fast the numbers of a machine change.</summary>
    public double[] SpeedsOf(Mechanism mechanism)
    {
        return _of[mechanism].Speeds;
    }

    public double RateOf(PlannedJoint joint)
    {
        return joint is { Mechanism: { } mechanism, Used: { } used } && _of.TryGetValue(mechanism, out var machine) ? machine.SpeedOf(used) : 0;
    }

    /// <summary>Says how a part of a free machine moves, after a step.</summary>
    public void Show(int index, MovingPart part)
    {
        var (_, link, mechanism) = _plan.Parts[index];
        if (_of.TryGetValue(mechanism, out var machine))
        {
            var middle = link.Motion.Moved(_plan.MassesOf(mechanism)[link.Index].Middle);
            part.Move(link.Motion, machine.SpeedAt(link, middle), machine.TurningOf(link), machine.IsAsleep, middle);
        }
    }

    /// <summary>Goes on as a free machine moved as a whole.</summary>
    /// <param name="mechanism">The machine.</param>
    /// <param name="root">The part that carries it.</param>
    public void Continue(Mechanism mechanism, MovingPart root)
    {
        mechanism.Base!.SetSpeed(_of[mechanism].Speeds, root.SpeedOf(mechanism.Base.Point), root.Turning);
        if (root.IsAsleep)
        {
            _of[mechanism].Sleep();
        }
    }

    /// <summary>Goes on with the speeds and forces that a joint had.</summary>
    public void Continue(PlannedJoint joint, double rate, JointForces? forces)
    {
        if (joint is not { Mechanism: { } mechanism } || !_of.TryGetValue(mechanism, out var machine))
        {
            return;
        }

        if (joint.Used?.Way is { } way)
        {
            machine.Speeds[way.Index] = rate;
        }

        if (forces is { } before)
        {
            if (_joints.TryGetValue(joint, out var own))
            {
                (own.Motor, own.Most) = (before.Motor, before.Most);
            }

            SetLoad(joint, before.Load);
            if (joint.Cam is { } cam)
            {
                cam.Gap = before.Gap;
            }
        }
    }

    public JointForces? ForcesOf(PlannedJoint joint)
    {
        if (!_haveWeight || joint.Mechanism is not { } mechanism || !_of.ContainsKey(mechanism))
        {
            return null;
        }

        var own = _joints.GetValueOrDefault(joint);
        return new JointForces(own?.Motor ?? 0, own?.Most ?? 0, (joint.Rule ?? joint.Cam) is { } rule ? _loads.GetValueOrDefault(rule) : FartherOf(joint)?.Load ?? 0, joint.Cam?.Gap ?? 0);
    }

    private void SetLoad(PlannedJoint joint, double load)
    {
        if ((joint.Rule ?? joint.Cam) is { } rule)
        {
            _loads[rule] = load;
        }
        else if (FartherOf(joint) is { } link)
        {
            link.Load = load;
        }
    }

    // The link that hangs on the joint.
    private static Link? FartherOf(PlannedJoint joint)
    {
        return joint.Used is not { } used ? null : used.Part.Parent == used.On && used.Part.Way == used.Way ? used.Part : used.On;
    }

    /// <summary>Somebody has moved it by hand, so it is at rest.</summary>
    public void Rest(Mechanism mechanism)
    {
        if (_of.TryGetValue(mechanism, out var machine))
        {
            Array.Clear(machine.Speeds);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Time
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Begins a step.</summary>
    /// <param name="drivesAt">Where the exact motors of a machine are, a number of steps before the end of this one.</param>
    /// <param name="flow">The air during this step.</param>
    public void Begin(Func<Dynamics, double, IReadOnlyList<(MechanismJoint, double)>> drivesAt, AirFlow flow = default)
    {
        (_drives, _made) = (drivesAt, 0);
        foreach (var machine in _machines)
        {
            machine.Begin(flow);
        }

        foreach (var (part, (machine, link)) in _parts)
        {
            part.Move(machine.Ahead(link, LevelMotion.TimeStep), isAsleep: machine.IsAsleep);
        }
    }

    /// <summary>Makes one part of the step, and says what is stuck, or null.</summary>
    public string? Move(Touching? touching)
    {
        if (_made >= LevelMotion.PartsOfStep)
        {
            return null;
        }

        if (_made++ == 0)
        {
            Rouse();
        }

        _together.Clear();
        if (touching is { Points.Count: > 0 })
        {
            foreach (var point in touching.Points)
            {
                Meet(point.Part);
                Meet(point.Own);
            }

            // The order of the machines and not of the points, which may be another one after a swap.
            _together.Sort((a, b) => _machines.IndexOf(a).CompareTo(_machines.IndexOf(b)));
            if (_together.Exists(machine => machine.Mechanism.Base != null))
            {
                // What does not touch each other is calculated for itself. With ten machines that takes a tenth of the time, and no more pieces than each needs.
                foreach (var group in _groups.Of(touching, _together, LinkOf))
                {
                    MoveTogether(group.Machines, group.Touching);
                    group.Return(touching);
                }
            }
            else
            {
                MoveTogether(_together, touching);
            }
        }

        string? stuck = null;
        foreach (var machine in _machines)
        {
            if (!machine.IsAsleep && !_together.Contains(machine))
            {
                _alone[0] = machine;
                var pieces = Divide(_alone, 0);
                for (var piece = 1; piece <= pieces && machine.Stuck == null; piece++)
                {
                    MovePiece(_alone, null, Part / pieces, piece / (double)pieces);
                }
            }

            stuck ??= machine.Stuck;
        }

        if (stuck != null)
        {
            _made = LevelMotion.PartsOfStep;
        }

        foreach (var (part, (machine, link)) in _parts)
        {
            part.Move(link.Motion, isAsleep: machine.IsAsleep);
        }

        return stuck;

        void Meet(MovingPart? part)
        {
            if (part != null && _parts.TryGetValue(part, out var found) && !found.Machine.IsAsleep && !_together.Contains(found.Machine))
            {
                _together.Add(found.Machine);
            }
        }
    }

    // Whoever knows what is around a machine says it with one of its parts.
    private void Rouse()
    {
        foreach (var (part, (machine, _)) in _parts)
        {
            if (machine.IsAsleep && !part.IsAsleep)
            {
                machine.Wake();
            }
        }
    }

    /// <summary>Somebody does something to a machine, so that it does not stay at rest.</summary>
    public void Wake(Mechanism mechanism)
    {
        _of.GetValueOrDefault(mechanism)?.Wake();
    }

    // Those that push the same things need the same pieces.
    private static int Divide(IReadOnlyList<Dynamics> machines, int points)
    {
        var most = 1;
        foreach (var machine in machines)
        {
            most = Math.Max(most, machine.Divide(Part, Dynamics.MostWith(points)));
            machine.Stuck = machine.WhyTooStiff();
        }

        return most;
    }

    private static bool IsStuck(IReadOnlyList<Dynamics> machines)
    {
        foreach (var machine in machines)
        {
            if (machine.Stuck != null)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Makes one piece of a part of a step for machines that depend on each other, or for one alone.</summary>
    /// <param name="machines">Which ones.</param>
    /// <param name="touching">What touches them, or null.</param>
    /// <param name="time">How long the piece is.</param>
    /// <param name="end">How much of the part of the step is over then.</param>
    private void MovePiece(IReadOnlyList<Dynamics> machines, Touching? touching, double time, double end)
    {
        var needsPushes = touching != null;
        foreach (var machine in machines)
        {
            machine.Fall(time);
            needsPushes |= machine.NeedsPushes(time);
        }

        if (needsPushes)
        {
            foreach (var machine in machines)
            {
                machine.Settle();
            }

            if (touching != null)
            {
                _meets.Look(touching.Points, Part * end);
            }

            _pushes.Solve(machines, touching, LinkOf, time, _meets.Before);
        }

        foreach (var machine in machines)
        {
            var why = Fit(machine, (LevelMotion.PartsOfStep - (_made - 1 + end)) / LevelMotion.PartsOfStep);
            machine.Stuck ??= machine.IsTaken ? null : why;
            if (why == null)
            {
                machine.Settled();
            }

            machine.Slow(time);
            machine.LetGo();
            if (machine.Hands.Count > 0)
            {
                machine.Hands.RemoveAll(hand => hand.Target == null); // A throw is one push.
            }
        }
    }

    // The library makes a part of a step in one go. When the machines need several pieces, the things go along with them piece by piece, and what the library has made of their
    // speeds, such as their weight, works evenly in all of them.
    private void MoveTogether(IReadOnlyList<Dynamics> machines, Touching touching)
    {
        var pieces = Divide(machines, touching.Points.Count);
        if (IsStuck(machines))
        {
            return;
        }

        _meets.Begin(touching.Points, LinkOf);
        if (pieces == 1)
        {
            MovePiece(machines, touching, Part, 1);
            return;
        }

        var things = CollectionsMarshal.AsSpan(touching.Things);
        var points = CollectionsMarshal.AsSpan(touching.Points);
        var time = Part / pieces;
        if (_gains.Length < things.Length)
        {
            _gains = new (Double3, Double3)[things.Length * 2];
        }

        if (_pushed.Length < points.Length)
        {
            _pushed = new Double3[points.Length * 2];
        }

        for (var i = 0; i < things.Length; i++)
        {
            ref var thing = ref things[i];
            _gains[i] = ((thing.Speed - thing.SpeedBefore) / pieces, (thing.Turning - thing.TurningBefore) / pieces);
            (thing.Speed, thing.Turning) = (thing.SpeedBefore, thing.TurningBefore);
        }

        for (var i = 0; i < points.Length; i++)
        {
            _pushed[i] = Double3.Zero;
            points[i].Push /= pieces;
        }

        for (var piece = 1; piece <= pieces && !IsStuck(machines); piece++)
        {
            for (var i = 0; i < things.Length; i++)
            {
                things[i].Speed += _gains[i].Speed;
                things[i].Turning += _gains[i].Turning;
            }

            MovePiece(machines, touching, time, piece / (double)pieces);
            _meets.Look(touching.Points, time * piece, true);
            for (var i = 0; i < points.Length; i++)
            {
                ref var point = ref points[i];
                _pushed[i] += point.Push;
                if (point.Thing < 0)
                {
                    continue;
                }

                var own = SpeedAt(things[point.Thing], point.At);
                var other = point.Other >= 0 ? SpeedAt(things[point.Other], point.At) : point.Part is { } part && _parts.TryGetValue(part, out var found) ? found.Machine.SpeedAt(found.Link, point.At) : point.Speed;
                point.Gap += Double3.Dot(own - other, point.Normal) * time;
                point.At += own * time;
            }

            for (var i = 0; i < things.Length; i++)
            {
                things[i].Middle += things[i].Speed * time;
            }
        }

        for (var i = 0; i < points.Length; i++)
        {
            points[i].Push = _pushed[i];
        }

        static Double3 SpeedAt(in TouchingThing thing, Double3 point)
        {
            return thing.Speed + Double3.Cross(thing.Turning, point - thing.Middle);
        }
    }

    private (Dynamics, Link)? LinkOf(MovingPart part)
    {
        return _parts.TryGetValue(part, out var found) && !found.Machine.IsAsleep ? found : null;
    }

    // The numbers are nearly right. Now the rules, the exact motors and the ends of the joints say what they are exactly.
    private string? Fit(Dynamics machine, double missing)
    {
        const double least = 1e-12, most = 1e-6;
        var mechanism = machine.Mechanism;
        MechanismJoint? held = null;
        mechanism.StopsAtLimits = false;
        try
        {
            if (mechanism.Cams.Length > 0)
            {
                var stuck = machine.BackTogether(_drives(machine, missing)) is var (end, rule) ? WhyHeld(mechanism, end, rule) : null;
                foreach (var cam in mechanism.Cams)
                {
                    cam.Measure();
                }

                if (stuck != null)
                {
                    machine.Undo();
                }

                return stuck;
            }

            foreach (var joint in machine.Joints)
            {
                if (joint.Joint.Limits is { } limits && mechanism.ValueOf(joint.Joint) is var value && Math.Clamp(value, limits.Least, limits.Most) - value is var by && Math.Abs(by) > least
                    && !machine.Back(joint.Joint, by) && Math.Abs(by) > most)
                {
                    held = joint.Joint;
                }
            }

            if (held != null || !mechanism.MoveTo(_drives(machine, missing)))
            {
                var why = held != null ? AtLimit(held, held.Limits!.Value is var (low, high) && mechanism.ValueOf(held) > high ? high : held.Limits!.Value.Least) : WhyStuck(mechanism);
                machine.Undo();
                return why;
            }
        }
        finally
        {
            mechanism.StopsAtLimits = true;
        }

        return null;
    }

    private static string WhyHeld(Mechanism mechanism, MechanismJoint? end, Rule? rule)
    {
        return end != null ? AtLimit(end, end.Limits!.Value is var (low, high) && mechanism.ValueOf(end) > (low + high) / 2 ? high : end.Limits!.Value.Least)
            : rule is CamRule cam ? $"The machine got stuck, because nothing at {cam.Joint.Name} can give way." : WhyStuck(mechanism);
    }

    public static string WhyStuck(Mechanism mechanism)
    {
        return $"The machine got stuck, because {mechanism.Broken?.Joint.Name ?? "something"} cannot follow.";
    }

    public static string AtLimit(MechanismJoint joint, double value)
    {
        return joint.Kind == JointKind.Slider
            ? string.Create(CultureInfo.InvariantCulture, $"{joint.Name} is at its limit of {value:0.###} m.")
            : string.Create(CultureInfo.InvariantCulture, $"{joint.Name} is at its limit of {value * 180 / Math.PI:0.#}°.");
    }

    /// <summary>Makes what is left of the step, and finds the forces in the joints.</summary>
    public string? Finish()
    {
        if (_machines.Count == 0)
        {
            return null;
        }

        string? stuck = null;
        while (_made < LevelMotion.PartsOfStep && stuck == null)
        {
            stuck = Move(null);
        }

        if (stuck == null && _haveWeight)
        {
            foreach (var machine in _machines)
            {
                if (!machine.IsAsleep)
                {
                    machine.Weigh(_loads);
                }

                machine.Rest();
            }
        }

        return stuck;
    }
}
