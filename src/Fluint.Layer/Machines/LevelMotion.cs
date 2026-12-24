//
// LevelMotion.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;

namespace Fluint.Layer.Machines;

public enum MotionState
{
    /// <summary>Everything is where the level says.</summary>
    Stopped,

    /// <summary>Time goes on.</summary>
    Playing,

    /// <summary>The parts are where the machine or a person has moved them, and time stands still.</summary>
    Paused
}

/// <summary>A part that moves: one object, or a group with all that is in it.</summary>
/// <param name="Id">Of the object or the group.</param>
/// <param name="Objects">Everything with a place of its own that moves with it.</param>
public sealed record MovingPart(StableId Id, IReadOnlyList<Entity> Objects)
{
    /// <summary>From where it is in the level to where it is now.</summary>
    public RigidMotion Motion
    {
        get;
        internal set;
    } = RigidMotion.None;
}

/// <summary>What a joint does at the moment. All in radians, metres and steps, in the direction of the joint's axis.</summary>
/// <param name="Value">How far it has turned or moved since the machine stood still. A hinge keeps counting after a whole turn.</param>
/// <param name="Around">For gears and cables: how far the line between the two has turned, which also keeps counting.</param>
/// <param name="From">For a motor: the value when it got its speed.</param>
/// <param name="Since">For a motor: the step when it got its speed. Its value is calculated from there, so that no errors add up.</param>
/// <param name="Speed">For a motor: per second. Null without a motor.</param>
/// <param name="IsSet">The speed was set from outside and not by the level. See <see cref="IMachines.SetSpeed" />.</param>
public readonly record struct JointState(double Value, double Around = 0, double From = 0, long Since = 0, double? Speed = null, bool IsSet = false);

/// <summary>
///     Where the moving parts of a level are while its machines run. It is not part of the level: never saved, never undone, and it does not
///     mark the level as changed. <see cref="LevelDocument.PoseOf" /> always tells where something is at rest, and
///     <see cref="PoseOf" /> where it is now.
/// </summary>
/// <remarks>It is plain data, so a machine goes on when the module that runs it is replaced. Whoever runs the level changes it, everyone else only reads it. A part needs no joint to be in it.</remarks>
public sealed class LevelMotion
{
    /// <summary>The time from one step to the next in seconds. It never depends on the computer or on how fast pictures are drawn.</summary>
    public const double TimeStep = 1.0 / 120;

    private readonly Dictionary<Entity, MovingPart> _partOf = [];

    internal LevelMotion()
    {
    }

    public MotionState State
    {
        get;
        private set;
    }

    /// <summary>How many steps have gone by since the machine stood still.</summary>
    public long Step
    {
        get;
        private set;
    }

    /// <summary>The time on the machine's own clock, in seconds.</summary>
    public double Time => Step * TimeStep;

    /// <summary>Goes up when a part has moved. Whoever draws compares this.</summary>
    public long Version
    {
        get;
        private set;
    }

    /// <summary>Goes up when other parts than before move, or none any more.</summary>
    public long PartsVersion
    {
        get;
        private set;
    }

    /// <summary>All parts that move, whether or not they do so at the moment. None while the machines are stopped.</summary>
    public IReadOnlyList<MovingPart> Parts
    {
        get;
        private set;
    } = [];

    /// <summary>By joint. Empty while the machines are stopped.</summary>
    public IReadOnlyDictionary<StableId, JointState> Joints
    {
        get;
        private set;
    } = new Dictionary<StableId, JointState>();

    /// <summary>Why the machines were paused or stopped by themselves, as a sentence, or null.</summary>
    public string? Message
    {
        get;
        private set;
    }

    /// <summary>The part that an object moves with, or null.</summary>
    public MovingPart? PartOf(Entity entity)
    {
        return _partOf.GetValueOrDefault(entity);
    }

    /// <summary>Where an object is now, when its place in the level is this one.</summary>
    public Pose PoseOf(Entity entity, Pose atRest)
    {
        return _partOf.TryGetValue(entity, out var part) ? part.Motion.Moved(atRest) : atRest;
    }

    /// <summary>Begins with all parts where they are in the level.</summary>
    public void Begin(IReadOnlyList<MovingPart> parts)
    {
        _partOf.Clear();
        foreach (var part in parts)
        {
            foreach (var entity in part.Objects)
            {
                _partOf[entity] = part;
            }
        }

        (Parts, Joints, Step, State, Message) = (parts, new Dictionary<StableId, JointState>(), 0, MotionState.Paused, null);
        Version++;
        PartsVersion++;
    }

    /// <summary>Says where everything is after some steps.</summary>
    /// <param name="step">See <see cref="Step" />.</param>
    /// <param name="motions">For each of <see cref="Parts" />.</param>
    /// <param name="joints">See <see cref="Joints" />.</param>
    public void Show(long step, IReadOnlyList<RigidMotion> motions, IReadOnlyDictionary<StableId, JointState> joints)
    {
        for (var i = 0; i < Parts.Count; i++)
        {
            Parts[i].Motion = motions[i];
        }

        (Step, Joints) = (step, joints);
        Version++;
    }

    /// <summary>Lets time go on or stand still.</summary>
    /// <param name="playing">Whether it goes on.</param>
    /// <param name="message">See <see cref="Message" />.</param>
    public void Continue(bool playing, string? message = null)
    {
        (State, Message) = (playing ? MotionState.Playing : MotionState.Paused, message);
    }

    /// <summary>Puts everything back to where it is in the level.</summary>
    /// <param name="message">See <see cref="Message" />.</param>
    public void End(string? message = null)
    {
        Message = message;
        if (State == MotionState.Stopped)
        {
            return;
        }

        _partOf.Clear();
        (Parts, Joints, Step, State) = ([], new Dictionary<StableId, JointState>(), 0, MotionState.Stopped);
        Version++;
        PartsVersion++;
    }
}
