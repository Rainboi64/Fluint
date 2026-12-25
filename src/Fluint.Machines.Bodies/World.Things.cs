//
// World.Things.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using BepuPhysics;
using BepuPhysics.Collidables;
using BepuPhysics.CollisionDetection;
using BepuUtilities;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Machines;
using Solid = Fluint.Layer.Levels.Geometry.Solid;

namespace Fluint.Machines.Bodies;

/// <summary>What changes while the level runs: things that scripts make, move, let fall and take away, and objects of the level that are gone or go their own way.</summary>
/// <remarks>
///     <para>
///         All that is known about it is in <see cref="LevelMotion" />. Before each step it is compared with what the library has, and only what is different is
///         changed there, so that a script can do that thousands of times.
///     </para>
///     <para>
///         What a script moves is nothing but a new place, maybe only every few steps. Loose things would be hit with many times the speed then. So it goes evenly
///         here, and is as far behind as the script needs from one place to the next.
///     </para>
/// </remarks>
internal sealed partial class World
{
    // What is moved less often than this makes a jump each time. In steps, a quarter of a second.
    private const long LongestBeat = 30;

    // What goes further than this in one step was not moved but put somewhere else, and hits nothing on the way. In metres.
    private const float Farthest = 2.5f;

    // As near as this to something that begins to move, a sleeping thing wakes up.
    private const float Beside = 0.05f;

    private const int MostProblems = 20;

    private readonly Func<Entity, StableId> _idOf;
    private readonly Func<Entity, IReadOnlyList<LevelPiece>> _piecesOf;

    // What of the level is not loose: its pieces, and what stands still of it.
    private readonly Dictionary<Entity, List<LevelPiece>> _others = [];
    private readonly List<Entity> _order = [];
    private readonly Dictionary<Entity, (ShapeUse Shapes, List<StaticHandle> Handles)> _fixed = [];
    private readonly Dictionary<StableId, LooseThing> _loose = [];
    private readonly Dictionary<int, Body> _falling = [];
    private readonly SortedDictionary<int, Standing> _standing = [];

    // What was taken out of the library, to make up for in it afterwards.
    private readonly HashSet<uint> _removed = [];
    private readonly List<Action> _adds = [];

    // How something moved that a script has let go. It flies on like that.
    private readonly Dictionary<Entity, (Vector3 At, BodyVelocity Velocity)> _letGoOf = [];
    private readonly Dictionary<int, (Vector3 At, BodyVelocity Velocity)> _letGo = [];
    private HashSet<Entity> _gone = [];
    private int _known;
    private long _partsVersion = -1;
    private long _step;

    /// <summary>What of the things does not work.</summary>
    public List<LooseProblem> Problems { get; } = [];

    /// <summary>How something that is moved from outside gets from one place to the next.</summary>
    /// <remarks>A script seldom moves something after a whole number of steps. So the time between two places is the mean of what it was until now, and nothing stops for a step in between.</remarks>
    private struct Pace(long version, long at)
    {
        private const int MostCounted = 100;

        private long _at = at;
        private int _count;
        private double _beat, _due;

        public long Version = version;

        /// <summary>Whether it is still on the way.</summary>
        public bool IsGoing
        {
            get;
            private set;
        }

        /// <summary>What part of the rest of the way it goes in this step, or null when it is there.</summary>
        public float? Next(long version, long now)
        {
            if (version != Version)
            {
                var since = now - _at;
                if (since is <= 0 or > LongestBeat)
                {
                    (_beat, _count) = (1, 0);
                }
                else if (_count > 0 && Math.Abs(since - _beat) <= 1)
                {
                    _count = Math.Min(_count + 1, MostCounted);
                    _beat += (since - _beat) / _count;
                }
                else
                {
                    (_beat, _count) = (since, 1);
                }

                (Version, _at) = (version, now);
                _due = Math.Min(IsGoing ? Math.Max(_due, now) : now, now + 1) + _beat;
                IsGoing = true;
            }

            if (!IsGoing)
            {
                return null;
            }

            var left = _due - now;
            IsGoing = left > 1.0001;
            return IsGoing ? (float)(1 / left) : 1;
        }
    }

    /// <summary>A thing that does not give way.</summary>
    private sealed class Standing(StageThing thing, ShapeUse shapes)
    {
        public StageThing Thing = thing;
        public ShapeUse Shapes => shapes;

        /// <summary>Its shapes, and where each is as the thing sees it.</summary>
        public readonly List<(TypedIndex Shape, RigidPose At)> Forms = [];

        public MaterialMatter Matter = MaterialMatter.Usual;

        /// <summary>One for each shape: the first as long as it has never moved, the second afterwards.</summary>
        public readonly List<StaticHandle> Fixed = [];

        public readonly List<BodyHandle> Bodies = [];
        public Pace Pace;
        public bool WasMoving;
    }

    private void Follow()
    {
        if (_partsVersion != _motion.PartsVersion)
        {
            FollowObjects();
            FollowThings();
        }

        foreach (var standing in _standing.Values)
        {
            GoEvenly(standing);
        }

        foreach (var push in _motion.Pushes)
        {
            var body = push.What.Object.IsNone ? _falling.GetValueOrDefault(push.What.Thing) : _bodies.Find(one => one.Part?.Id == push.What.Object);
            if (body != null)
            {
                _simulation.Awakener.AwakenBody(body.Handle);
                ref var velocity = ref _simulation.Bodies[body.Handle].Velocity;
                (velocity.Linear, velocity.Angular) = (velocity.Linear + push.Speed.ToNumerics(), velocity.Angular + push.Turning.ToNumerics());
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Objects of the level
    // ---------------------------------------------------------------------------------------------------------

    private void FollowObjects()
    {
        var changed = new HashSet<MovingPart>();
        if (_gone.Count > 0 || _motion.Covered.Count > 0)
        {
            var before = _gone;
            _gone = _motion.Replaced();
            foreach (var entity in before.Except(_gone).Concat(_gone.Except(before)).ToList())
            {
                var copies = changed.Count;
                changed.UnionWith(_motion.CopiesOf(entity));
                if (_motion.PartOf(entity) is { } part)
                {
                    changed.Add(part);
                }
                else if (changed.Count > copies)
                {
                    // Each of a repeat falls by itself.
                }
                else if (_gone.Contains(entity))
                {
                    RemoveFixed(entity);
                }
                else if (_others.ContainsKey(entity))
                {
                    _adds.Add(() => AddFixed(entity));
                }
            }
        }

        // A script has moved them for the first time.
        var fresh = _motion.Parts.Skip(_known).Where(part => !part.IsLoose).ToHashSet();
        _known = _motion.Parts.Count;
        foreach (var part in fresh)
        {
            foreach (var entity in part.Objects)
            {
                RemoveFixed(entity);
            }
        }

        changed.UnionWith(fresh);
        foreach (var part in changed)
        {
            if (part.IsLoose)
            {
                if (_bodies.Find(body => body.Part == part) is { } body)
                {
                    Remove(body);
                }

                _adds.Add(() => AddLoose(part));
                continue;
            }

            foreach (var driven in _driven.FindAll(driven => driven.Part == part))
            {
                Remove(driven);
            }

            _adds.Add(() => AddDriven(part, fresh.Contains(part)));
        }
    }

    private void RemoveFixed(Entity entity)
    {
        if (_fixed.Remove(entity, out var known))
        {
            known.Handles.ForEach(Remove);
            _shapes.Release(known.Shapes);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Things
    // ---------------------------------------------------------------------------------------------------------

    private void FollowThings()
    {
        _partsVersion = _motion.PartsVersion;
        var (pieces, there) = (new SortedDictionary<int, List<StageThing>>(), new HashSet<int>());
        foreach (var thing in _motion.Things)
        {
            if (thing.IsOnlyLook)
            {
                continue;
            }

            if (thing.FallsWith is { } with)
            {
                if (!pieces.TryGetValue(with, out var things))
                {
                    pieces.Add(with, things = []);
                }

                things.Add(thing);
                continue;
            }

            there.Add(thing.Number);
            if (_standing.TryGetValue(thing.Number, out var known))
            {
                if (ReferenceEquals(known.Thing, thing))
                {
                    continue;
                }

                if (HaveSameForm(known.Thing, thing))
                {
                    TakeOver(known, thing);
                    continue;
                }

                Remove(known);
            }

            _adds.Add(() => Add(thing));
        }

        foreach (var (_, gone) in _standing.Where(pair => !there.Contains(pair.Key)).ToList())
        {
            Remove(gone);
        }

        foreach (var (number, body) in _falling.OrderBy(pair => pair.Key).ToList())
        {
            if (!pieces.TryGetValue(number, out var things) || !TakeOver(body, things))
            {
                Remove(body);
            }
        }

        foreach (var (number, things) in pieces)
        {
            if (!_falling.ContainsKey(number))
            {
                _adds.Add(() => AddLoose(number, things));
            }
        }

        // The numbers of what is gone can be given again, and nothing must be left that is about the old ones.
        _book.Forget(_removed);
        _removed.Clear();
        foreach (var add in _adds)
        {
            add();
        }

        _adds.Clear();
        _letGo.Clear();
        _letGoOf.Clear();
    }

    // A thing that only has another colour goes on as it is.
    private static bool HaveSameForm(StageThing one, StageThing other)
    {
        if (one.Pieces == other.Pieces)
        {
            return true;
        }

        if (one.Pieces.Length != other.Pieces.Length)
        {
            return false;
        }

        for (var i = 0; i < one.Pieces.Length; i++)
        {
            var (a, b) = (one.Pieces[i], other.Pieces[i]);
            if (a.Pose != b.Pose || a.IsHidden != b.IsHidden || a.Role?.ClassName != b.Role?.ClassName || (a.Box is { } box ? b.Box is not { } own || own.Size != box.Size : b.Box != null || !HaveSameForm(a.Solid, b.Solid)))
            {
                return false;
            }
        }

        return true;
    }

    // Another material makes another block of the same corners.
    private static bool HaveSameForm(Solid? one, Solid? other)
    {
        return ReferenceEquals(one, other) || (one != null && other != null && one.Vertices == other.Vertices && one.Faces.Length == other.Faces.Length);
    }

    private void TakeOver(Standing known, StageThing thing)
    {
        // It counts its moves anew.
        known.Pace.Version += thing.Version - known.Thing.Version + (known.Thing.Pose != thing.Pose ? -1 : 0);
        known.Thing = thing;
        known.Matter = MatterOf(TouchableOf(thing));
        var who = _book.NumberOf(MotionId.Of(thing.Number));
        known.Fixed.ForEach(handle => Put(_book.Fixed, handle.Value, known.Matter, who));
        known.Bodies.ForEach(handle => Put(_book.Bodies, handle.Value, known.Matter, who));
    }

    private bool TakeOver(Body body, List<StageThing> things)
    {
        if (body.Things.Count != things.Count)
        {
            return false;
        }

        for (var i = 0; i < things.Count; i++)
        {
            // One that weighs something else now is another one.
            var (before, now) = (body.Things[i].Thing, things[i]);
            if (!ReferenceEquals(before, now) && (before.Number != now.Number || !HaveSameForm(before, now) || Math.Abs(WeightOf(before) - WeightOf(now)) > 1e-9 * WeightOf(before)))
            {
                return false;
            }
        }

        body.Things = [.. body.Things.Select((one, i) => (things[i], one.From))];
        return true;

        double WeightOf(StageThing thing)
        {
            return TouchableOf(thing).Sum(piece => _matter.MassOf(piece).Kilograms);
        }
    }

    private List<LevelPiece> TouchableOf(StageThing thing)
    {
        return [.. thing.Pieces.Where(piece => !piece.IsHidden && _matter.IsThere(piece))];
    }

    // As in a group, the heaviest piece says how the whole slides and bounces.
    private MaterialMatter MatterOf(List<LevelPiece> pieces)
    {
        return pieces.Count == 0 ? MaterialMatter.Usual : _matter.Of(pieces.Count == 1 ? pieces[0] : pieces.MaxBy(piece => _matter.MassOf(piece).Kilograms)!);
    }

    private void Add(StageThing thing)
    {
        var use = new ShapeUse();
        var standing = new Standing(thing, use) { Pace = new Pace(thing.Version, _step) };
        _standing.Add(thing.Number, standing);
        var pieces = TouchableOf(thing);
        if (pieces.Count == 0)
        {
            return;
        }

        standing.Matter = MatterOf(pieces);
        var (children, open) = (new List<(TypedIndex Shape, RigidPose At)>(), new List<(LevelPiece, Pose)>());
        foreach (var piece in pieces)
        {
            var shapes = ShapesOf(piece, true, use);
            if (shapes.Count == 0)
            {
                open.Add((piece, piece.Pose));
            }

            children.AddRange(shapes.Select(shape => (shape.Shape, new RigidPose(ToNumerics(piece.Pose.ToWorld(shape.Middle.ToDouble())), ToNumerics(piece.Pose.Rotation)))));
        }

        // Most are one block, and the library is quickest with that.
        if (children.Count > 0)
        {
            standing.Forms.Add(children.Count == 1 ? children[0] : (CompoundOf(children, use), RigidPose.Identity));
        }

        if (open.Count > 0 && SurfaceOf(open, default, use) is { } surface)
        {
            standing.Forms.Add((surface, RigidPose.Identity));
        }

        var who = _book.NumberOf(MotionId.Of(thing.Number));
        foreach (var (shape, at) in standing.Forms)
        {
            var handle = _simulation.Statics.Add(new StaticDescription(PlaceOf(thing.Pose, at), shape));
            standing.Fixed.Add(handle);
            Put(_book.Fixed, handle.Value, standing.Matter, who);
            _book.Fresh.Add(_simulation.Statics[handle].CollidableReference.Packed);
        }
    }

    private void AddLoose(int number, List<StageThing> things)
    {
        var first = things[0];
        var own = things.ConvertAll(thing => (Thing: thing, From: thing == first ? Pose.Identity : first.Pose.ToLocal(thing.Pose)));
        var pieces = own.SelectMany(one => TouchableOf(one.Thing).Select(piece => one.Thing == first ? piece : piece with { Pose = one.From.ToWorld(piece.Pose) })).ToList();
        if (!pieces.Exists(piece => _forms.Of(piece).HasInside))
        {
            Problem("no_volume", $"{first.Name} is loose, but it has no shape with an inside that could fall. It stands still.");
            things.ForEach(Add);
            return;
        }

        if (pieces.Exists(piece => _forms.Of(piece).IsRough))
        {
            Problem("rough_shape", $"{first.Name} is too jagged to be calculated exactly. It collides as if its dents were filled in.");
        }

        var turn = first.Pose.Rotation;
        var motion = new RigidMotion(turn.X, turn.Y, turn.Z, turn.W, first.Pose.Position);
        var body = AddLoose(null, number, MotionId.Of(number), pieces, motion, SpeedOf);
        body.Things = own;
        _falling.Add(number, body);
        _book.Fresh.Add(_simulation.Bodies[body.Handle].CollidableReference.Packed);

        (Double3, Double3) SpeedOf(Double3 at)
        {
            // Its own speed, or that of what a script has moved until now.
            var (from, speed, turning) = (first.Pose.Position.ToNumerics(), first.Speed.ToNumerics(), first.Turning.ToNumerics());
            if (speed == default && turning == default && (_letGo.TryGetValue(first.Number, out var before) || (first.Owner is { } owner && _letGoOf.TryGetValue(owner, out before))))
            {
                (from, speed, turning) = (before.At, before.Velocity.Linear, before.Velocity.Angular);
            }

            return ((speed + Vector3.Cross(turning, ToNumerics(at) - from)).ToDouble(), turning.ToDouble());
        }
    }

    private void Problem(string code, string message)
    {
        if (Problems.Count < MostProblems && !Problems.Exists(known => known.Message == message))
        {
            Problems.Add(new LooseProblem(code, message, StableId.None));
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Moving
    // ---------------------------------------------------------------------------------------------------------

    private void GoEvenly(Standing standing)
    {
        if (standing.Pace.Version == standing.Thing.Version && !standing.Pace.IsGoing && !standing.WasMoving)
        {
            return;
        }

        if (standing.Fixed.Count > 0)
        {
            // It was thought to stand still for ever.
            var who = _book.NumberOf(MotionId.Of(standing.Thing.Number));
            for (var i = 0; i < standing.Fixed.Count; i++)
            {
                var pose = _simulation.Statics[standing.Fixed[i]].Pose;
                Remove(standing.Fixed[i]);
                var handle = _simulation.Bodies.Add(BodyDescription.CreateKinematic(pose, new CollidableDescription(standing.Forms[i].Shape), new BodyActivityDescription(Slow)));
                standing.Bodies.Add(handle);
                Put(_book.Bodies, handle.Value, standing.Matter, who);
                _book.Fresh.Add(_simulation.Bodies[handle].CollidableReference.Packed);
            }

            standing.Fixed.Clear();
            _book.Forget(_removed);
            _removed.Clear();
            standing.Bodies.ForEach(handle => _book.Fresh.Add(_simulation.Bodies[handle].CollidableReference.Packed));
        }

        var next = standing.Pace.Next(standing.Thing.Version, _step);
        for (var i = 0; i < standing.Bodies.Count; i++)
        {
            Go(standing.Bodies[i], PlaceOf(standing.Thing.Pose, standing.Forms[i].At), next, standing.WasMoving);
        }

        standing.WasMoving = next != null;
    }

    private void GoEvenly(Driven driven)
    {
        var next = driven.Pace.Next(driven.Part.Version, _step);
        if (next == null && !driven.WasMoving)
        {
            return;
        }

        Go(driven.Handle, PoseOf(driven.Part.Motion, driven.Middle, driven.AtRest), next, driven.WasMoving);
        driven.WasMoving = next != null;
    }

    /// <param name="handle">Which body.</param>
    /// <param name="to">Where it has to come in the end.</param>
    /// <param name="next">What part of the way it goes in this step. Null when it has arrived.</param>
    /// <param name="wasMoving">Whether it has moved in the step before.</param>
    private void Go(BodyHandle handle, in RigidPose to, float? next, bool wasMoving)
    {
        var body = _simulation.Bodies[handle];
        if (!wasMoving)
        {
            // What lies on it has gone to sleep and would not notice that it goes away.
            WakeAround(body.BoundingBox);
        }

        body.Awake = true;
        var part = next ?? 0;
        if (next == null || Vector3.Distance(body.Pose.Position, to.Position) * part > Farthest)
        {
            var isFar = next != null;
            (body.Pose, body.Velocity) = (to, default);
            body.UpdateBounds();
            if (isFar)
            {
                WakeAround(body.BoundingBox);
                _book.Fresh.Add(body.CollidableReference.Packed);
            }

            return;
        }

        var way = (to.Position - body.Pose.Position) * part;
        var turn = part >= 1 ? to.Orientation : Quaternion.Slerp(body.Pose.Orientation, to.Orientation, part);
        body.Velocity = new BodyVelocity(way / (float)LevelMotion.TimeStep, TurningOf(body.Pose.Orientation, turn));
    }

    private static RigidPose PlaceOf(Pose thing, in RigidPose at)
    {
        var turn = ToNumerics(thing.Rotation);
        return new RigidPose(thing.Position.ToNumerics() + Vector3.Transform(at.Position, turn), Quaternion.Normalize(turn * at.Orientation));
    }

    private void WakeAround(BoundingBox box)
    {
        var found = new Found([]);
        _simulation.BroadPhase.GetOverlaps(box.Min - new Vector3(Beside), box.Max + new Vector3(Beside), _pool, ref found);
        foreach (var one in found.All)
        {
            if (one.Mobility == CollidableMobility.Dynamic)
            {
                _simulation.Awakener.AwakenBody(one.BodyHandle);
            }
            else if (_touches.PartOf(one) is { IsFree: true, IsAsleep: true } part)
            {
                WakeMachine(part.Machine);
            }
        }
    }

    // The library does this for loose things by itself when something that stands still goes away.
    private void WakeMachinesAround(BoundingBox box)
    {
        foreach (var driven in _driven)
        {
            if (driven.Part is { IsFree: true, IsAsleep: true } && _simulation.Bodies[driven.Handle].BoundingBox is var own && BoundingBox.Intersects(box.Min - new Vector3(Beside), box.Max + new Vector3(Beside), own.Min, own.Max))
            {
                WakeMachine(driven.Part.Machine);
            }
        }
    }

    private readonly struct Found(List<CollidableReference> all) : IBreakableForEach<CollidableReference>
    {
        public List<CollidableReference> All => all;

        public bool LoopBody(CollidableReference one)
        {
            all.Add(one);
            return true;
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Taking away
    // ---------------------------------------------------------------------------------------------------------

    private void Remove(StaticHandle handle)
    {
        WakeMachinesAround(_simulation.Statics[handle].BoundingBox);
        _removed.Add(_simulation.Statics[handle].CollidableReference.Packed);
        _simulation.Statics.Remove(handle);
    }

    private void Remove(BodyHandle handle)
    {
        // What sleeps on something that is moved from outside does not hang together with it for the library.
        WakeAround(_simulation.Bodies[handle].BoundingBox);
        _removed.Add(_simulation.Bodies[handle].CollidableReference.Packed);
        _touches.Remove(handle);
        _simulation.Bodies.Remove(handle);
    }

    private void Remove(Standing standing)
    {
        if (standing.Bodies.Count > 0)
        {
            var body = _simulation.Bodies[standing.Bodies[0]];
            var place = PlaceOf(Pose.Identity, standing.Forms[0].At);
            var origin = body.Pose.Position - Vector3.Transform(place.Position, body.Pose.Orientation * Quaternion.Conjugate(place.Orientation));
            _letGo[standing.Thing.Number] = (origin, new BodyVelocity(body.Velocity.Linear + Vector3.Cross(body.Velocity.Angular, origin - body.Pose.Position), body.Velocity.Angular));
        }

        standing.Fixed.ForEach(Remove);
        standing.Bodies.ForEach(Remove);
        _shapes.Release(standing.Shapes);
        _standing.Remove(standing.Thing.Number);
    }

    private void Remove(Driven driven)
    {
        var body = _simulation.Bodies[driven.Handle];
        foreach (var entity in driven.Part.Objects)
        {
            _letGoOf[entity] = (body.Pose.Position, body.Velocity);
        }

        Remove(driven.Handle);
        _shapes.Release(driven.Shapes);
        _driven.Remove(driven);
    }

    private void Remove(Body body)
    {
        if (_held?.Body == body)
        {
            LetGo();
        }

        Remove(body.Handle);
        _shapes.Release(body.Shapes);
        _byHandle[body.Handle.Value] = null;
        _bodies.Remove(body);
        _moved.Remove(body);
        _falling.Remove(body.Number);
    }
}
