//
// MachineTouches.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using BepuPhysics;
using BepuPhysics.Collidables;
using BepuPhysics.CollisionDetection;
using BepuPhysics.Constraints;
using BepuUtilities;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Bodies;

/// <summary>Where loose things touch parts of machines that feel their weight. There the machines find out how hard both push, and not the library.</summary>
/// <remarks>
///     <para>
///         For the library such a part is something that nothing can stop, because it does not know its joints. So it only finds the points where they touch. In each
///         part of a step those go to <see cref="IMachines.StepTogether" />, which knows both sides, and the things get the speeds that come back.
///     </para>
///     <para>
///         What the things touch goes along, as far as a few things away: a crate between a machine and a wall has to feel both at once, or the machine would be
///         stronger than it is.
///     </para>
/// </remarks>
internal sealed class MachineTouches(Func<Touching, string?> stepTogether)
{
    // Further away than this, a stack is left to the library. It feels the machine one part of a step later.
    private const int MostThings = 12;

    private const double Part = LevelMotion.TimeStep / LevelMotion.PartsOfStep;

    private readonly List<MovingPart?> _partOf = [];
    private readonly Dictionary<int, IReadOnlyList<RoundForm>> _roundOf = [];
    private readonly Dictionary<int, ConstraintHandle> _touched = [];
    private readonly HashSet<int> _together = [];
    private readonly List<(int A, int B)> _neighbours = [];
    private readonly List<Contact> _contacts = [];
    private readonly Dictionary<(ulong Pair, int Feature), Double3> _pushes = [];
    private readonly List<(BodyHandle Handle, Vector3 Speed, Vector3 Turning)> _things = [];

    // How fast each of them is at the beginning of a part of a step, before the library makes it.
    private readonly List<BodyVelocity> _before = [];
    private readonly Dictionary<int, int> _numberOf = [];
    private readonly Dictionary<int, (Vector3 Speed, Vector3 Turning)> _pushed = [];
    private readonly List<int> _byIndex = [];
    private readonly Touching _touching = new();
    private Simulation _simulation = null!;
    private bool _isWanted;

    /// <summary>A point as it was at the beginning of the step.</summary>
    private struct Contact
    {
        public (ulong Pair, int Feature) Key;
        public BodyHandle Thing;
        public CollidableReference Other;

        /// <summary>The part of a free machine that touches something, instead of a thing.</summary>
        public MovingPart? Own;

        /// <summary>What is round there: the own part, or that of the machine that a thing touches.</summary>
        public RoundShape Round;

        public bool IsEdge;
        public Double3 At, Normal;
        public double Gap, Friction, Bounciness, Rolling;

        // The same point as each side sees it, to know how far they have come since then.
        public Vector3 OnThing, OnOther;
        public Double3 OnPart;

        /// <summary>The place on <see cref="Own" /> as it is at rest.</summary>
        public Double3 OnOwn;
    }

    /// <summary>Why the machines cannot go on, or null.</summary>
    public string? Stuck
    {
        get;
        private set;
    }

    public void Use(Simulation simulation)
    {
        _simulation = simulation;
        simulation.Timestepper.CollisionsDetected += (_, _) => Gather();
        simulation.Solver.SubstepEnded += Exchange;
    }

    /// <param name="handle">The body.</param>
    /// <param name="part">What it is.</param>
    /// <param name="rounds">What of it is round, where it is at rest.</param>
    public void Add(BodyHandle handle, MovingPart part, IReadOnlyList<RoundForm> rounds)
    {
        if (rounds.Count > 0)
        {
            _roundOf[handle.Value] = rounds;
        }

        while (_partOf.Count <= handle.Value)
        {
            _partOf.Add(null);
        }

        _partOf[handle.Value] = part;
    }

    /// <summary>A body goes away, and its number can be given to another one.</summary>
    public void Remove(BodyHandle handle)
    {
        if (_touched.Remove(handle.Value, out var constraint))
        {
            _simulation.Solver.Remove(constraint);
        }

        _together.Remove(handle.Value);
        _pushed.Remove(handle.Value);
        _roundOf.Remove(handle.Value);
        if (handle.Value < _partOf.Count)
        {
            _partOf[handle.Value] = null;
        }
    }

    private MovingPart? HeavyPart(CollidableReference one)
    {
        return one.Mobility == CollidableMobility.Kinematic && one.BodyHandle.Value < _partOf.Count && _partOf[one.BodyHandle.Value] is { FeelsWeight: true, IsAsleep: false } part ? part : null;
    }

    private MovingPart? FreePart(CollidableReference one)
    {
        return HeavyPart(one) is { IsFree: true } part ? part : null;
    }

    /// <summary>Whether two that the library does not move itself can touch: something that belongs to a free machine and something that does not belong to the same.</summary>
    public bool CanTouch(CollidableReference a, CollidableReference b)
    {
        var (one, other) = (FreePart(a), FreePart(b));
        return (one != null || other != null) && (HeavyPart(a) ?? PartOf(a)) is var first && (HeavyPart(b) ?? PartOf(b)) is var second && (first == null || second == null || first.Machine != second.Machine);
    }

    /// <summary>The part of a machine that a body is, or null.</summary>
    public MovingPart? PartOf(CollidableReference one)
    {
        return one.Mobility == CollidableMobility.Kinematic && one.BodyHandle.Value < _partOf.Count ? _partOf[one.BodyHandle.Value] : null;
    }

    /// <summary>Whether a thing touches a machine, or something else that does.</summary>
    public bool Has(BodyHandle thing)
    {
        return _touched.ContainsKey(thing.Value);
    }

    /// <summary>Called before each step.</summary>
    /// <param name="isWanted">Whether there is a machine that feels its weight.</param>
    public void Begin(bool isWanted)
    {
        (_isWanted, Stuck) = (isWanted, null);
        _contacts.Clear();
        _neighbours.Clear();
    }

    // ---------------------------------------------------------------------------------------------------------
    // Finding out what touches
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Whether a pair is one that the library should leave alone.</summary>
    public bool Handles(CollidablePair pair)
    {
        return _isWanted && (HeavyPart(pair.A) != null || HeavyPart(pair.B) != null || (IsTogether(pair.A) && IsTogether(pair.B)));
    }

    // What stands still, or goes as an exact motor says, gives way to nobody and needs no company.
    private bool IsTogether(CollidableReference one)
    {
        return one.Mobility != CollidableMobility.Dynamic || _together.Contains(one.BodyHandle.Value);
    }

    public void Meet<TManifold>(CollidablePair pair, ref TManifold manifold, bool isOurs, float friction, float bounciness, float rolling) where TManifold : unmanaged, IContactManifold<TManifold>
    {
        if (!_isWanted || manifold.Count == 0)
        {
            return;
        }

        if (pair is { A.Mobility: CollidableMobility.Dynamic, B.Mobility: CollidableMobility.Dynamic })
        {
            _neighbours.Add((pair.A.BodyHandle.Value, pair.B.BodyHandle.Value));
        }

        if (!isOurs)
        {
            return;
        }

        if (pair.A.Mobility != CollidableMobility.Dynamic && pair.B.Mobility != CollidableMobility.Dynamic)
        {
            MeetOwn(pair, ref manifold, friction, bounciness, rolling);
            return;
        }

        var isFirst = pair.A.Mobility == CollidableMobility.Dynamic;
        var (thing, other) = isFirst ? (pair.A, pair.B) : (pair.B, pair.A);
        var from = PoseOf(pair.A).Position;
        var (own, others) = (PoseOf(thing), PoseOf(other));
        for (var i = 0; i < manifold.Count; i++)
        {
            manifold.GetContact(i, out var offset, out var normal, out var depth, out var feature);
            var at = from + offset;
            _contacts.Add(new Contact
            {
                Key = (((ulong)pair.A.Packed << 32) | pair.B.Packed, feature), Thing = thing.BodyHandle, Other = other, At = at.ToDouble(), Normal = (isFirst ? normal : -normal).ToDouble().Normalized(),
                Gap = -depth, Friction = friction, Bounciness = bounciness,
                OnThing = Vector3.Transform(at - own.Position, Quaternion.Conjugate(own.Orientation)), OnOther = Vector3.Transform(at - others.Position, Quaternion.Conjugate(others.Orientation)),
                OnPart = HeavyPart(other) is { } part ? part.Before.Back(at.ToDouble()) : default, Round = HeavyPart(other) is { } round ? RoundAt(other, round.Before.Back(at.ToDouble()), depth) : default
            });
        }
    }

    // A part of a free machine and something that no library has to move.
    private void MeetOwn<TManifold>(CollidablePair pair, ref TManifold manifold, float friction, float bounciness, float rolling) where TManifold : unmanaged, IContactManifold<TManifold>
    {
        var isFirst = FreePart(pair.A) != null;
        var (own, other) = isFirst ? (pair.A, pair.B) : (pair.B, pair.A);
        var part = FreePart(own)!;
        var from = PoseOf(pair.A).Position;
        for (var i = 0; i < manifold.Count; i++)
        {
            manifold.GetContact(i, out var offset, out var direction, out var depth, out var feature);
            var normal = (isFirst ? direction : -direction).ToDouble().Normalized();
            // The library gives the place on the first of the two.
            var at = (from + offset).ToDouble() - normal * (isFirst ? 0 : depth);
            var round = RoundAt(own, part.Before.Back(at), depth);
            var isEdge = round.Radius > 0 && !IsFlatAt(other, at - normal * -depth, normal);
            var onOwn = part.Before.Back(at);
            at = round.Radius > 0 ? round.Toward(part.Before, onOwn, -normal) : at;
            var place = at + normal * depth;
            _contacts.Add(new Contact
            {
                Key = (((ulong)pair.A.Packed << 32) | pair.B.Packed, feature), Own = part, Other = other, At = place, Normal = normal, Gap = -depth, Friction = friction, Bounciness = bounciness, Rolling = rolling, Round = round,
                IsEdge = isEdge, OnOwn = onOwn, OnPart = HeavyPart(other) is { } heavy ? heavy.Before.Back(place) : default
            });
        }
    }

    private RoundShape RoundAt(CollidableReference one, Double3 atRest, float depth)
    {
        const double nearly = 0.002;
        if (_roundOf.TryGetValue(one.BodyHandle.Value, out var rounds))
        {
            foreach (var round in rounds)
            {
                if (round.IsOnRim(atRest, nearly + Math.Abs(depth)))
                {
                    return round.Shape;
                }
            }
        }

        return default;
    }

    private bool IsFlatAt(CollidableReference one, Double3 at, Double3 normal)
    {
        var shape = one.Mobility == CollidableMobility.Static ? _simulation.Statics[one.StaticHandle].Shape : _simulation.Bodies[one.BodyHandle].Collidable.Shape;
        return Sides.IsFlatAt(_simulation.Shapes, shape, PoseOf(one), at.ToVector3().ToNumerics(), normal.ToVector3().ToNumerics());
    }

    private RigidPose PoseOf(CollidableReference one)
    {
        return one.Mobility == CollidableMobility.Static ? _simulation.Statics[one.StaticHandle].Pose : _simulation.Bodies[one.BodyHandle].Pose;
    }

    // After all touches of a step have been found and before anything moves.
    private void Gather()
    {
        if (_contacts.Count == 0 && _touched.Count == 0)
        {
            _together.Clear();
            return;
        }

        _things.Clear();
        _numberOf.Clear();
        foreach (var contact in _contacts)
        {
            if (contact.Own != null)
            {
                continue;
            }

            Number(contact.Thing);
            if (contact.Other.Mobility == CollidableMobility.Dynamic)
            {
                Number(contact.Other.BodyHandle);
            }
        }

        foreach (var (handle, constraint) in _touched.Where(pair => !_numberOf.ContainsKey(pair.Key)).OrderBy(pair => pair.Key).ToList())
        {
            _touched.Remove(handle);
            _simulation.Solver.Remove(constraint);
            _simulation.Bodies[new BodyHandle(handle)].Activity.SleepThreshold = World.Slow;
        }

        foreach (var (handle, _, _) in _things)
        {
            if (_touched.ContainsKey(handle.Value))
            {
                continue;
            }

            // Something that sleeps does not notice when a machine comes. And what nothing holds is moved by the library only after the last part of a step, so
            // it gets something that holds it with no force at all.
            _simulation.Awakener.AwakenBody(handle);
            _simulation.Bodies[handle].Activity.SleepThreshold = -1;
            _touched.Add(handle.Value, _simulation.Solver.Add(handle, new OneBodyLinearMotor { Settings = new MotorSettings(0, 1) }));
        }

        _before.Clear();
        foreach (var (handle, _, _) in _things)
        {
            _before.Add(_simulation.Bodies[handle].Velocity);
        }

        ChooseTogether();
        MapIndices();
    }

    private void Number(BodyHandle handle)
    {
        if (_numberOf.TryAdd(handle.Value, _things.Count))
        {
            var (speed, turning) = _pushed.GetValueOrDefault(handle.Value);
            _things.Add((handle, speed, turning));
        }
    }

    // For the next step: all that touch a machine, and then their neighbours, the nearest first.
    private void ChooseTogether()
    {
        _together.Clear();
        foreach (var contact in _contacts)
        {
            if (contact.Own == null && HeavyPart(contact.Other) != null)
            {
                _together.Add(contact.Thing.Value);
            }
        }

        var found = new List<int>();
        do
        {
            found.Clear();
            foreach (var (a, b) in _neighbours)
            {
                if (_together.Contains(a) != _together.Contains(b))
                {
                    found.Add(_together.Contains(a) ? b : a);
                }
            }

            found.Sort();
            foreach (var handle in found)
            {
                if (_together.Count < MostThings)
                {
                    _together.Add(handle);
                }
            }
        } while (found.Count > 0 && _together.Count < MostThings);
    }

    // The library asks by its own numbers, which can change from step to step.
    private void MapIndices()
    {
        _byIndex.Clear();
        for (var i = 0; i < _things.Count; i++)
        {
            var index = _simulation.Bodies.HandleToLocation[_things[i].Handle.Value].Index;
            while (_byIndex.Count <= index)
            {
                _byIndex.Add(-1);
            }

            _byIndex[index] = i;
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Pushing
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Whether <see cref="Push" /> has anything to do.</summary>
    public bool IsPushing => _contacts.Count > 0;

    /// <summary>
    ///     Gives the things what the machines have pushed them with in the part of the step before, so that the library sees what else touches them as it will be.
    ///     <see cref="Exchange" /> takes it back when it knows better.
    /// </summary>
    public void Push(Vector<int> bodies, ref BodyVelocityWide speed)
    {
        for (var lane = 0; lane < Vector<int>.Count; lane++)
        {
            var index = bodies[lane];
            if (index < 0 || index >= _byIndex.Count || _byIndex[index] is not (>= 0 and var number))
            {
                continue;
            }

            var (_, faster, turning) = _things[number];
            if (faster == Vector3.Zero && turning == Vector3.Zero)
            {
                continue;
            }

            Vector3Wide.ReadSlot(ref speed.Linear, lane, out var linear);
            Vector3Wide.ReadSlot(ref speed.Angular, lane, out var angular);
            Vector3Wide.WriteSlot(linear + faster, lane, ref speed.Linear);
            Vector3Wide.WriteSlot(angular + turning, lane, ref speed.Angular);
        }
    }

    // At the end of each part of a step the library knows the speeds, and has not moved anything with them yet.
    private void Exchange(int part)
    {
        if (_contacts.Count == 0 || Stuck != null)
        {
            return;
        }

        _touching.Things.Clear();
        _touching.Points.Clear();
        for (var i = 0; i < _things.Count; i++)
        {
            var body = _simulation.Bodies[_things[i].Handle];
            body.ComputeInverseInertia(out var ease);
            _touching.Things.Add(new TouchingThing
            {
                Lightness = body.LocalInertia.InverseMass, Ease = new Inertia(ease.XX, ease.YY, ease.ZZ, ease.YX, ease.ZY, ease.ZX), Middle = body.Pose.Position.ToDouble(),
                Speed = (body.Velocity.Linear - _things[i].Speed).ToDouble(), Turning = (body.Velocity.Angular - _things[i].Turning).ToDouble(),
                SpeedBefore = _before[i].Linear.ToDouble(), TurningBefore = _before[i].Angular.ToDouble()
            });
        }

        foreach (ref var contact in CollectionsMarshal.AsSpan(_contacts))
        {
            _touching.Points.Add(contact.Own != null ? OwnPointOf(contact, part) : PointOf(contact, part));
        }

        var before = CollectionsMarshal.AsSpan(_touching.Things).ToArray();
        Stuck = stepTogether(_touching);
        for (var i = 0; i < _things.Count; i++)
        {
            var (handle, after) = (_things[i].Handle, _touching.Things[i]);
            _before[i] = new BodyVelocity(after.Speed.ToVector3().ToNumerics(), after.Turning.ToVector3().ToNumerics());
            _simulation.Bodies[handle].Velocity = _before[i];
            _things[i] = (handle, (after.Speed - before[i].Speed).ToVector3().ToNumerics(), (after.Turning - before[i].Turning).ToVector3().ToNumerics());
        }

        _pushed.Clear();
        foreach (var (handle, faster, turning) in _things)
        {
            _pushed[handle.Value] = (faster, turning);
        }

        _pushes.Clear();
        for (var i = 0; i < _contacts.Count; i++)
        {
            _pushes[_contacts[i].Key] = _touching.Points[i].Push;
        }
    }

    // Everything is known where it is at rest, so nothing adds up from one part of a step to the next.
    private TouchingPoint OwnPointOf(in Contact contact, int part)
    {
        var motion = part == 0 ? contact.Own!.Before : contact.Own!.Motion;
        var (other, speed, normal, heavy) = (contact.At, Double3.Zero, contact.Normal, HeavyPart(contact.Other));
        if (heavy != null)
        {
            other = (part == 0 ? heavy.Before : heavy.Motion).Moved(contact.OnPart);
        }
        else if (contact.Other.Mobility != CollidableMobility.Static)
        {
            var body = _simulation.Bodies[contact.Other.BodyHandle];
            speed = (body.Velocity.Linear + Vector3.Cross(body.Velocity.Angular, contact.At.ToVector3().ToNumerics() - body.Pose.Position)).ToDouble();
            other += speed * (part * Part);
        }

        Double3 at;
        if (contact.IsEdge)
        {
            (at, normal) = contact.Round.Over(motion, other);
        }
        else
        {
            at = contact.Round.Radius > 0 ? contact.Round.Toward(motion, contact.OnOwn, -normal) : motion.Moved(contact.OnOwn);
        }

        return new TouchingPoint
        {
            Thing = -1, Other = -1, Own = contact.Own, Part = heavy, Round = contact.Round, IsEdge = contact.IsEdge, Speed = speed, At = at, Normal = normal, Gap = Double3.Dot(at - other, normal),
            Friction = contact.Friction, Bounciness = contact.Bounciness, Rolling = contact.Rolling, Push = _pushes.GetValueOrDefault(contact.Key)
        };
    }

    private TouchingPoint PointOf(in Contact contact, int part)
    {
        var thing = _simulation.Bodies[contact.Thing].Pose;
        var at = (thing.Position + Vector3.Transform(contact.OnThing, thing.Orientation)).ToDouble();
        var (moved, speed) = (at - contact.At, Double3.Zero);
        var heavy = HeavyPart(contact.Other);
        if (heavy != null)
        {
            // Before the first part of a step it says where it would like to go.
            var motion = part == 0 ? heavy.Before : heavy.Motion;
            moved -= contact.Round.Radius > 0 ? contact.Round.Toward(motion, contact.OnPart, contact.Normal) - contact.Round.Toward(heavy.Before, contact.OnPart, contact.Normal)
                : motion.Moved(contact.OnPart) - contact.At;
        }
        else if (contact.Other.Mobility != CollidableMobility.Static)
        {
            var other = _simulation.Bodies[contact.Other.BodyHandle];
            if (contact.Other.Mobility == CollidableMobility.Dynamic)
            {
                moved -= (other.Pose.Position + Vector3.Transform(contact.OnOther, other.Pose.Orientation)).ToDouble() - contact.At;
            }
            else
            {
                speed = (other.Velocity.Linear + Vector3.Cross(other.Velocity.Angular, contact.At.ToVector3().ToNumerics() - other.Pose.Position)).ToDouble();
                moved -= speed * (part * Part);
            }
        }

        return new TouchingPoint
        {
            Thing = _numberOf[contact.Thing.Value], Other = contact.Other.Mobility == CollidableMobility.Dynamic ? _numberOf[contact.Other.BodyHandle.Value] : -1, Part = heavy,
            Speed = speed, At = at, Normal = contact.Normal, Gap = contact.Gap + Double3.Dot(moved, contact.Normal), Friction = contact.Friction, Bounciness = contact.Bounciness,
            Push = _pushes.GetValueOrDefault(contact.Key)
        };
    }
}
