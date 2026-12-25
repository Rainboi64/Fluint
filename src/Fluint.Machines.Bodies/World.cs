//
// World.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using BepuPhysics;
using BepuPhysics.Collidables;
using BepuPhysics.Constraints;
using BepuUtilities.Memory;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Materials;
using Fluint.Layer.Machines;
using Solid = Fluint.Layer.Levels.Geometry.Solid;

namespace Fluint.Machines.Bodies;

/// <summary>The loose things of one level in the collision library, with everything that they can hit.</summary>
/// <remarks>
///     It is made from where the parts are in <see cref="LevelMotion" />, whether that is at rest or in the middle of a run. So there is only one way in: the
///     first step, a changed wall and a replaced module all do the same. One thread calculates it, because the result of the library depends on how many there
///     are, and a level should not fall down differently on a computer with more cores.
/// </remarks>
internal sealed partial class World : IDisposable
{
    // Each step is calculated in four parts, with one round each. That holds a stack better than one part with four rounds.
    private const int Rounds = 1, Substeps = LevelMotion.PartsOfStep;

    // What has fallen this far below everything in the level will not hit anything any more.
    private const float Bottomless = 1000;

    private const int MostInSmallCompound = 8;

    // The library lets sleep what is slow. Two blocks that lie on each other's edges can tremble for minutes, too fast for that and without going anywhere. So
    // what has stayed in the same place for a second may be a little faster. The values are the squares of a speed, in m/s and turns in radians per second.
    public const float Slow = 0.01f;

    private const float SlowInPlace = 0.25f;

    private const int StepsInPlace = 120;

    // 2 mm, and half a degree as the cosine of half of it.
    private const float SamePlace = 0.002f * 0.002f, SameTurn = 0.99999f;

    private readonly BufferPool _pool = new();
    private readonly ContactBook _book = new();
    private readonly Simulation _simulation;
    private readonly ConvexParts _forms;
    private readonly IMatter _matter;
    private readonly MachineTouches _touches;
    private readonly ISolidTriangulator? _triangulator;
    private readonly Dictionary<Solid, List<Convex>> _shapes = [];
    private readonly List<Body> _bodies = [];

    // Which object or part a body or something fixed is, by the numbers of the library.
    private readonly List<StableId> _whoMoves = [], _whoStands = [];
    private readonly LevelMotion _motion;
    private readonly List<Body?> _byHandle = [];
    private readonly List<Body> _moved = [];
    private readonly List<Driven> _driven = [];
    private readonly float _lowest;
    private (Body Body, Vector3 Offset, Vector3 Target, ConstraintHandle Pull, ConstraintHandle Calm)? _held;
    private bool _isDisposed;

    /// <summary>A shape in the library, with its middle relative to the block's origin.</summary>
    private readonly record struct Convex(TypedIndex Shape, Vector3 Middle);

    private sealed record Body(MovingPart Part, BodyHandle Handle, Double3 Middle, Quaternion AtRest, float Mass)
    {
        /// <summary>It is in the list of those that have to be shown.</summary>
        public bool HasMoved;

        /// <summary>Where it was when it last went somewhere, and for how many steps it has been there.</summary>
        public RigidPose Place;

        public int InPlace;

        /// <summary>By ground, whether it is above it, and how high that was under it when it was last looked at.</summary>
        public (bool IsAbove, float Height)[] Under = [];
    }

    private sealed record Driven(MovingPart Part, BodyHandle Handle, Double3 Middle)
    {
        public bool WasMoving;
    }

    public World(LevelMotion motion, LoosePlan plan, ConvexParts forms, ISolidTriangulator? triangulator, IMatter matter, Func<Entity, StableId> idOf, Func<Entity, HeightField?> surfaceOf,
        Func<Touching, string?> stepTogether)
    {
        (_forms, _matter, _triangulator, _motion) = (forms, matter, triangulator, motion);
        _touches = new MachineTouches(stepTogether);
        _simulation = Simulation.Create(_pool, new Contacts(_book, _touches), new Falling(_touches), new SolveDescription(Rounds, Substeps));
        _touches.Use(_simulation);
        _simulation.Deterministic = true;
        try
        {
            var lowest = 0f;
            var driven = new List<(MovingPart Part, List<LevelPiece> Pieces)>();
            foreach (var (entity, piece) in plan.Others)
            {
                if (motion.PartOf(entity) is { IsLoose: false } part)
                {
                    if (driven.Count == 0 || driven[^1].Part != part)
                    {
                        driven.Add((part, []));
                    }

                    driven[^1].Pieces.Add(piece);
                }
                else
                {
                    AddFixed(piece, idOf(entity));
                    lowest = Math.Min(lowest, piece.Bounds()?.Min.Y ?? 0);
                }
            }

            foreach (var part in driven.GroupBy(one => one.Part))
            {
                AddDriven(part.Key, [.. part.SelectMany(one => one.Pieces)]);
            }

            var parts = motion.Parts.Where(part => part.IsLoose).ToDictionary(part => part.Id);
            foreach (var thing in plan.Things)
            {
                AddLoose(parts[thing.Id], thing);
            }

            _surfaceOf = surfaceOf;
            foreach (var (id, entity, material) in plan.Grounds)
            {
                _grounds.Add(new Ground(id, entity, matter.Of(material)));
                lowest = Math.Min(lowest, surfaceOf(entity)?.Bounds.Min.Y ?? 0);
            }

            FollowGrounds(true);
            _lowest = lowest - Bottomless;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    // The memory of the library is not known to the garbage collector. A level that is closed while it runs is not stopped by anybody.
    ~World()
    {
        Dispose();
    }

    public void Dispose()
    {
        if (!_isDisposed)
        {
            _isDisposed = true;
            _pool.Clear();
            GC.SuppressFinalize(this);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Building
    // ---------------------------------------------------------------------------------------------------------

    private void AddFixed(LevelPiece piece, StableId who)
    {
        var matter = _matter.Of(piece);
        if (ShapesOf(piece, true) is { Count: > 0 } shapes)
        {
            foreach (var shape in shapes)
            {
                Add(new RigidPose(ToNumerics(piece.Pose.ToWorld(shape.Middle.ToDouble())), ToNumerics(piece.Pose.Rotation)), shape.Shape);
            }
        }
        else if (SurfaceOf([(piece, piece.Pose)], default) is { } surface)
        {
            Add(RigidPose.Identity, surface);
        }

        void Add(RigidPose pose, TypedIndex shape)
        {
            var handle = _simulation.Statics.Add(new StaticDescription(pose, shape));
            Put(_book.Fixed, handle.Value, matter);
            Put(_whoStands, handle.Value, who);
        }
    }

    private void AddDriven(MovingPart part, List<LevelPiece> pieces)
    {
        var middle = pieces.Aggregate((LevelBounds?)null, (box, piece) => LevelBounds.Union(box, piece.Bounds()))!.Value.Center;
        var children = new List<(TypedIndex Shape, RigidPose Pose)>();
        var open = new List<(LevelPiece, Pose)>();
        foreach (var piece in pieces)
        {
            var shapes = ShapesOf(piece, true);
            if (shapes.Count == 0)
            {
                open.Add((piece, piece.Pose));
            }

            children.AddRange(shapes.Select(shape => (shape.Shape, new RigidPose(ToNumerics(piece.Pose.ToWorld(shape.Middle.ToDouble()) - middle), ToNumerics(piece.Pose.Rotation)))));
        }

        // Something jagged such as a gear is only its surface, and a surface cannot be in a compound. So it is a body of its own that goes along.
        if (children.Count > 0)
        {
            Add(CompoundOf(children));
        }

        if (open.Count > 0 && SurfaceOf(open, middle) is { } surface)
        {
            Add(surface);
        }

        void Add(TypedIndex shape)
        {
            var handle = _simulation.Bodies.Add(BodyDescription.CreateKinematic(PoseOf(part.Motion, middle, Quaternion.Identity), new CollidableDescription(shape), new BodyActivityDescription(Slow)));
            Put(_book.Bodies, handle.Value, _matter.Of(pieces[0]));
            Put(_whoMoves, handle.Value, part.Id);
            _driven.Add(new Driven(part, handle, middle));
            _touches.Add(handle, part);
        }
    }

    private void AddLoose(MovingPart part, LooseThing thing)
    {
        var found = new List<(TypedIndex Shape, RigidPose Pose)>();
        var (heaviest, matter, all) = (0.0, MaterialMatter.Usual, Mass.None);
        foreach (var piece in thing.Pieces)
        {
            found.AddRange(ShapesOf(piece, false).Select(shape => (shape.Shape, new RigidPose(ToNumerics(piece.Pose.ToWorld(shape.Middle.ToDouble())), ToNumerics(piece.Pose.Rotation)))));
            var mass = _matter.MassOf(piece);
            all += mass;
            if (mass.Kilograms > heaviest)
            {
                (heaviest, matter) = (mass.Kilograms, _matter.Of(piece));
            }
        }

        var kilograms = Math.Max((float)all.Kilograms, 1e-6f);
        Vector3 middle;
        Quaternion atRest;
        BepuUtilities.Symmetric3x3 ease;
        TypedIndex form;
        // A single block keeps its own axes. The library is quickest with that.
        if (found.Count == 1 && thing.Pieces.Count == 1 && Vector3.Distance(found[0].Pose.Position, ToNumerics(all.Middle)) < 1e-5f)
        {
            (form, (atRest, middle)) = (found[0].Shape, (found[0].Pose.Orientation, found[0].Pose.Position));
            ease = EaseOf(_matter.MassOf(thing.Pieces[0] with { Pose = Pose.Identity }), kilograms);
        }
        else
        {
            (middle, atRest) = (ToNumerics(all.Middle), Quaternion.Identity);
            ease = EaseOf(all, kilograms);
            form = CompoundOf([.. found.Select(one => (one.Shape, one.Pose with { Position = one.Pose.Position - middle }))]);
        }

        var inertia = new BodyInertia { InverseMass = 1 / kilograms, InverseInertiaTensor = ease };
        var description = BodyDescription.CreateDynamic(PoseOf(part.Motion, middle.ToDouble(), atRest), new BodyVelocity(part.Speed.ToVector3().ToNumerics(), part.Turning.ToVector3().ToNumerics()),
            inertia, new CollidableDescription(form), new BodyActivityDescription(Slow));
        var handle = _simulation.Bodies.Add(description);
        Put(_book.Bodies, handle.Value, matter);
        Put(_whoMoves, handle.Value, part.Id);
        var body = new Body(part, handle, middle.ToDouble(), atRest, kilograms);
        _bodies.Add(body);
        while (_byHandle.Count <= handle.Value)
        {
            _byHandle.Add(null);
        }

        _byHandle[handle.Value] = body;
    }

    // The inverse of the inertia.
    private static BepuUtilities.Symmetric3x3 EaseOf(in Mass mass, float kilograms)
    {
        var (own, all) = (mass.Inertia, mass.Kilograms);
        if (own.IsDiagonal)
        {
            return new BepuUtilities.Symmetric3x3 { XX = Of(own.XX), YY = Of(own.YY), ZZ = Of(own.ZZ) };
        }

        var ease = own.Inverse();
        return new BepuUtilities.Symmetric3x3 { XX = (float)ease.XX, YY = (float)ease.YY, ZZ = (float)ease.ZZ, YX = (float)ease.XY, ZY = (float)ease.YZ, ZX = (float)ease.ZX };

        // In the same order as the library does it for a box, so that a run is the same to the last digit as one with the library's own numbers.
        float Of(double inertia)
        {
            return 3 / (float)(inertia * 3 / all) * (1 / kilograms);
        }
    }

    private TypedIndex CompoundOf(List<(TypedIndex Shape, RigidPose Pose)> children)
    {
        _pool.Take<CompoundChild>(children.Count, out var buffer);
        for (var i = 0; i < children.Count; i++)
        {
            buffer[i] = new CompoundChild { ShapeIndex = children[i].Shape, LocalPose = children[i].Pose };
        }

        return children.Count <= MostInSmallCompound ? _simulation.Shapes.Add(new Compound(buffer)) : _simulation.Shapes.Add(new BigCompound(buffer, _simulation.Shapes, _pool));
    }

    // What stands still and is too jagged is not filled in: the exact surface costs little there.
    private List<Convex> ShapesOf(LevelPiece piece, bool isFixed)
    {
        var form = _forms.Of(piece);
        if (!form.HasInside || (form.IsRough && isFixed))
        {
            return [];
        }

        if (form.Box is { } bounds)
        {
            var size = bounds.Size;
            var box = new Box(size.X, size.Y, size.Z);
            return [new Convex(_simulation.Shapes.Add(box), bounds.Center.ToNumerics())];
        }

        if (!_shapes.TryGetValue(piece.Solid!, out var shapes))
        {
            _shapes.Add(piece.Solid!, shapes = []);
            foreach (var part in form.Parts)
            {
                var points = part.Select(point => point.ToNumerics()).ToArray();
                var hull = new ConvexHull(points, _pool, out var middle);
                shapes.Add(new Convex(_simulation.Shapes.Add(hull), middle));
            }
        }

        return shapes;
    }

    private TypedIndex? SurfaceOf(List<(LevelPiece Piece, Pose Pose)> pieces, Double3 middle)
    {
        var triangles = new List<Triangle>();
        foreach (var (piece, pose) in _triangulator == null ? [] : pieces)
        {
            var solid = piece.Solid!;
            foreach (var face in solid.Faces)
            {
                var corners = solid.Corners(face).Select(corner => ToNumerics(pose.ToWorld(corner) - middle)).ToArray();
                var order = _triangulator!.Triangulate(solid, face);
                for (var i = 0; i + 2 < order.Length; i += 3)
                {
                    // The library looks at a triangle from the other side than Fluint.
                    var triangle = new Triangle(corners[order[i]], corners[order[i + 2]], corners[order[i + 1]]);
                    if (Vector3.Cross(triangle.B - triangle.A, triangle.C - triangle.A).LengthSquared() > 1e-16f)
                    {
                        triangles.Add(triangle);
                    }
                }
            }
        }

        if (triangles.Count == 0)
        {
            return null;
        }

        _pool.Take<Triangle>(triangles.Count, out var buffer);
        for (var i = 0; i < triangles.Count; i++)
        {
            buffer[i] = triangles[i];
        }

        return _simulation.Shapes.Add(new Mesh(buffer, Vector3.One, _pool));
    }

    private static void Put(List<(float, float)> list, int index, MaterialMatter matter)
    {
        Put(list, index, (matter.Friction, matter.Bounciness));
    }

    private static void Put<T>(List<T> list, int index, T value) where T : struct
    {
        while (list.Count <= index)
        {
            list.Add(default);
        }

        list[index] = value;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Running
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Makes one step, and says why time cannot go on, or null.</summary>
    public string? Step()
    {
        MoveDriven();
        FollowGrounds(false);
        _touches.Begin(_driven.Exists(driven => driven.Part.FeelsWeight));
        _book.IsNoticing = _motion.AreTouchesWanted;
        _simulation.Timestep((float)LevelMotion.TimeStep);
        _book.Bounce();
        foreach (var (a, b, place, speed) in _book.Begun)
        {
            _motion.Add(new Touch(WhoIs(a), WhoIs(b), new Layer.Mathematics.Vector3(place.X, place.Y, place.Z), speed));
        }

        ref var active = ref _simulation.Bodies.ActiveSet;
        for (var i = active.Count - 1; i >= 0; i--)
        {
            var handle = active.IndexToHandle[i];
            if (handle.Value >= _byHandle.Count || _byHandle[handle.Value] is not { } own)
            {
                continue;
            }

            // Many steps can go by before anybody looks, and in that time something can wake up, fall and lie still again.
            if (!own.HasMoved)
            {
                own.HasMoved = true;
                _moved.Add(own);
            }

            var body = _simulation.Bodies[handle];
            if (body.Pose.Position.Y < _lowest)
            {
                // It stops there instead of falling for ever.
                body.Velocity = default;
                body.Pose.Position.Y = _lowest;
            }

            if (_touches.Has(handle))
            {
                own.InPlace = 0; // A machine may give way under it at any time, so it stays awake.
            }
            else if (Vector3.DistanceSquared(body.Pose.Position, own.Place.Position) > SamePlace || Math.Abs(Quaternion.Dot(body.Pose.Orientation, own.Place.Orientation)) < SameTurn)
            {
                (own.Place, own.InPlace) = (body.Pose, 0);
                body.Activity.SleepThreshold = Slow;
            }
            else if (++own.InPlace == StepsInPlace)
            {
                body.Activity.SleepThreshold = SlowInPlace;
            }
        }

        return _touches.Stuck;
    }

    private StableId WhoIs(CollidableReference one)
    {
        return one.Mobility == CollidableMobility.Static ? _whoStands[one.StaticHandle.Value] : _whoMoves[one.BodyHandle.Value];
    }

    // What joints move has a place at the beginning of the step and one at its end, and goes from one to the other as fast as that takes.
    private void MoveDriven()
    {
        foreach (var driven in _driven)
        {
            var (from, to) = (driven.Part.Before, driven.Part.Motion);
            var isMoving = from != to;
            // What feels its weight can have moved without having a speed now.
            if (!isMoving && !driven.WasMoving && !driven.Part.FeelsWeight)
            {
                continue;
            }

            if (isMoving && !driven.WasMoving && !driven.Part.FeelsWeight)
            {
                // What lies on it has gone to sleep and would not notice that it goes away.
                WakeAll();
            }

            driven.WasMoving = isMoving;
            var body = _simulation.Bodies[driven.Handle];
            body.Awake = true;
            var pose = PoseOf(from, driven.Middle, Quaternion.Identity);
            var end = PoseOf(to, driven.Middle, Quaternion.Identity);
            body.Pose = pose;
            var way = to.Moved(driven.Middle) - from.Moved(driven.Middle);
            body.Velocity = new BodyVelocity(ToNumerics(way / LevelMotion.TimeStep), TurningOf(pose.Orientation, end.Orientation));
        }
    }

    private static Vector3 TurningOf(Quaternion from, Quaternion to)
    {
        var turn = to * Quaternion.Conjugate(from);
        if (turn.W < 0)
        {
            turn = -turn;
        }

        var axis = new Vector3(turn.X, turn.Y, turn.Z);
        var sin = axis.Length();
        return sin < 1e-9f ? Vector3.Zero : axis / sin * (float)(2 * Math.Atan2(sin, turn.W) / LevelMotion.TimeStep);
    }

    private void WakeAll()
    {
        foreach (var body in _bodies)
        {
            _simulation.Awakener.AwakenBody(body.Handle);
        }
    }

    /// <summary>Writes where everything is into the parts. What sleeps costs nothing.</summary>
    public void Show()
    {
        // One that is awake stays in the list. When it falls asleep in the next step, that has to be said too.
        _moved.RemoveAll(body =>
        {
            body.HasMoved = _simulation.Bodies[body.Handle].Awake;
            Show(body, !body.HasMoved);
            return !body.HasMoved;
        });
    }

    private void Show(Body body, bool isAsleep)
    {
        var now = _simulation.Bodies[body.Handle];
        var (pose, speed) = (now.Pose, now.Velocity);
        var turn = pose.Orientation * Quaternion.Conjugate(body.AtRest);
        var length = Math.Sqrt((double)turn.X * turn.X + (double)turn.Y * turn.Y + (double)turn.Z * turn.Z + (double)turn.W * turn.W);
        var motion = new RigidMotion(turn.X / length, turn.Y / length, turn.Z / length, turn.W / length, Double3.Zero);
        motion = motion with { Shift = pose.Position.ToDouble() - motion.Turned(body.Middle) };
        body.Part.Move(motion, isAsleep ? default : speed.Linear.ToDouble(), isAsleep ? default : speed.Angular.ToDouble(), isAsleep);
    }

    // ---------------------------------------------------------------------------------------------------------
    // By hand
    // ---------------------------------------------------------------------------------------------------------

    public bool Hold(MovingPart part, Double3 pointAtRest, Double3 target)
    {
        if (_bodies.Find(one => one.Part == part) is not { } body)
        {
            return false;
        }

        if (_held is { } before && before.Body != body)
        {
            LetGo();
        }

        var reference = _simulation.Bodies[body.Handle];
        reference.Awake = true;
        var offset = _held?.Offset ?? Vector3.Transform(ToNumerics(pointAtRest - body.Middle), Quaternion.Conjugate(body.AtRest));
        // Strong enough to lift it quickly, and too weak to push it through a wall.
        var pull = new OneBodyLinearServo
        {
            LocalOffset = offset, Target = ToNumerics(target), SpringSettings = new SpringSettings(6, 1), ServoSettings = new ServoSettings(float.MaxValue, 0, 400 * body.Mass)
        };
        if (_held is { } held)
        {
            _simulation.Solver.ApplyDescription(held.Pull, pull);
            _held = held with { Target = pull.Target };
            return true;
        }

        // It swings a little and does not spin for ever.
        BepuUtilities.Symmetric3x3.Invert(reference.LocalInertia.InverseInertiaTensor, out var inertia);
        var calm = new OneBodyAngularMotor { TargetVelocity = Vector3.Zero, Settings = new MotorSettings(20 * (inertia.XX + inertia.YY + inertia.ZZ), 0.01f) };
        _held = (body, offset, pull.Target, _simulation.Solver.Add(body.Handle, pull), _simulation.Solver.Add(body.Handle, calm));
        return true;
    }

    public void LetGo()
    {
        if (_held is { } held)
        {
            _simulation.Awakener.AwakenBody(held.Body.Handle);
            _simulation.Solver.Remove(held.Pull);
            _simulation.Solver.Remove(held.Calm);
            _held = null;
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Between Fluint's numbers and those of the library
    // ---------------------------------------------------------------------------------------------------------

    private static RigidPose PoseOf(in RigidMotion motion, Double3 middle, Quaternion atRest)
    {
        var turn = new Quaternion((float)motion.X, (float)motion.Y, (float)motion.Z, (float)motion.W);
        return new RigidPose(ToNumerics(motion.Moved(middle)), Quaternion.Normalize(turn * atRest));
    }

    private static Vector3 ToNumerics(Double3 point)
    {
        return new Vector3((float)point.X, (float)point.Y, (float)point.Z);
    }

    private static Quaternion ToNumerics(Layer.Mathematics.Quaternion turn)
    {
        return new Quaternion(turn.X, turn.Y, turn.Z, turn.W);
    }
}

internal static class Numbers
{
    public static Vector3 ToNumerics(this Layer.Mathematics.Vector3 point)
    {
        return new Vector3(point.X, point.Y, point.Z);
    }

    public static Double3 ToDouble(this Vector3 point)
    {
        return new Double3(point.X, point.Y, point.Z);
    }
}
