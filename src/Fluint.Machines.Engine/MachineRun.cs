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
    private MachinePlan _plan;
    private long _revision;
    private Dictionary<PlannedJoint, JointState> _motors = [];
    private Dictionary<Mechanism, (MechanismJoint, double)[]>? _drives;
    private MovingPart[] _parts = [];
    private MachineForces? _forces;
    private bool _isLost;

    // The last one that was made. What the level says is only as new as the last picture.
    private long _step;

    public MachineRun(LevelDocument document, IMatter? matter)
    {
        (_document, _motion, _revision, _matter) = (document, document.Motion, document.Revision, matter);
        _plan = MachinePlan.Read(document, matter);
        _isLost = _motion.State != MotionState.Stopped && !TakeUp(_plan);
    }

    public MachinePlan Plan => _plan;

    /// <summary>Notices what somebody has done to the level since the last time, and says why the run cannot go on with it, or null.</summary>
    public string? Update()
    {
        if (_isLost)
        {
            _isLost = false;
            return "The machine was stopped, because it has changed.";
        }

        if (_revision == _document.Revision)
        {
            return null;
        }

        _revision = _document.Revision;
        var plan = MachinePlan.Read(_document, _matter);
        if (_motion.State != MotionState.Stopped && plan.IsSameMachine(_plan) && TakeUp(plan))
        {
            return null;
        }

        (_plan, _motors, _drives, _forces) = (plan, [], null, null);
        return _motion.State == MotionState.Stopped ? null : "The machine was stopped and put back, because one of its parts or joints was changed.";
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
        foreach (var joint in plan.Joints)
        {
            var state = states[joint.Id];
            if (!state.IsSet && state.Speed != joint.Motor)
            {
                state = state with { From = state.Value, Since = _motion.Step, Speed = joint.Motor };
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
        // Somebody may just have given a motor a strongest force. Until now its machine went as the motors say, and it goes on from there.
        var didWeigh = _plan.Parts.Zip(_parts).Where(pair => pair.Second.FeelsWeight).Select(pair => pair.First.Mechanism).ToHashSet();
        _forces = new MachineForces(_plan, _parts, SpeedOf);
        foreach (var mechanism in _plan.Weighed.Where(mechanism => !didWeigh.Contains(mechanism) && _motion.Step > 0))
        {
            mechanism.Speeds([.. MotorsOf(mechanism)], _forces.SpeedsOf(mechanism));
        }

        foreach (var joint in _plan.Joints.Where(joint => joint.Mechanism is { } mechanism && didWeigh.Contains(mechanism)))
        {
            _forces.Continue(joint, states[joint.Id].Rate, states[joint.Id].Forces);
        }
    }

    private double? SpeedOf(PlannedJoint joint)
    {
        return _motors.TryGetValue(joint, out var state) ? state.Speed : null;
    }

    // Those that always keep their speed, unless all are wanted.
    private IEnumerable<(MechanismJoint Joint, double Speed)> MotorsOf(Mechanism mechanism, bool onlyExact = false)
    {
        return _motors.Where(pair => pair.Key.Mechanism == mechanism && !(onlyExact && pair.Key.Strongest > 0)).Select(pair => (pair.Key.Used!, pair.Value.Speed!.Value));
    }

    // ---------------------------------------------------------------------------------------------------------
    // Starting and stopping
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Begins from rest.</summary>
    public IReadOnlyList<MovingPart> Begin()
    {
        foreach (var mechanism in _plan.Mechanisms)
        {
            mechanism.Restore(new double[mechanism.Ways.Length], new double[mechanism.Rules.Length]);
        }

        _motors = _plan.Joints.Where(joint => joint.Motor != null && joint.Used != null).ToDictionary(joint => joint, joint => new JointState(0, Speed: joint.Motor));
        (_drives, _step) = (null, 0);
        // New ones, because whoever has the parts of the last run may still look at them.
        _parts = [.. _plan.Parts.Select(one => one.Part with { })];
        _forces = new MachineForces(_plan, _parts, SpeedOf);
        return _parts;
    }

    public void End()
    {
        (_motors, _drives, _parts, _forces) = ([], null, [], null);
    }

    public bool CanMove()
    {
        return (_motors.Count != 0 || _plan.Weighed.Count != 0) && (Locked() is not { } problem ? true : throw problem);
    }

    private LevelEditException? Locked()
    {
        foreach (var mechanism in _plan.Mechanisms)
        {
            // A motor with a limit just does not get it to move.
            if (Diagnosis.WhyLocked(mechanism, [.. MotorsOf(mechanism, true)]) is { } why)
            {
                return new LevelEditException("locked", why, "Delete one of these joints, or change a motor so that they fit together.");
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
        _step = next;
        _drives ??= _motors.Where(pair => pair.Key.Strongest <= 0).GroupBy(pair => pair.Key.Mechanism!).ToDictionary(group => group.Key, group => new (MechanismJoint, double)[group.Count()]);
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

        Place();
        _forces!.Begin((machine, missing) =>
        {
            if (!_drives.TryGetValue(machine.Mechanism, out var drives))
            {
                return [];
            }

            Fill(machine.Mechanism, drives, next - missing);
            return drives;
        });
        return null;
    }

    private void Fill(Mechanism mechanism, (MechanismJoint, double)[] drives, double step)
    {
        var count = 0;
        foreach (var (joint, state) in _motors)
        {
            if (joint.Mechanism == mechanism && joint.Strongest <= 0)
            {
                // From the beginning and not from the last step, so that nothing adds up.
                drives[count++] = (joint.Used!, state.From + state.Speed!.Value * ((step - state.Since) * LevelMotion.TimeStep));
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
        return Stuck(_forces?.Finish(), step);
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
    }

    // From now on the motors count from where everything is.
    private void Rebase(long step)
    {
        foreach (var (joint, state) in _motors.ToList())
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
            Rate = _forces?.RateOf(joint) ?? 0, Forces = _forces?.ForcesOf(joint)
        };
    }

    /// <summary>How fast the numbers of a mechanism change at this moment.</summary>
    public double[] SpeedsNow(Mechanism mechanism)
    {
        if (_forces?.Has(mechanism) == true)
        {
            return _forces.SpeedsOf(mechanism);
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

    public void SetSpeed(PlannedJoint joint, double? speed)
    {
        var own = speed is { } given ? MachinePlan.ToOwn(joint.Joint.Kind, given) : joint.Motor;
        _drives = null;
        if (own == null)
        {
            _motors.Remove(joint);
        }
        else if (!_motors.TryGetValue(joint, out var before) || before.Speed != own || before.IsSet != speed.HasValue)
        {
            _motors[joint] = new JointState(0, From: joint.Mechanism!.ValueOf(joint.Used!), Since: _step, Speed: own, IsSet: speed.HasValue);
        }

        if (_forces?.Has(joint.Mechanism!) == true)
        {
            _forces = _forces.Drive(joint, SpeedOf(joint)) ? _forces : _forces.With(_parts, SpeedOf);
        }
    }

    public MoveResult Drive(PlannedJoint joint, double value)
    {
        var mechanism = joint.Mechanism!;
        var arrived = mechanism.MoveTo([(joint.Used!, joint.Joint.Kind == JointKind.Slider ? value : value * Math.PI / 180)]);
        _forces?.Rest(mechanism);
        return Released(arrived ? null : WhyStuck(mechanism, joint));
    }

    public MoveResult Drag(MovingPart part, Layer.Mathematics.Vector3 point, Layer.Mathematics.Vector3 target)
    {
        var (_, link, mechanism) = _plan.Parts.Find(one => one.Part.Id == part.Id);
        var distance = mechanism.Pull(link, link.Motion.Back(point), target);
        _forces?.Rest(mechanism);
        // Whoever pulls with a mouse is never exactly on the way that the part can go.
        return Released(distance < 1e-4 ? null
            : mechanism.AtLimit is { } limit ? $"{limit.Name} is at its limit."
            : string.Create(CultureInfo.InvariantCulture, $"This is as near as it can get, {distance:0.###} m away."));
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
