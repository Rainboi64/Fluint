//
// MachineRun.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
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
    // More than this and the window would stand still, so the machine becomes slower instead.
    private static readonly TimeSpan LongestTurn = TimeSpan.FromMilliseconds(8);

    private readonly LevelDocument _document;
    private readonly LevelMotion _motion;
    private MachinePlan _plan;
    private long _revision;
    private Dictionary<PlannedJoint, JointState> _motors = [];
    private Dictionary<Mechanism, (MechanismJoint, double)[]>? _drives;
    private long _clock;
    private double _owed;

    public MachineRun(LevelDocument document)
    {
        (_document, _motion, _revision) = (document, document.Motion, document.Revision);
        _plan = MachinePlan.Read(document);
        if (_motion.State != MotionState.Stopped && !TakeUp(_plan))
        {
            _motion.End("The machine was stopped, because it has changed.");
        }

        _clock = Stopwatch.GetTimestamp();
    }

    public MachinePlan Plan => _plan;

    /// <summary>Notices what somebody has done to the level since the last time.</summary>
    public void Update()
    {
        if (_revision == _document.Revision)
        {
            return;
        }

        _revision = _document.Revision;
        var plan = MachinePlan.Read(_document);
        if (_motion.State == MotionState.Stopped)
        {
            (_plan, _motors, _drives) = (plan, [], null);
            return;
        }

        var isSame = plan.IsSameMachine(_plan);
        if (isSame && TakeUp(plan))
        {
            return;
        }

        (_plan, _motors, _drives) = (plan, [], null);
        _motion.End("The machine was stopped and put back, because one of its parts or joints was changed.");
    }

    // Goes on with another reading of the same machine, from what the joints say.
    private bool TakeUp(MachinePlan plan)
    {
        var states = _motion.Joints;
        if (!plan.Parts.Select(one => one.Part.Id).SequenceEqual(_motion.Parts.Select(part => part.Id)) || !plan.Joints.TrueForAll(joint => states.ContainsKey(joint.Id)))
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

        (_plan, _motors, _drives) = (plan, [], null);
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

    /// <summary>Begins from rest. The machine stands still until somebody lets it go.</summary>
    public void Begin()
    {
        foreach (var mechanism in _plan.Mechanisms)
        {
            mechanism.Restore(new double[mechanism.Ways.Length], new double[mechanism.Rules.Length]);
        }

        _motors = _plan.Joints.Where(joint => joint.Motor != null && joint.Used != null).ToDictionary(joint => joint, joint => new JointState(0, Speed: joint.Motor));
        _drives = null;
        // New ones, because whoever has the parts of the last run may still look at them.
        _motion.Begin([.. _plan.Parts.Select(one => one.Part with { })]);
        Show(0);
    }

    public void Stop()
    {
        (_motors, _drives, _owed) = ([], null, 0);
        _motion.End();
    }

    public void Pause(string? message = null)
    {
        if (_motion.State != MotionState.Stopped)
        {
            _motion.Continue(false, message);
        }
    }

    public void Play()
    {
        Prepare();
        _motion.Continue(true);
        (_clock, _owed) = (Stopwatch.GetTimestamp(), 0);
    }

    // Everything that has to be right before time can go on.
    private void Prepare()
    {
        var wasStopped = _motion.State == MotionState.Stopped;
        if (wasStopped)
        {
            Begin();
        }

        var problem = _motors.Count == 0
            ? new LevelEditException("no_motor", _plan.Joints.Count == 0 ? "There is no machine in this level." : "Nothing drives this machine.",
                _plan.Joints.Count == 0 ? "Join two parts first (create_joint)." : "Give a hinge or a slider a motor (set_motor).")
            : Locked();
        if (problem != null)
        {
            if (wasStopped)
            {
                Stop();
            }

            throw problem;
        }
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

    /// <summary>Catches up with the clock on the wall.</summary>
    public void Follow()
    {
        if (_motion.State != MotionState.Playing)
        {
            return;
        }

        var now = Stopwatch.GetTimestamp();
        _owed += Stopwatch.GetElapsedTime(_clock, now).TotalSeconds;
        _clock = now;
        var steps = (long)(_owed / LevelMotion.TimeStep);
        if (steps <= 0)
        {
            return;
        }

        _owed -= steps * LevelMotion.TimeStep;
        var step = _motion.Step;
        string? stuck = null;
        for (; steps > 0 && stuck == null; steps--)
        {
            stuck = Advance(ref step);
            if (Stopwatch.GetElapsedTime(now) > LongestTurn)
            {
                _owed = 0;
                break;
            }
        }

        Show(step);
        if (stuck != null)
        {
            Pause(stuck);
        }
    }

    public void RunTo(double seconds)
    {
        if (!(seconds >= 0) || seconds > 1e7)
        {
            throw new LevelEditException("out_of_range", string.Create(CultureInfo.InvariantCulture, $"The time is {seconds} s."), "Use 0 or more seconds.");
        }

        var target = (long)Math.Round(seconds / LevelMotion.TimeStep);
        if (_motion.State != MotionState.Stopped && target < _motion.Step)
        {
            Stop();
        }

        Prepare();
        Pause();
        var step = _motion.Step;
        while (step < target)
        {
            if (Advance(ref step) is { } stuck)
            {
                Show(step);
                Pause(stuck);
                throw new LevelEditException("stuck", stuck, "Stop puts everything back.");
            }
        }

        Show(step);
    }

    private string? Advance(ref long step)
    {
        _drives ??= _motors.GroupBy(pair => pair.Key.Mechanism!).ToDictionary(group => group.Key, group => new (MechanismJoint, double)[group.Count()]);
        var next = step + 1;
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
                return string.Create(CultureInfo.InvariantCulture, $"After {next * LevelMotion.TimeStep:0.###} s: {WhyStuck(mechanism)}");
            }
        }

        step = next;
        return null;
    }

    // From now on the motors count from where everything is.
    private void Rebase(long step)
    {
        foreach (var (joint, state) in _motors.ToList())
        {
            _motors[joint] = state with { From = joint.Mechanism!.ValueOf(joint.Used!), Since = step };
        }
    }

    private void Show(long step)
    {
        var joints = new Dictionary<StableId, JointState>(_plan.Joints.Count);
        foreach (var joint in _plan.Joints)
        {
            var state = _motors.GetValueOrDefault(joint);
            joints.Add(joint.Id, state with
            {
                Value = joint is { Used: { } used, Mechanism: { } mechanism } ? mechanism.ValueOf(used) : 0, Around = joint.Rule?.Around ?? 0
            });
        }

        _motion.Show(step, [.. _plan.Parts.Select(one => one.Link.Motion)], joints);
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

    public void SetSpeed(PlannedJoint joint, double? speed)
    {
        Require(joint);
        if (speed is { } wanted && !double.IsFinite(wanted))
        {
            throw new LevelEditException("out_of_range", "The speed is not a number.");
        }

        if (_motion.State == MotionState.Stopped)
        {
            Begin();
        }

        var own = speed is { } given ? MachinePlan.ToOwn(joint.Joint.Kind, given) : joint.Motor;
        _drives = null;
        if (own == null)
        {
            _motors.Remove(joint);
        }
        else if (!_motors.TryGetValue(joint, out var before) || before.Speed != own || before.IsSet != speed.HasValue)
        {
            _motors[joint] = new JointState(0, From: joint.Mechanism!.ValueOf(joint.Used!), Since: _motion.Step, Speed: own, IsSet: speed.HasValue);
        }

        Show(_motion.Step);
    }

    public MoveResult Drive(PlannedJoint joint, double value)
    {
        Require(joint);
        if (!double.IsFinite(value))
        {
            throw new LevelEditException("out_of_range", "The value is not a number.");
        }

        TakeInHand();
        var mechanism = joint.Mechanism!;
        var arrived = mechanism.MoveTo([(joint.Used!, joint.Joint.Kind == JointKind.Slider ? value : value * Math.PI / 180)]);
        return Released(arrived ? null : WhyStuck(mechanism, joint));
    }

    public MoveResult Drag(Entity entity, Layer.Mathematics.Vector3 point, Layer.Mathematics.Vector3 target)
    {
        if (_motion.State == MotionState.Stopped)
        {
            Begin();
        }

        if (_motion.PartOf(entity) is not { } part)
        {
            return new MoveResult(false, $"{_document.NameOf(entity)} does not move, because no joint moves it.");
        }

        TakeInHand();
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

    private void TakeInHand()
    {
        if (_motion.State == MotionState.Stopped)
        {
            Begin();
        }

        Pause();
    }

    private MoveResult Released(string? reason)
    {
        Rebase(_motion.Step);
        Show(_motion.Step);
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
