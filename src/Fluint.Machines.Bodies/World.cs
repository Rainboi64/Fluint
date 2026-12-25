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
    private const int Rounds = 1, Substeps = 4;

    // What has fallen this far below everything in the level will not hit anything any more.
    private const float Bottomless = 1000;

    private const int MostInSmallCompound = 8;

    // The library lets sleep what is slow. Two blocks that lie on each other's edges can tremble for minutes, too fast for that and without going anywhere. So
    // what has stayed in the same place for a second may be a little faster. The values are the squares of a speed, in m/s and turns in radians per second.
    private const float Slow = 0.01f, SlowInPlace = 0.25f;

    private const int StepsInPlace = 120;

    // 2 mm, and half a degree as the cosine of half of it.
    private const float SamePlace = 0.002f * 0.002f, SameTurn = 0.99999f;

    private readonly BufferPool _pool = new();
    private readonly ContactBook _book = new();
    private readonly Simulation _simulation;
    private readonly ConvexParts _forms;
    private readonly Func<string, MaterialMatter> _matterOf;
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
    private readonly record struct Convex(TypedIndex Shape, Vector3 Middle, float Volume, Symmetric Inertia);

    /// <summary>The inertia of a shape with a mass of 1.</summary>
    private readonly record struct Symmetric(BodyInertia Of1);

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

    public World(LevelMotion motion, LoosePlan plan, ConvexParts forms, ISolidTriangulator? triangulator, Func<string, MaterialMatter> matterOf, Func<Entity, StableId> idOf,
        Func<Entity, HeightField?> surfaceOf)
    {
        (_forms, _matterOf, _triangulator, _motion) = (forms, matterOf, triangulator, motion);
        _simulation = Simulation.Create(_pool, new Contacts(_book), new Falling(), new SolveDescription(Rounds, Substeps));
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
                _grounds.Add(new Ground(id, entity, matterOf(material)));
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
        var matter = MatterOf(piece);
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
            Put(_book.Bodies, handle.Value, MatterOf(pieces[0]));
            Put(_whoMoves, handle.Value, part.Id);
            _driven.Add(new Driven(part, handle, middle));
        }
    }

    private void AddLoose(MovingPart part, LooseThing thing)
    {
        var found = new List<(Convex Shape, RigidPose Pose, float Mass)>();
        var (heaviest, matter) = (0f, MaterialMatter.Usual);
        foreach (var piece in thing.Pieces)
        {
            var own = MatterOf(piece);
            var mass = 0f;
            foreach (var shape in ShapesOf(piece, false))
            {
                var weight = Math.Max(shape.Volume * own.Density, 1e-6f);
                mass += weight;
                found.Add((shape, new RigidPose(ToNumerics(piece.Pose.ToWorld(shape.Middle.ToDouble())), ToNumerics(piece.Pose.Rotation)), weight));
            }

            if (mass > heaviest)
            {
                (heaviest, matter) = (mass, own);
            }
        }

        var all = found.Sum(one => one.Mass);
        Vector3 middle;
        Quaternion atRest;
        BodyInertia inertia;
        TypedIndex form;
        if (found.Count == 1)
        {
            var (shape, pose, mass) = found[0];
            (middle, atRest, form, inertia) = (pose.Position, pose.Orientation, shape.Shape, shape.Inertia.Of1);
            inertia = new BodyInertia { InverseMass = 1 / mass, InverseInertiaTensor = Scaled(inertia.InverseInertiaTensor, 1 / mass) };
        }
        else
        {
            middle = found.Aggregate(Vector3.Zero, (sum, one) => sum + one.Pose.Position * (one.Mass / all));
            atRest = Quaternion.Identity;
            var tensor = default(BepuUtilities.Symmetric3x3);
            foreach (var (shape, pose, mass) in found)
            {
                BepuUtilities.Symmetric3x3.Invert(Scaled(shape.Inertia.Of1.InverseInertiaTensor, 1 / mass), out var own);
                BepuUtilities.Matrix3x3.CreateFromQuaternion(pose.Orientation, out var turn);
                BepuUtilities.Symmetric3x3.RotationSandwich(turn, own, out var turned);
                BepuUtilities.Symmetric3x3.Add(tensor, turned, out tensor);
                BepuUtilities.Symmetric3x3.Add(tensor, Offset(pose.Position - middle, mass), out tensor);
            }

            BepuUtilities.Symmetric3x3.Invert(tensor, out var inverse);
            inertia = new BodyInertia { InverseMass = 1 / all, InverseInertiaTensor = inverse };
            form = CompoundOf([.. found.Select(one => (one.Shape.Shape, one.Pose with { Position = one.Pose.Position - middle }))]);
        }

        var description = BodyDescription.CreateDynamic(PoseOf(part.Motion, middle.ToDouble(), atRest), new BodyVelocity(part.Speed.ToVector3().ToNumerics(), part.Turning.ToVector3().ToNumerics()),
            inertia, new CollidableDescription(form), new BodyActivityDescription(Slow));
        var handle = _simulation.Bodies.Add(description);
        Put(_book.Bodies, handle.Value, matter);
        Put(_whoMoves, handle.Value, part.Id);
        var body = new Body(part, handle, middle.ToDouble(), atRest, all);
        _bodies.Add(body);
        while (_byHandle.Count <= handle.Value)
        {
            _byHandle.Add(null);
        }

        _byHandle[handle.Value] = body;
    }

    // Of a mass that is away from the middle.
    private static BepuUtilities.Symmetric3x3 Offset(Vector3 offset, float mass)
    {
        return new BepuUtilities.Symmetric3x3
        {
            XX = mass * (offset.Y * offset.Y + offset.Z * offset.Z),
            YY = mass * (offset.X * offset.X + offset.Z * offset.Z),
            ZZ = mass * (offset.X * offset.X + offset.Y * offset.Y),
            YX = -mass * offset.X * offset.Y,
            ZX = -mass * offset.X * offset.Z,
            ZY = -mass * offset.Y * offset.Z
        };
    }

    private static BepuUtilities.Symmetric3x3 Scaled(BepuUtilities.Symmetric3x3 tensor, float factor)
    {
        BepuUtilities.Symmetric3x3.Scale(tensor, factor, out var scaled);
        return scaled;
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
            return [new Convex(_simulation.Shapes.Add(box), bounds.Center.ToNumerics(), size.X * size.Y * size.Z, new Symmetric(box.ComputeInertia(1)))];
        }

        if (!_shapes.TryGetValue(piece.Solid!, out var shapes))
        {
            _shapes.Add(piece.Solid!, shapes = []);
            foreach (var part in form.Parts)
            {
                var points = part.Select(point => point.ToNumerics()).ToArray();
                var hull = new ConvexHull(points, _pool, out var middle);
                shapes.Add(new Convex(_simulation.Shapes.Add(hull), middle, VolumeOf(hull), new Symmetric(hull.ComputeInertia(1))));
            }
        }

        return shapes;
    }

    private static float VolumeOf(in ConvexHull hull)
    {
        var volume = 0f;
        for (var face = 0; face < hull.FaceToVertexIndicesStart.Length; face++)
        {
            hull.GetVertexIndicesForFace(face, out var corners);
            hull.GetPoint(corners[0], out var a);
            for (var i = 2; i < corners.Length; i++)
            {
                hull.GetPoint(corners[i - 1], out var b);
                hull.GetPoint(corners[i], out var c);
                volume += Vector3.Dot(a, Vector3.Cross(b, c));
            }
        }

        return Math.Abs(volume) / 6;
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

    // The material that covers most of it.
    private MaterialMatter MatterOf(LevelPiece piece)
    {
        if (piece.Box is { } box)
        {
            return _matterOf(box.Material);
        }

        var solid = piece.Solid!;
        var first = solid.Faces[0].Material;
        return _matterOf(solid.Faces.All(face => face.Material == first) ? first
            : solid.Faces.GroupBy(face => face.Material).OrderByDescending(group => group.Sum(face => PolygonMath.AreaVector(solid.Corners(face)).Length)).ThenBy(group => group.Key, StringComparer.Ordinal).First().Key);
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

    public void Step()
    {
        MoveDriven();
        FollowGrounds(false);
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

            if (Vector3.DistanceSquared(body.Pose.Position, own.Place.Position) > SamePlace || Math.Abs(Quaternion.Dot(body.Pose.Orientation, own.Place.Orientation)) < SameTurn)
            {
                (own.Place, own.InPlace) = (body.Pose, 0);
                body.Activity.SleepThreshold = Slow;
            }
            else if (++own.InPlace == StepsInPlace)
            {
                body.Activity.SleepThreshold = SlowInPlace;
            }
        }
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
            if (!isMoving && !driven.WasMoving)
            {
                continue;
            }

            if (isMoving && !driven.WasMoving)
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
