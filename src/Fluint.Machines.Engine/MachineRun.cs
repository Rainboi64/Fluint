//
// MachineRun.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Engine;

/// <summary>
///     The machines of one open level at work. All that has to outlive this module is in <see cref="LevelMotion" />; a new one of these goes on
///     from there.
/// </summary>
internal sealed class MachineRun
{
    private readonly LevelDocument _document;
    private readonly LevelMotion _motion;
    private readonly IMatter? _matter;
    private readonly IAirflow? _airflow;
    private MachinePlan _plan;
    private long _revision;
    private Dictionary<PlannedJoint, JointState> _motors = [];
    private Dictionary<Mechanism, (MechanismJoint, double)[]>? _drives;

    // What somebody has set, in N·m or N.
    private readonly Dictionary<PlannedJoint, double> _frictions = [];

    private MovingPart[] _parts = [];
    private MachineForces? _forces;

    // Machines without weight that a hand has, or had until a moment ago.
    private MachineForces? _coasting;

    // All that a hand has or had, with or without weight.
    private readonly Dictionary<Mechanism, Taken> _taken = [];
    private bool _isLost;

    // Up to where it knows what scripts have changed about joints.
    private long _properties;

    // The last one that was made. What the level says is only as new as the last picture.
    private long _step;

    /// <summary>What becomes of the motors of a machine that somebody takes by hand.</summary>
    private sealed class Taken
    {
        /// <summary>The step in which it was let go, or null as long as it is held.</summary>
        public long? LetGo;

        /// <summary>How fast the joints with a motor moved then.</summary>
        public readonly Dictionary<PlannedJoint, double> Rates = [];
    }

    public MachineRun(LevelDocument document, IMatter? matter, IAirflow? airflow)
    {
        (_document, _motion, _revision, _matter, _airflow) = (document, document.Motion, document.Revision, matter, airflow);
        _plan = MachinePlan.Read(document, matter, airflow);
        _properties = _motion.PropertiesVersion;
        _isLost = _motion.State != MotionState.Stopped && !TakeUp(_plan);
    }

    public MachinePlan Plan => _plan;

    public bool IsStopped => _motion.State == MotionState.Stopped;

    /// <summary>Notices what somebody has done to the level since the last time, and says why the run cannot go on with it, or null.</summary>
    public string? Update()
    {
        if (_isLost)
        {
            _isLost = false;
            return "The machine was stopped, because it has changed.";
        }

        // What scripts have changed is over when the level stops. While it plays, the next step takes it over.
        if (_revision == _document.Revision && (_properties == _motion.PropertiesVersion || _motion.State != MotionState.Stopped))
        {
            return null;
        }

        (_revision, _properties) = (_document.Revision, _motion.PropertiesVersion);
        var plan = MachinePlan.Read(_document, _matter, _airflow);
        if (_motion.State != MotionState.Stopped && plan.IsSameMachine(_plan) && TakeUp(plan))
        {
            // What a machine stands on may be another one now.
            _plan.Mechanisms.ForEach(_forces!.Wake);
            return null;
        }

        (_plan, _motors, _drives, _forces, _coasting) = (plan, [], null, null, null);
        _taken.Clear();
        _frictions.Clear();
        return _motion.State == MotionState.Stopped ? null : "The machine was stopped and put back, because one of its parts or joints was changed.";
    }

    /// <summary>Takes over what scripts have changed about the joints and the air since the last step.</summary>
    private void TakeProperties()
    {
        _properties = _motion.PropertiesVersion;
        _plan.Air = _document.AirNow;
        foreach (var joint in _plan.Joints)
        {
            if (!_motion.IsChanged(joint.Entity))
            {
                continue;
            }

            var before = (joint.Motor, joint.To, joint.Strongest, joint.LetsGo, joint.Stiffness, joint.Relaxed, joint.Friction, joint.Damping);
            MachinePlan.ReadParts(_document, joint);
            var now = (joint.Motor, joint.To, joint.Strongest, joint.LetsGo, joint.Stiffness, joint.Relaxed, joint.Friction, joint.Damping);
            if (before == now)
            {
                continue;
            }

            if (joint.Used == null || joint.Mechanism == null)
            {
                continue; // Something is wrong with it, and that was said when the level began to play.
            }

            // A motor, a strongest force or a spring that was not there makes another calculation of it.
            if ((before.Motor != null, before.Strongest > 0, before.LetsGo > 0, before.Stiffness > 0) != (now.Motor != null, now.Strongest > 0, now.LetsGo > 0, now.Stiffness > 0))
            {
                Show(); // It goes on from what the joints say.
                TakeUp(MachinePlan.Read(_document, _matter, _airflow));
                _plan.Mechanisms.ForEach(_forces!.Wake);
                return;
            }

            _forces?.Tune(joint);
            if (before.Friction != now.Friction)
            {
                _frictions.Remove(joint);
                _forces?.Brake(joint, now.Friction);
            }

            if (before.Motor != now.Motor || before.To != now.To)
            {
                Set(joint, now.Motor, PlaceIn(joint, now.To), false);
            }

            _forces?.Wake(joint.Mechanism);
        }
    }

    // Goes on with another reading of the same machine, from what the joints say.
    private bool TakeUp(MachinePlan plan)
    {
        var states = _motion.Joints;
        _step = _motion.Step;
        // Scripts move parts too, and those are none of its own.
        var moving = _motion.Parts.Where(part => !part.IsLoose).ToDictionary(part => part.Id);
        MovingPart[] parts = [.. plan.Parts.Select(one => moving.GetValueOrDefault(one.Part.Id)).OfType<MovingPart>()];
        if (parts.Length != plan.Parts.Count || states.Count != plan.Joints.Count || !plan.Joints.TrueForAll(joint => states.ContainsKey(joint.Id)))
        {
            return false;
        }

        for (var i = 0; i < parts.Length; i++)
        {
            if (plan.Parts[i].Link.Base is { } free)
            {
                free.Put(parts[i].Motion);
            }
        }

        foreach (var mechanism in plan.Mechanisms)
        {
            var own = plan.Joints.Where(joint => joint.Mechanism == mechanism).ToList();
            var values = new double[mechanism.Ways.Length];
            foreach (var joint in own.Where(joint => joint.Used?.Way != null))
            {
                values[joint.Used!.Way!.Index] = states[joint.Id].Value;
            }

            mechanism.Restore(values, [.. mechanism.Rules.Select(rule => states[own.Find(joint => joint.Rule == rule)!.Id].Around)]);
        }

        (_plan, _parts, _motors, _drives) = (plan, parts, [], null);
        _frictions.Clear();
        foreach (var joint in plan.Joints)
        {
            var state = states[joint.Id];
            if (state.Friction is { } friction)
            {
                _frictions.Add(joint, friction);
            }

            if (!state.IsSet && (state.Speed != joint.Motor || state.To != PlaceIn(joint, joint.To)))
            {
                state = state with { From = state.Value, Since = _motion.Step, Speed = joint.Motor, To = PlaceIn(joint, joint.To), HasLetGo = false };
            }
            else if (state.HasLetGo && joint.LetsGo <= 0)
            {
                // It is not that kind of motor any more, so it takes hold where it is.
                state = state with { From = state.Value, Since = _motion.Step, HasLetGo = false };
            }

            if (state.Speed != null)
            {
                _motors.Add(joint, state);
            }
        }

        TakeUpForces(states);
        return true;
    }

    private void TakeUpForces(IReadOnlyDictionary<StableId, JointState> states)
    {
        _taken.Clear();
        foreach (var joint in _plan.Joints)
        {
            if (joint.Mechanism is { } mechanism && states[joint.Id].Taken is { } taken)
            {
                if (!_taken.TryGetValue(mechanism, out var known))
                {
                    _taken.Add(mechanism, known = new Taken { LetGo = taken.LetGo });
                }

                known.Rates[joint] = taken.Rate;
            }
        }

        // Somebody may just have given a motor a strongest force. Until now its machine went as the motors say, and it goes on from there.
        var didWeigh = _plan.Parts.Zip(_parts).Where(pair => pair.Second.FeelsWeight).Select(pair => pair.First.Mechanism).ToHashSet();
        didWeigh.UnionWith(_taken.Keys);
        _forces = new MachineForces(_plan, _parts, WishOf, _taken.ContainsKey);
        _coasting = _taken.Count == 0 ? null : new MachineForces(_plan, _parts, WishOf, _taken.ContainsKey, false);
        foreach (var mechanism in _plan.Weighed.Where(mechanism => !didWeigh.Contains(mechanism) && _motion.Step > 0))
        {
            mechanism.Speeds([.. MotorsOf(mechanism)], _forces.SpeedsOf(mechanism));
        }

        foreach (var joint in _plan.Joints.Where(joint => joint.Mechanism is { } mechanism && didWeigh.Contains(mechanism)))
        {
            _forces.Continue(joint, states[joint.Id].Rate, states[joint.Id].Forces);
            _coasting?.Continue(joint, states[joint.Id].Rate, null);
        }

        for (var i = 0; i < _parts.Length; i++)
        {
            if (_plan.Parts[i].Link.Base != null)
            {
                _forces.Continue(_plan.Parts[i].Mechanism, _parts[i]);
            }
        }
    }

    private double? SpeedOf(PlannedJoint joint)
    {
        return !_motors.TryGetValue(joint, out var state) || state.HasLetGo ? null : joint.Strongest > 0 ? state.Speed : RateOf(state);
    }

    private JointWish WishOf(PlannedJoint joint)
    {
        return new JointWish(MotorOf(joint), joint.Strongest > 0 && _motors.TryGetValue(joint, out var state) ? state.To : null, _frictions.TryGetValue(joint, out var friction) ? friction : joint.Friction);
    }

    // It cannot get farther than its end.
    private static double? PlaceIn(PlannedJoint joint, double? to)
    {
        return to is { } place && joint.Used?.Limits is { } limits ? Math.Clamp(place, limits.Least, limits.Most) : to;
    }

    // Where a motor that always keeps its speed is, a number of steps after it got it. From the beginning and not from the last step, so that nothing adds up.
    private static double PlaceOf(in JointState state, double steps)
    {
        if (state.To is not { } to)
        {
            return state.From + state.Speed!.Value * (steps * LevelMotion.TimeStep);
        }

        // Within a step it goes evenly, also in the one in which it gets there.
        var (whole, from) = (Math.Floor(steps), state.From);
        var (far, speed) = (to - from, Math.Abs(state.Speed!.Value) * LevelMotion.TimeStep);
        var before = At(whole);
        return steps > whole ? before + (At(whole + 1) - before) * (steps - whole) : before;

        double At(double count)
        {
            var gone = speed * Math.Max(0, count);
            return gone >= Math.Abs(far) ? to : from + Math.Sign(far) * gone;
        }
    }

    // How fast it is in the step that is being made, or was made last.
    private double RateOf(in JointState state)
    {
        return state.To == null ? state.Speed!.Value : (PlaceOf(state, _step - state.Since) - PlaceOf(state, _step - 1 - state.Since)) / LevelMotion.TimeStep;
    }

    // What its motor does to it now. One that always keeps its speed lets go for a hand, and takes its machine back little by little.
    private double? MotorOf(PlannedJoint joint)
    {
        var speed = SpeedOf(joint);
        if (speed == null || joint.Strongest > 0 || !_taken.TryGetValue(joint.Mechanism!, out var taken))
        {
            return speed;
        }

        return taken.LetGo is { } since ? speed + (taken.Rates.GetValueOrDefault(joint) - speed) * HandFeel.LeftOfThrow((_step - since) * LevelMotion.TimeStep) : null;
    }

    // Those that always keep their speed, unless all are wanted.
    private IEnumerable<(MechanismJoint Joint, double Speed)> MotorsOf(Mechanism mechanism, bool onlyExact = false)
    {
        return _motors.Where(pair => pair.Key.Mechanism == mechanism && !(onlyExact && pair.Key.Strongest > 0)).Select(pair => (pair.Key.Used!, RateOf(pair.Value)));
    }

    // ---------------------------------------------------------------------------------------------------------
    // Starting and stopping
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Begins from rest.</summary>
    public IReadOnlyList<MovingPart> Begin()
    {
        foreach (var mechanism in _plan.Mechanisms)
        {
            mechanism.Base?.Put(RigidMotion.None);
            mechanism.Restore(new double[mechanism.Ways.Length], new double[mechanism.Rules.Length]);
        }

        Seat();

        _motors = _plan.Joints.Where(joint => joint.Motor != null && joint.Used != null).ToDictionary(joint => joint, joint => new JointState(0, Speed: joint.Motor, To: PlaceIn(joint, joint.To)));
        _frictions.Clear();
        (_drives, _step) = (null, 0);
        // New ones, because whoever has the parts of the last run may still look at them.
        _parts = [.. _plan.Parts.Select(one => one.Part with { })];
        _taken.Clear();
        (_forces, _coasting) = (new MachineForces(_plan, _parts, WishOf, _taken.ContainsKey), null);
        return _parts;
    }

    // What rides on an outline and cannot lift off from it lies on it from the beginning, also where the level leaves a gap. The motors stay where they are.
    private void Seat()
    {
        foreach (var mechanism in _plan.Mechanisms.Where(mechanism => Array.Exists(mechanism.Rules, rule => rule is CamRule)))
        {
            if (!mechanism.MoveTo([.. _plan.Joints.Where(joint => joint is { Motor: not null, Used: not null } && joint.Mechanism == mechanism).Select(joint => (joint.Used!, 0.0))]))
            {
                mechanism.Restore(new double[mechanism.Ways.Length], new double[mechanism.Rules.Length]);
            }
        }
    }

    public void End()
    {
        (_motors, _drives, _parts, _forces, _coasting) = ([], null, [], null, null);
        _taken.Clear();
        _frictions.Clear();
    }

    public bool CanMove()
    {
        // Without a motor and without weight it waits for a hand.
        return (_motors.Count != 0 || _plan.Weighed.Count != 0 || _plan.Mechanisms.Exists(Diagnosis.IsFree)) && (Locked() is not { } problem ? true : throw problem);
    }

    private LevelEditException? Locked()
    {
        foreach (var mechanism in _plan.Mechanisms)
        {
            // A motor with a limit just does not get it to move.
            if (Diagnosis.WhyLocked(mechanism, [.. MotorsOf(mechanism, true)]) is { } why)
            {
                return why;
            }
        }

        return null;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Time
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Moves everything to where it is at a step, and says what is stuck, or null.</summary>
    public string? Advance(long next)
    {
        if (_properties != _motion.PropertiesVersion)
        {
            TakeProperties();
        }

        _step = next;
        if (_motion.Hand != null || _motion.Throws.Count > 0 || _taken.Count > 0)
        {
            FollowHands();
        }

        _drives ??= _motors.Where(pair => pair.Key.Strongest <= 0 && !_taken.ContainsKey(pair.Key.Mechanism!)).GroupBy(pair => pair.Key.Mechanism!).ToDictionary(group => group.Key, group => new (MechanismJoint, double)[group.Count()]);
        foreach (var (mechanism, drives) in _drives)
        {
            if (_forces!.Has(mechanism))
            {
                continue;
            }

            Fill(mechanism, drives, next);
            if (!mechanism.MoveTo(drives))
            {
                Rebase(next);
                Place();
                return WhyStuck(mechanism);
            }
        }

        if (_coasting != null)
        {
            _coasting.Begin((_, _) => []);
            _coasting.Finish();
        }

        Place();
        foreach (var (joint, state) in _motors)
        {
            // It stops when it gets there.
            if (state.To != null && joint.Strongest <= 0 && _forces!.Has(joint.Mechanism!) && !_taken.ContainsKey(joint.Mechanism!))
            {
                _forces.Return(joint, RateOf(state));
            }
        }

        _forces!.Begin((machine, missing) =>
        {
            if (!_drives.TryGetValue(machine.Mechanism, out var drives))
            {
                return [];
            }

            Fill(machine.Mechanism, drives, next - missing);
            return drives;
        }, _plan.Air?.At((next - 0.5) * LevelMotion.TimeStep) ?? default);
        return null;
    }

    // Pulls and throws what is its own, and lets the motors have their machines back.
    private void FollowHands()
    {
        var pulls = new List<(Mechanism Mechanism, HandPull Pull)>();
        if (_motion.Hand is { } hand && Find(hand.What) is var (held, on))
        {
            pulls.Add((on, new HandPull(held, hand.AtRest, hand.Target, Double3.Zero)));
        }

        foreach (var thrown in _motion.Throws)
        {
            if (Find(thrown.What) is var (link, of))
            {
                pulls.Add((of, new HandPull(link, thrown.AtRest, null, thrown.Speed)));
            }
        }

        var isOther = false;
        foreach (var mechanism in pulls.Select(pull => pull.Mechanism).Distinct())
        {
            if (!_taken.TryGetValue(mechanism, out var taken))
            {
                Take(mechanism);
                isOther = true;
            }
            else if (taken.LetGo != null)
            {
                taken.LetGo = null;
                isOther = true;
            }
        }

        foreach (var (mechanism, taken) in _taken.ToList())
        {
            if (pulls.Exists(pull => pull.Mechanism == mechanism))
            {
                continue;
            }

            if (taken.LetGo == null)
            {
                LetGo(mechanism, taken);
                isOther = true;
            }
            else if (IsBack(mechanism, taken.LetGo.Value))
            {
                _taken.Remove(mechanism);
                Rebase(_step - 1, mechanism);
                isOther = true;
            }
        }

        if (isOther)
        {
            Renew();
        }

        foreach (var (mechanism, taken) in _taken)
        {
            var forces = ForcesOf(mechanism)!;
            forces.Wake(mechanism);
            forces.Take(mechanism, pulls.Where(pull => pull.Mechanism == mechanism).Select(pull => pull.Pull));
            foreach (var joint in _motors.Keys.Where(joint => joint.Mechanism == mechanism && joint.Strongest <= 0 && taken.LetGo != null))
            {
                forces.Return(joint, MotorOf(joint));
            }
        }
    }

    private (Link, Mechanism)? Find(MotionId what)
    {
        foreach (var (part, link, mechanism) in _plan.Parts)
        {
            if (part.Id == what.Object && !what.Object.IsNone)
            {
                return (link, mechanism);
            }
        }

        return null;
    }

    /// <summary>What the air does now to each machine that feels it.</summary>
    public void AirOn(ICollection<AirTouch> touches)
    {
        if (IsStopped || _forces == null || _plan.Air is not { } air)
        {
            return;
        }

        foreach (var mechanism in _plan.Mechanisms)
        {
            // The part that carries it stands for it, or else the first.
            var index = _plan.Parts.FindIndex(one => one.Mechanism == mechanism && one.Link.Base != null);
            index = index < 0 ? _plan.Parts.FindIndex(one => one.Mechanism == mechanism) : index;
            if (index >= 0)
            {
                _forces.AirOn(mechanism, air.At(_motion.Time), new MotionId(_plan.Parts[index].Part.Id), touches);
            }
        }
    }

    /// <inheritdoc cref="LinkAir.Forget" />
    public void ForgetAir()
    {
        _forces?.ForgetAir();
        _coasting?.ForgetAir();
    }

    private MachineForces? ForcesOf(Mechanism mechanism)
    {
        return _forces?.Has(mechanism) == true ? _forces : _coasting?.Has(mechanism) == true ? _coasting : null;
    }

    // From now on it moves by forces, with the speed that it has.
    private void Take(Mechanism mechanism)
    {
        var speeds = SpeedsNow(mechanism);
        _taken.Add(mechanism, new Taken());
        if (ForcesOf(mechanism) == null)
        {
            Renew();
            speeds.CopyTo(_coasting!.SpeedsOf(mechanism), 0);
        }
    }

    private void LetGo(Mechanism mechanism, Taken taken)
    {
        taken.LetGo = _step - 1;
        foreach (var joint in _plan.Joints.Where(joint => joint is { Used: not null } && joint.Mechanism == mechanism))
        {
            taken.Rates[joint] = ForcesOf(mechanism)!.RateOf(joint);
        }
    }

    // Whether the motors have it back, and what no motor moves has come to rest.
    private bool IsBack(Mechanism mechanism, long letGo)
    {
        (MechanismJoint, double)[] motors = [.. MotorsOf(mechanism, true)];
        var isWeighed = _plan.Weighed.Contains(mechanism);
        if ((motors.Length > 0 || isWeighed) && (_step - 1 - letGo) * LevelMotion.TimeStep < HandFeel.MotorReturns)
        {
            return false;
        }

        if (isWeighed)
        {
            return true;
        }

        var (now, own) = (_coasting!.SpeedsOf(mechanism), new double[mechanism.Ways.Length]);
        if (motors.Length > 0)
        {
            mechanism.Speeds(motors, own);
        }

        return now.Zip(own).All(pair => Math.Abs(pair.First - pair.Second) < HandFeel.Still);
    }

    // The same movement with other motors.
    private void Renew()
    {
        _drives = null;
        _forces = _forces!.With(_parts, WishOf, _taken.ContainsKey);
        var before = _coasting;
        _coasting = _taken.Keys.All(_plan.Weighed.Contains) ? null : new MachineForces(_plan, _parts, WishOf, _taken.ContainsKey, false);
        foreach (var mechanism in _taken.Keys.Where(mechanism => before?.Has(mechanism) == true))
        {
            before!.SpeedsOf(mechanism).CopyTo(_coasting!.SpeedsOf(mechanism), 0);
        }
    }

    private void Fill(Mechanism mechanism, (MechanismJoint, double)[] drives, double step)
    {
        var count = 0;
        foreach (var (joint, state) in _motors)
        {
            if (joint.Mechanism == mechanism && joint.Strongest <= 0)
            {
                drives[count++] = (joint.Used!, PlaceOf(state, step - state.Since));
            }
        }
    }

    /// <summary>Moves what feels its weight by a part of the step, together with the loose things that touch it.</summary>
    public string? StepTogether(Touching touching)
    {
        return Stuck(_forces?.Move(touching), _step);
    }

    /// <summary>Ends a step for what feels its weight.</summary>
    public string? Finish(long step)
    {
        var stuck = _forces?.Finish();
        foreach (var joint in _plan.LettingGo)
        {
            if (_forces!.HasLetGo(joint) && _motors.TryGetValue(joint, out var state) && !state.HasLetGo)
            {
                _motors[joint] = state with { HasLetGo = true };
            }
        }

        ShowFree();
        return Stuck(stuck, step);
    }

    // What nothing joins to the level says how fast it is too, like something loose.
    private void ShowFree()
    {
        for (var i = 0; i < _parts.Length; i++)
        {
            if (_parts[i].IsFree)
            {
                _forces?.Show(i, _parts[i]);
            }
        }
    }

    /// <summary>How many of the machines that nothing joins to the level move, or could at any moment.</summary>
    public int AwakeMachines => _motion.State == MotionState.Stopped ? 0 : _parts.Where(part => part is { IsFree: true, IsAsleep: false }).Select(part => part.Machine).Distinct().Count();

    /// <summary>Into how many parts the machine of a joint divides a step now, or null when it does not feel its weight.</summary>
    public int? PartsOfStep(PlannedJoint joint)
    {
        return _motion.State != MotionState.Stopped && joint.Mechanism is { } mechanism && _forces?.Of(mechanism) is { } machine ? machine.Pieces * LevelMotion.PartsOfStep : null;
    }

    /// <summary>The machines that would need more parts of a step than there are, so that they are calculated less exactly.</summary>
    public IEnumerable<MachineProblem> TooFast()
    {
        foreach (var mechanism in _motion.State == MotionState.Stopped ? [] : _plan.Weighed)
        {
            if (_forces?.Of(mechanism) is not { Lacks: > 1 } machine)
            {
                continue;
            }

            var joints = _plan.Joints.Where(joint => joint.Mechanism == mechanism && joint.Used != null && (machine.IsStiff ? joint.Stiffness > 0 : joint.Joint.Kind == JointKind.Hinge));
            var joint = joints.MaxBy(joint => machine.IsStiff ? joint.Stiffness : Math.Abs(machine.SpeedOf(joint.Used!)))!;
            yield return new MachineProblem("too_fast", string.Create(CultureInfo.InvariantCulture,
                $"{(machine.IsStiff ? $"The spring in {joint.Name} is so stiff" : $"{joint.Name} turns so fast")} that a step would need {machine.Lacks * machine.Most * LevelMotion.PartsOfStep:0} parts. There are at most {machine.Most * LevelMotion.PartsOfStep}{(machine.Most < Dynamics.MostPieces ? " with so much that touches it" : "")}, so its machine is less exact now."), [joint.Id]);
        }
    }

    private string? Stuck(string? why, long step)
    {
        if (why != null)
        {
            Rebase(step);
        }

        return why;
    }

    /// <summary>Tells everybody where the parts are.</summary>
    public void Place()
    {
        for (var i = 0; i < _parts.Length; i++)
        {
            _parts[i].Move(_plan.Parts[i].Link.Motion);
        }

        ShowFree();
    }

    // From now on the motors count from where everything is.
    private void Rebase(long step, Mechanism? only = null)
    {
        foreach (var (joint, state) in _motors.Where(pair => only == null || pair.Key.Mechanism == only).ToList())
        {
            _motors[joint] = state with { From = joint.Mechanism!.ValueOf(joint.Used!), Since = step };
        }
    }

    /// <summary>Tells everybody what the joints do.</summary>
    public void Show()
    {
        var joints = new Dictionary<StableId, JointState>(_plan.Joints.Count);
        foreach (var joint in _plan.Joints)
        {
            joints.Add(joint.Id, StateOf(joint));
        }

        _motion.SetJoints(joints);
    }

    /// <summary>What a joint does now, also between two pictures. <see cref="LevelMotion.Joints" /> only knows what was shown.</summary>
    public JointState StateOf(PlannedJoint joint)
    {
        return _motion.State == MotionState.Stopped ? default : _motors.GetValueOrDefault(joint) with
        {
            Value = joint is { Used: { } used, Mechanism: { } mechanism } ? mechanism.ValueOf(used) : 0, Around = joint.Rule?.Around ?? 0,
            Friction = _frictions.TryGetValue(joint, out var friction) ? friction : null,
            Rate = joint.Mechanism is { } own ? ForcesOf(own)?.RateOf(joint) ?? 0 : 0, Forces = _forces?.ForcesOf(joint),
            Taken = joint.Mechanism is { } its && _taken.TryGetValue(its, out var taken) ? new TakenJoint(taken.LetGo, taken.Rates.GetValueOrDefault(joint)) : null
        };
    }

    /// <summary>How fast the numbers of a mechanism change at this moment.</summary>
    public double[] SpeedsNow(Mechanism mechanism)
    {
        if (ForcesOf(mechanism) is { } forces)
        {
            return forces.SpeedsOf(mechanism);
        }

        var speeds = new double[mechanism.Ways.Length];
        mechanism.Speeds(_motion.State != MotionState.Playing && _motion.Step == 0 ? [] : [.. MotorsOf(mechanism)], speeds);
        return speeds;
    }

    // ---------------------------------------------------------------------------------------------------------
    // By hand and by code
    // ---------------------------------------------------------------------------------------------------------

    public static void CheckSpeed(PlannedJoint joint, double? speed)
    {
        Require(joint);
        if (speed is { } wanted && !double.IsFinite(wanted))
        {
            throw new LevelEditException("out_of_range", "The speed is not a number.");
        }
    }

    public static void CheckValue(PlannedJoint joint, double value)
    {
        Require(joint);
        if (!double.IsFinite(value))
        {
            throw new LevelEditException("out_of_range", "The value is not a number.");
        }
    }

    public static void CheckFriction(PlannedJoint joint, double? friction)
    {
        Require(joint);
        if (friction is { } wanted && !(double.IsFinite(wanted) && wanted >= 0))
        {
            throw new LevelEditException("out_of_range", "The friction is not a number that is 0 or more.");
        }
    }

    public void SetFriction(PlannedJoint joint, double? friction)
    {
        var before = _frictions.TryGetValue(joint, out var set) ? set : joint.Friction;
        if (friction is { } given)
        {
            _frictions[joint] = given;
        }
        else
        {
            _frictions.Remove(joint);
        }

        if ((friction ?? joint.Friction) is var now && now != before)
        {
            _forces?.Brake(joint, now);
            _forces?.Wake(joint.Mechanism!);
        }
    }

    public void SetSpeed(PlannedJoint joint, double? speed)
    {
        Set(joint, speed is { } given ? MachinePlan.ToOwn(joint.Joint.Kind, given) : joint.Motor, speed == null ? PlaceIn(joint, joint.To) : null, speed != null);
    }

    public void SetPlace(PlannedJoint joint, double? place)
    {
        if (place is not { } given)
        {
            SetSpeed(joint, null);
            return;
        }

        var isSlider = joint.Joint.Kind == JointKind.Slider;
        var speed = _motors.TryGetValue(joint, out var now) ? now.Speed : joint.Motor;
        Set(joint, speed is { } known and not 0 ? known : isSlider ? MachinePlan.UsualSpeed : MachinePlan.UsualTurning, PlaceIn(joint, isSlider ? given : given * Math.PI / 180), true);
    }

    private void Set(PlannedJoint joint, double? own, double? to, bool isSet)
    {
        if (own != null && _motors.TryGetValue(joint, out var same) && same.Speed == own && same.To == to && same.IsSet == isSet && !same.HasLetGo)
        {
            return; // It does that already.
        }

        _drives = null;
        if (own == null)
        {
            _motors.Remove(joint);
        }
        else if (!_motors.TryGetValue(joint, out var before) || before.Speed != own || before.To != to || before.IsSet != isSet)
        {
            _motors[joint] = new JointState(0, From: joint.Mechanism!.ValueOf(joint.Used!), Since: _step, Speed: own, IsSet: isSet, To: to);
        }

        if (_taken.TryGetValue(joint.Mechanism!, out var taken))
        {
            if (taken.LetGo != null)
            {
                LetGo(joint.Mechanism!, taken); // From the speed that it has now to the new one.
                taken.LetGo = _step;
            }

            Renew();
        }
        else if (_forces?.Has(joint.Mechanism!) == true)
        {
            _forces = _forces.Drive(joint, SpeedOf(joint), WishOf(joint).To) ? _forces : _forces.With(_parts, WishOf, _taken.ContainsKey);
            _forces.Wake(joint.Mechanism!);
        }
    }

    public MoveResult Drive(PlannedJoint joint, double value)
    {
        var mechanism = joint.Mechanism!;
        var arrived = mechanism.MoveTo([(joint.Used!, joint.Joint.Kind == JointKind.Slider ? value : value * Math.PI / 180)]);
        Rest(mechanism);
        return Released(arrived ? null : WhyStuck(mechanism, joint));
    }

    public MoveResult Drag(MovingPart part, Layer.Mathematics.Vector3 point, Layer.Mathematics.Vector3 target)
    {
        var (_, link, mechanism) = _plan.Parts.Find(one => one.Part.Id == part.Id);
        var distance = mechanism.Pull(link, link.Motion.Back(point), target);
        Rest(mechanism);
        // Whoever pulls with a mouse is never exactly on the way that the part can go.
        return Released(distance < 1e-4 ? null
            : mechanism.AtLimit is { } limit ? $"{limit.Name} is at its limit."
            : string.Create(CultureInfo.InvariantCulture, $"This is as near as it can get, {distance:0.###} m away."));
    }

    // Somebody puts it somewhere while time stands still, so it has no speed left from before.
    private void Rest(Mechanism mechanism)
    {
        if (_taken.Remove(mechanism))
        {
            Renew();
        }

        _forces?.Rest(mechanism);
        _forces?.Wake(mechanism);
        if (mechanism.Base is { } free)
        {
            free.Settle(mechanism.Values, new double[mechanism.Ways.Length]);
            mechanism.Place();
        }
    }

    private static void Require(PlannedJoint joint)
    {
        if (joint.Joint.Kind is not (JointKind.Hinge or JointKind.Slider))
        {
            throw new LevelEditException("not_drivable", $"{joint.Name} is not a hinge or a slider, so nothing can move it by itself.");
        }

        if (joint.Used == null || joint.Mechanism == null)
        {
            throw new LevelEditException("not_used", $"{joint.Name} does not work, because something is wrong with it.", "The command machine-check says what.");
        }
    }

    private MoveResult Released(string? reason)
    {
        Rebase(_motion.Step);
        return new MoveResult(reason == null, reason);
    }

    private string WhyStuck(Mechanism mechanism, PlannedJoint? driven = null)
    {
        if (mechanism.AtLimit is { } limit)
        {
            return MachineForces.AtLimit(limit, mechanism.ValueOf(limit));
        }

        return driven is { Used: { } used }
            ? string.Create(CultureInfo.InvariantCulture, $"{driven.Name} cannot go further than {mechanism.ValueOf(used) * (driven.Joint.Kind == JointKind.Slider ? 1 : 180 / Math.PI):0.###}{(driven.Joint.Kind == JointKind.Slider ? " m" : "°")}, because {mechanism.Broken?.Joint.Name ?? "something"} cannot follow.")
            : MachineForces.WhyStuck(mechanism);
    }
}
