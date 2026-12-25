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
    private MachinePlan _plan;
    private long _revision;
    private Dictionary<PlannedJoint, JointState> _motors = [];
    private Dictionary<Mechanism, (MechanismJoint, double)[]>? _drives;
    private MovingPart[] _parts = [];
    private bool _isLost;

    // The last one that was made. What the level says is only as new as the last picture.
    private long _step;

    public MachineRun(LevelDocument document)
    {
        (_document, _motion, _revision) = (document, document.Motion, document.Revision);
        _plan = MachinePlan.Read(document);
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
        var plan = MachinePlan.Read(_document);
        if (_motion.State != MotionState.Stopped && plan.IsSameMachine(_plan) && TakeUp(plan))
        {
            return null;
        }

        (_plan, _motors, _drives) = (plan, [], null);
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

        return true;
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
        return _parts = [.. _plan.Parts.Select(one => one.Part with { })];
    }

    public void End()
    {
        (_motors, _drives, _parts) = ([], null, []);
    }

    public bool CanMove()
    {
        return _motors.Count != 0 && (Locked() is not { } problem ? true : throw problem);
    }

    private LevelEditException? Locked()
    {
        foreach (var mechanism in _plan.Mechanisms)
        {
            var drives = _motors.Where(pair => pair.Key.Mechanism == mechanism).Select(pair => (pair.Key.Used!, pair.Value.Speed!.Value)).ToList();
            if (Diagnosis.WhyLocked(mechanism, drives) is { } why)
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
        _drives ??= _motors.GroupBy(pair => pair.Key.Mechanism!).ToDictionary(group => group.Key, group => new (MechanismJoint, double)[group.Count()]);
        foreach (var (mechanism, drives) in _drives)
        {
            var count = 0;
            foreach (var (joint, state) in _motors)
            {
                if (joint.Mechanism == mechanism)
                {
                    // From the beginning and not from the last step, so that nothing adds up.
                    drives[count++] = (joint.Used!, state.From + state.Speed!.Value * ((next - state.Since) * LevelMotion.TimeStep));
                }
            }

            if (!mechanism.MoveTo(drives))
            {
                Rebase(next);
                Place();
                return WhyStuck(mechanism);
            }
        }

        Place();
        return null;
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
            Value = joint is { Used: { } used, Mechanism: { } mechanism } ? mechanism.ValueOf(used) : 0, Around = joint.Rule?.Around ?? 0
        };
    }

    /// <summary>What the motors of a mechanism do at this moment.</summary>
    public IReadOnlyList<(MechanismJoint Joint, double Speed)> SpeedsNow(Mechanism mechanism)
    {
        return _motion.State != MotionState.Playing && _motion.Step == 0 ? []
            : [.. _motors.Where(pair => pair.Key.Mechanism == mechanism).Select(pair => (pair.Key.Used!, pair.Value.Speed!.Value))];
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
    }

    public MoveResult Drive(PlannedJoint joint, double value)
    {
        var mechanism = joint.Mechanism!;
        var arrived = mechanism.MoveTo([(joint.Used!, joint.Joint.Kind == JointKind.Slider ? value : value * Math.PI / 180)]);
        return Released(arrived ? null : WhyStuck(mechanism, joint));
    }

    public MoveResult Drag(MovingPart part, Layer.Mathematics.Vector3 point, Layer.Mathematics.Vector3 target)
    {
        var (_, link, mechanism) = _plan.Parts.Find(one => one.Part.Id == part.Id);
        var distance = mechanism.Pull(link, link.Motion.Back(point), target);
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
            var value = mechanism.ValueOf(limit);
            return limit.Kind == JointKind.Slider
                ? string.Create(CultureInfo.InvariantCulture, $"{limit.Name} is at its limit of {value:0.###} m.")
                : string.Create(CultureInfo.InvariantCulture, $"{limit.Name} is at its limit of {value * 180 / Math.PI:0.#}°.");
        }

        var name = mechanism.Broken?.Joint.Name ?? "something";
        return driven is { Used: { } used }
            ? string.Create(CultureInfo.InvariantCulture, $"{driven.Name} cannot go further than {mechanism.ValueOf(used) * (driven.Joint.Kind == JointKind.Slider ? 1 : 180 / Math.PI):0.###}{(driven.Joint.Kind == JointKind.Slider ? " m" : "°")}, because {name} cannot follow.")
            : $"The machine got stuck, because {name} cannot follow.";
    }
}
