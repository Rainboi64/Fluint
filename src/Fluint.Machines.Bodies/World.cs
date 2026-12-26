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
using BepuUtilities;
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

    // A part of a free machine is looked at from this far away, also when it is slow. Between two that it does not move itself the library would look only as far as they go.
    private const float LookAhead = 0.02f;

    // The library lets sleep what is slow. Two blocks that lie on each other's edges can tremble for minutes, too fast for that and without going anywhere. So
    // what stays in its place may be a little faster: see Stillness. The values are the squares of a speed, in m/s and turns in radians per second.
    public const float Slow = 0.01f;

    private const float SlowInPlace = 0.25f;

    // Slower than this, something loose that lies on a machine does not wake it. In m/s.
    private const float Trembling = 0.1f;

    private readonly BufferPool _pool = new();
    private readonly ContactBook _book = new();
    private readonly Simulation _simulation;
    private readonly ConvexParts _forms;
    private readonly IMatter _matter;
    private readonly MachineTouches _touches;
    private readonly ISolidTriangulator? _triangulator;
    private readonly ShapeStore _shapes;
    private readonly List<Body> _bodies = [];

    private readonly LevelMotion _motion;
    private readonly List<Body?> _byHandle = [];
    private readonly List<Body> _moved = [];
    private readonly List<Driven> _driven = [];
    private readonly float _lowest;
    private (Body Body, Double3 AtRest, ConstraintHandle Pull, ConstraintHandle Calm)? _held;
    private bool _isDisposed;

    /// <summary>One loose piece: a part of the level, or things that fall together.</summary>
    /// <param name="Part">The part, or null.</param>
    /// <param name="Number">The number by which the things fall, or -1.</param>
    /// <param name="Handle">The number in the library.</param>
    /// <param name="Shapes">What it uses.</param>
    /// <param name="Middle">Its centre of mass, for a part as it is in the level at rest, for things as the first of them sees it.</param>
    /// <param name="AtRest">How its axes are turned there.</param>
    /// <param name="Mass">In kilograms.</param>
    private sealed record Body(MovingPart? Part, int Number, BodyHandle Handle, ShapeUse Shapes, Double3 Middle, Quaternion AtRest, float Mass)
    {
        /// <summary>The things, and where each is as the first of them sees it.</summary>
        public List<(StageThing Thing, Pose From)> Things = [];

        /// <summary>It is in the list of those that have to be shown.</summary>
        public bool HasMoved;

        public Stillness Stillness;

        /// <summary>What it consists of, and what the air sees of that when there is air.</summary>
        public required IReadOnlyList<LevelPiece> Pieces;

        public IAirShape? Outside;

        /// <summary>The strongest wind in which it has stayed where it is, in m/s.</summary>
        public double Withstood;

        /// <summary>By ground, whether it is above it, and how high that was under it when it was last looked at. Not known as long as nobody has looked.</summary>
        public (bool IsKnown, bool IsAbove, float Height)[] Under = [];
    }

    /// <param name="Part">The part.</param>
    /// <param name="Handle">The number in the library.</param>
    /// <param name="Shapes">What it uses.</param>
    /// <param name="Middle">Where the body is while the part is at rest.</param>
    /// <param name="AtRest">How it is turned there.</param>
    private sealed record Driven(MovingPart Part, BodyHandle Handle, ShapeUse Shapes, Double3 Middle, Quaternion AtRest)
    {
        public bool WasMoving;
        public Pace Pace;

        /// <summary>For one of a free machine: whether that was asleep before this step, and how high each ground was under it then.</summary>
        public bool WasAsleep;

        public float?[] Under = [];
    }

    public World(LevelMotion motion, LoosePlan plan, ConvexParts forms, ISolidTriangulator? triangulator, IMatter matter, Func<Entity, StableId> idOf, Func<Entity, IReadOnlyList<LevelPiece>> piecesOf, Func<Entity, HeightField?> surfaceOf,
        Func<Touching, string?> stepTogether, IAirflow? airflow)
    {
        _airflow = airflow;
        (_forms, _matter, _triangulator, _motion) = (forms, matter, triangulator, motion);
        _touches = new MachineTouches(stepTogether);
        (_idOf, _piecesOf) = (idOf, piecesOf);
        _simulation = Simulation.Create(_pool, new Contacts(_book, _touches), new Falling(_touches, _blown), new SolveDescription(Rounds, Substeps));
        _touches.Use(_simulation);
        _simulation.Deterministic = true;
        _shapes = new ShapeStore(_simulation.Shapes, _pool);
        try
        {
            var lowest = 0f;
            _gone = motion.Replaced();
            foreach (var (entity, piece) in plan.Others)
            {
                if (!_others.TryGetValue(entity, out var pieces))
                {
                    _others.Add(entity, pieces = []);
                    _order.Add(entity);
                }

                pieces.Add(piece);
            }

            var driven = new List<MovingPart>();
            foreach (var entity in _order)
            {
                if (motion.PartOf(entity) is { IsLoose: false } part)
                {
                    if (!driven.Contains(part))
                    {
                        driven.Add(part);
                    }
                }
                else
                {
                    AddFixed(entity);
                    lowest = Math.Min(lowest, _others[entity].Min(piece => piece.Bounds()?.Min.Y ?? 0));
                }
            }

            driven.ForEach(AddDriven);
            _known = motion.Parts.Count;
            var parts = motion.Parts.Where(part => part.IsLoose).ToDictionary(part => part.Id);
            foreach (var thing in plan.Things)
            {
                _loose.Add(thing.Id, thing);
                AddLoose(parts[thing.Id]);
            }

            FollowThings();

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

    private void AddFixed(Entity entity)
    {
        if (_gone.Contains(entity))
        {
            return;
        }

        var (use, handles) = (new ShapeUse(), new List<StaticHandle>());
        var who = _book.NumberOf(new MotionId(_idOf(entity)));
        foreach (var piece in _others[entity])
        {
            AddFixed(piece, who, use, handles);
        }

        _fixed.Add(entity, (use, handles));
    }

    private void AddFixed(LevelPiece piece, int who, ShapeUse use, List<StaticHandle> handles)
    {
        var matter = _matter.Of(piece);
        if (ShapesOf(piece, true, use) is { Count: > 0 } shapes)
        {
            foreach (var shape in shapes)
            {
                Add(new RigidPose(ToNumerics(piece.Pose.ToWorld(shape.Middle.ToDouble())), ToNumerics(piece.Pose.Rotation)), shape.Shape);
            }
        }
        else if (SurfaceOf([(piece, piece.Pose)], default, use) is { } surface)
        {
            Add(RigidPose.Identity, surface);
        }

        void Add(RigidPose pose, TypedIndex shape)
        {
            var handle = _simulation.Statics.Add(new StaticDescription(pose, shape));
            handles.Add(handle);
            Put(_book.Fixed, handle.Value, matter, who);
        }
    }

    private void AddDriven(MovingPart part)
    {
        AddDriven(part, false);
    }

    /// <param name="part">The part.</param>
    /// <param name="begins">Whether it was moved for the first time in this step, so that it still is where it was before.</param>
    private void AddDriven(MovingPart part, bool begins)
    {
        List<LevelPiece> pieces = [.. _order.Where(entity => _motion.PartOf(entity) == part && !_gone.Contains(entity)).SelectMany(entity => _others[entity])];
        if (pieces.Count == 0)
        {
            return;
        }

        if (part.IsFree)
        {
            AddFree(part, pieces);
            return;
        }

        var use = new ShapeUse();
        var middle = pieces.Aggregate((LevelBounds?)null, (box, piece) => LevelBounds.Union(box, piece.Bounds()))!.Value.Center;
        var children = new List<(TypedIndex Shape, RigidPose Pose)>();
        var open = new List<(LevelPiece, Pose)>();
        foreach (var piece in pieces)
        {
            var shapes = ShapesOf(piece, true, use);
            if (shapes.Count == 0)
            {
                open.Add((piece, piece.Pose));
            }

            children.AddRange(shapes.Select(shape => (shape.Shape, new RigidPose(ToNumerics(piece.Pose.ToWorld(shape.Middle.ToDouble()) - middle), ToNumerics(piece.Pose.Rotation)))));
        }

        // Something jagged such as a gear is only its surface, and a surface cannot be in a compound. So it is a body of its own that goes along.
        if (children.Count > 0)
        {
            Add(CompoundOf(children, use));
        }

        if (open.Count > 0 && SurfaceOf(open, middle, use) is { } surface)
        {
            Add(surface);
        }

        void Add(TypedIndex shape)
        {
            var handle = _simulation.Bodies.Add(BodyDescription.CreateKinematic(PoseOf(begins ? part.Before : part.Motion, middle, Quaternion.Identity), new CollidableDescription(shape), new BodyActivityDescription(Slow)));
            Put(_book.Bodies, handle.Value, _matter.Of(pieces[0]), _book.NumberOf(new MotionId(part.Id)));
            _driven.Add(new Driven(part, handle, use, middle, Quaternion.Identity) { Pace = new Pace(begins ? -1 : part.Version, _step) });
            _touches.Add(handle, part, []);
        }
    }

    // Like something loose, but its machine moves it. What is round rolls on a circle.
    private void AddFree(MovingPart part, List<LevelPiece> pieces)
    {
        var (use, rounds, children) = (new ShapeUse(), new List<RoundForm>(), new List<(TypedIndex Shape, RigidPose Pose)>());
        foreach (var piece in pieces)
        {
            if (piece.Solid is { } solid && _forms.Of(piece).HasInside && RoundForm.Of(solid) is { } form)
            {
                var round = form.At(piece.Pose);
                rounds.Add(round);
                BepuUtilities.QuaternionEx.GetQuaternionBetweenNormalizedVectors(Vector3.UnitY, ToNumerics(round.Shape.Axis), out var turn);
                children.Add((use.Keep(_simulation.Shapes.Add(new Cylinder((float)round.Shape.Radius, (float)round.HalfWidth * 2))), new RigidPose(ToNumerics(round.Shape.Middle), turn)));
                continue;
            }

            children.AddRange(ShapesOf(piece, false, use).Select(shape => (shape.Shape, new RigidPose(ToNumerics(piece.Pose.ToWorld(shape.Middle.ToDouble())), ToNumerics(piece.Pose.Rotation)))));
        }

        if (children.Count == 0)
        {
            return; // It has no inside, so nothing can touch it.
        }

        var (shape, (atRest, middle)) = (children[0].Shape, (children[0].Pose.Orientation, children[0].Pose.Position));
        if (children.Count > 1)
        {
            (atRest, middle) = (Quaternion.Identity, children.Aggregate(Vector3.Zero, (sum, child) => sum + child.Pose.Position) / children.Count);
            shape = CompoundOf([.. children.Select(child => (child.Shape, child.Pose with { Position = child.Pose.Position - middle }))], use);
        }

        var handle = _simulation.Bodies.Add(BodyDescription.CreateKinematic(PoseOf(part.Motion, middle.ToDouble(), atRest), new CollidableDescription(shape, LookAhead, float.MaxValue, ContinuousDetection.Passive),
            new BodyActivityDescription(Slow)));
        Put(_book.Bodies, handle.Value, MatterOf(pieces), _book.NumberOf(new MotionId(part.Id)));
        _driven.Add(new Driven(part, handle, use, middle.ToDouble(), atRest) { Pace = new Pace(part.Version, _step) });
        _touches.Add(handle, part, rounds);
    }

    private void AddLoose(MovingPart part)
    {
        var thing = _loose[part.Id];
        if (part.Copy != null && _gone.Contains(part.Objects[0]))
        {
            return;
        }

        // Most have not lost anything.
        var pieces = _gone.Count == 0 || !thing.Objects.Exists(_gone.Contains) ? thing.Pieces : [.. thing.Objects.Where(entity => !_gone.Contains(entity)).SelectMany(entity => _piecesOf(entity))];
        if (pieces.Count > 0)
        {
            AddLoose(part, -1, new MotionId(part.Copy == null ? part.Id : _idOf(part.Objects[0])), pieces, part.Motion, middle => (pieces == thing.Pieces ? part.Speed : part.SpeedOf(middle), part.Turning));
        }
    }

    /// <summary>Adds something that falls.</summary>
    /// <param name="part">The part that it is, or null for things.</param>
    /// <param name="number">The number of the things.</param>
    /// <param name="who">Who it is when it touches something.</param>
    /// <param name="pieces">What it consists of.</param>
    /// <param name="motion">From where the pieces are to where they are now.</param>
    /// <param name="speedOf">How fast it moves at a place in the world, and how it turns.</param>
    private Body AddLoose(MovingPart? part, int number, MotionId who, List<LevelPiece> pieces, in RigidMotion motion, Func<Double3, (Double3 Speed, Double3 Turning)> speedOf)
    {
        var use = new ShapeUse();
        var found = new List<(TypedIndex Shape, RigidPose Pose)>();
        var (heaviest, matter, all) = (0.0, MaterialMatter.Usual, Mass.None);
        foreach (var piece in pieces)
        {
            found.AddRange(ShapesOf(piece, false, use).Select(shape => (shape.Shape, new RigidPose(ToNumerics(piece.Pose.ToWorld(shape.Middle.ToDouble())), ToNumerics(piece.Pose.Rotation)))));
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
        if (found.Count == 1 && pieces.Count == 1 && Vector3.Distance(found[0].Pose.Position, ToNumerics(all.Middle)) < 1e-5f)
        {
            (form, (atRest, middle)) = (found[0].Shape, (found[0].Pose.Orientation, found[0].Pose.Position));
            ease = EaseOf(_matter.MassOf(pieces[0] with { Pose = Pose.Identity }), kilograms);
        }
        else
        {
            (middle, atRest) = (ToNumerics(all.Middle), Quaternion.Identity);
            ease = EaseOf(all, kilograms);
            form = CompoundOf([.. found.Select(one => (one.Shape, one.Pose with { Position = one.Pose.Position - middle }))], use);
        }

        var inertia = new BodyInertia { InverseMass = 1 / kilograms, InverseInertiaTensor = ease };
        var (speed, turning) = speedOf(motion.Moved(middle.ToDouble()));
        var description = BodyDescription.CreateDynamic(PoseOf(motion, middle.ToDouble(), atRest), new BodyVelocity(speed.ToVector3().ToNumerics(), turning.ToVector3().ToNumerics()),
            inertia, new CollidableDescription(form), new BodyActivityDescription(Slow));
        var handle = _simulation.Bodies.Add(description);
        Put(_book.Bodies, handle.Value, matter, _book.NumberOf(who));
        var body = new Body(part, number, handle, use, middle.ToDouble(), atRest, kilograms) { Pieces = pieces };
        _bodies.Add(body);
        while (_byHandle.Count <= handle.Value)
        {
            _byHandle.Add(null);
        }

        _byHandle[handle.Value] = body;
        return body;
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

    private TypedIndex CompoundOf(List<(TypedIndex Shape, RigidPose Pose)> children, ShapeUse use)
    {
        _pool.Take<CompoundChild>(children.Count, out var buffer);
        for (var i = 0; i < children.Count; i++)
        {
            buffer[i] = new CompoundChild(children[i].Pose, children[i].Shape);
        }

        return use.Keep(children.Count <= MostInSmallCompound ? _simulation.Shapes.Add(new Compound(buffer)) : _simulation.Shapes.Add(new BigCompound(buffer, _simulation.Shapes, _pool)));
    }

    // What stands still and is too jagged is not filled in: the exact surface costs little there.
    private List<Convex> ShapesOf(LevelPiece piece, bool isFixed, ShapeUse use)
    {
        var form = _forms.Of(piece);
        if (!form.HasInside || (form.IsRough && isFixed))
        {
            return [];
        }

        if (form.Box is { } bounds)
        {
            return [new Convex(_shapes.Box(bounds.Size.ToNumerics(), use), bounds.Center.ToNumerics())];
        }

        return _shapes.Of(piece.Solid!, form, use);
    }

    private TypedIndex? SurfaceOf(List<(LevelPiece Piece, Pose Pose)> pieces, Double3 middle, ShapeUse use)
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

        return use.Keep(_simulation.Shapes.Add(new Mesh(buffer, Vector3.One, _pool)));
    }

    private static void Put(List<(float, float, float, int)> list, int index, MaterialMatter matter, int who)
    {
        while (list.Count <= index)
        {
            list.Add(default);
        }

        list[index] = (matter.Friction, matter.Bounciness, matter.Rolling, who);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Running
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Makes one step, and says why time cannot go on, or null.</summary>
    /// <param name="air">The air of the level, or null.</param>
    /// <param name="time">Since the beginning of the run, in seconds.</param>
    public string? Step(Air? air, double time)
    {
        Follow();
        FollowHand();
        Rouse();
        MoveDriven();
        FollowGrounds(false);
        Blow(air, time);
        _touches.Begin(_driven.Exists(driven => driven.Part is { FeelsWeight: true, IsAsleep: false }));
        _book.IsNoticing = _motion.AreTouchesWanted;
        _simulation.Timestep((float)LevelMotion.TimeStep);
        _book.Bounce();
        foreach (var (a, b, place, speed) in _book.Begun)
        {
            _motion.Add(new Touch(a, b, new Layer.Mathematics.Vector3(place.X, place.Y, place.Z), speed));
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

            // The library chooses who may fall asleep before it moves anything. What was hit since then would stop in the air.
            if (body.Velocity.Linear.LengthSquared() + body.Velocity.Angular.LengthSquared() > SlowInPlace)
            {
                body.Activity.SleepCandidate = false;
            }

            if (_touches.Has(handle))
            {
                own.Stillness.Forget(); // A machine may give way under it at any time, so it stays awake.
            }
            else
            {
                body.Activity.SleepThreshold = own.Stillness.Stays(body.Pose.Position, body.Pose.Orientation) ? SlowInPlace : Slow;
            }
        }

        _step++;
        if (_motion.ArePlacesWanted)
        {
            Show();
        }

        return _touches.Stuck;
    }

    // What joints move has a place at the beginning of the step and one at its end, and goes from one to the other as fast as that takes.
    private void MoveDriven()
    {
        foreach (var driven in _driven)
        {
            if (driven.Part.GoesEvenly)
            {
                GoEvenly(driven);
                continue;
            }

            if (driven.Part.IsFree && !Awake(driven))
            {
                continue;
            }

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
                WakeAround(_simulation.Bodies[driven.Handle].BoundingBox);
            }

            driven.WasMoving = isMoving;
            var body = _simulation.Bodies[driven.Handle];
            body.Awake = true;
            var pose = PoseOf(from, driven.Middle, driven.AtRest);
            var end = PoseOf(to, driven.Middle, driven.AtRest);
            body.Pose = pose;
            var way = to.Moved(driven.Middle) - from.Moved(driven.Middle);
            body.Velocity = new BodyVelocity(ToNumerics(way / LevelMotion.TimeStep), TurningOf(pose.Orientation, end.Orientation));
        }
    }

    // While a free machine is awake the library must not put its parts to sleep because they are slow: then they would touch nothing. When it sleeps itself, they cost nothing.
    private bool Awake(Driven driven)
    {
        var body = _simulation.Bodies[driven.Handle];
        if (driven.Part.IsAsleep)
        {
            if (!driven.WasAsleep)
            {
                (body.Pose, body.Velocity) = (PoseOf(driven.Part.Motion, driven.Middle, driven.AtRest), default);
                body.Activity.SleepThreshold = Slow;
                (driven.WasAsleep, driven.WasMoving, driven.Under) = (true, false, []);
            }

            return false;
        }

        if (driven.WasAsleep)
        {
            driven.WasAsleep = false;
            WakeAround(body.BoundingBox);
            body.Awake = true;
        }

        body.Activity.SleepThreshold = -1;
        return true;
    }

    // What comes near a free machine that is asleep wakes it before they touch. Otherwise it would bounce off as if the machine were a rock.
    private void Rouse()
    {
        foreach (var driven in _driven)
        {
            if (driven.Part is not { IsFree: true, IsAsleep: true })
            {
                continue;
            }

            var own = _simulation.Bodies[driven.Handle].BoundingBox;
            var found = new Found([]);
            _simulation.BroadPhase.GetOverlaps(own.Min - new Vector3(Farthest), own.Max + new Vector3(Farthest), _pool, ref found);
            foreach (var one in found.All)
            {
                if (one.Mobility != CollidableMobility.Static && _touches.PartOf(one) is var part && part?.Machine != driven.Part.Machine && IsComing(one, own))
                {
                    WakeMachine(driven.Part.Machine);
                    break;
                }
            }
        }
    }

    private bool IsComing(CollidableReference one, in BoundingBox to)
    {
        var body = _simulation.Bodies[one.BodyHandle];
        if (!body.Awake)
        {
            return false;
        }

        var (speed, box) = (body.Velocity, body.BoundingBox);
        // What motors move comes, however slowly it does. What lies on something trembles a little.
        var least = one.Mobility == CollidableMobility.Kinematic && _touches.PartOf(one) is not { IsFree: true } ? 0 : Trembling;
        if (speed.Linear.Length() + speed.Angular.Length() * (box.Max - box.Min).Length() / 2 <= least)
        {
            return false;
        }

        var way = speed.Linear * (float)LevelMotion.TimeStep;
        var (min, max) = (Vector3.Min(box.Min, box.Min + way) - new Vector3(Beside), Vector3.Max(box.Max, box.Max + way) + new Vector3(Beside));
        return Vector3.Min(min, to.Max) == min && Vector3.Max(max, to.Min) == max;
    }

    private void WakeMachine(int machine)
    {
        foreach (var driven in _driven)
        {
            if (driven.Part.IsFree && driven.Part.Machine == machine)
            {
                driven.Part.Wake();
            }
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
        if (body.Part != null)
        {
            body.Part.Move(motion, isAsleep ? default : speed.Linear.ToDouble(), isAsleep ? default : speed.Angular.ToDouble(), isAsleep, pose.Position.ToDouble());
            return;
        }

        var first = new Pose(motion.Shift.ToVector3(), new Layer.Mathematics.Quaternion((float)motion.X, (float)motion.Y, (float)motion.Z, (float)motion.W));
        foreach (var (thing, from) in body.Things)
        {
            var place = from == Pose.Identity ? first : first.ToWorld(from);
            var linear = speed.Linear + Vector3.Cross(speed.Angular, place.Position.ToNumerics() - pose.Position);
            thing.Fall(place, isAsleep ? default : ToLayer(linear), isAsleep ? default : ToLayer(speed.Angular), isAsleep);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // By hand
    // ---------------------------------------------------------------------------------------------------------

    // What the hand holds is in LevelMotion. So it holds on when this world is made again, and when a script gives the thing another colour.
    private void FollowHand()
    {
        var hand = _motion.Hand;
        if (hand == null && _held == null && _motion.Throws.Count == 0)
        {
            return;
        }

        var body = hand == null ? null : BodyOf(hand.What);
        if (_held is { } before && (before.Body != body || before.AtRest != hand!.AtRest))
        {
            LetGo();
        }

        if (body != null)
        {
            Hold(body, hand!.AtRest, hand.Target);
        }

        foreach (var thrown in _motion.Throws)
        {
            if (BodyOf(thrown.What) is { } own)
            {
                Throw(own, thrown.AtRest, thrown.Speed);
            }
        }
    }

    private Body? BodyOf(MotionId what)
    {
        return what.Object.IsNone ? _falling.GetValueOrDefault(what.Thing) : _bodies.Find(one => one.Part?.Id == what.Object);
    }

    // Where a point is, as the body itself sees it.
    private static Vector3 OffsetOf(Body body, Double3 atRest)
    {
        return Vector3.Transform(ToNumerics(atRest - body.Middle), Quaternion.Conjugate(body.AtRest));
    }

    private void Hold(Body body, Double3 atRest, Double3 target)
    {
        var reference = _simulation.Bodies[body.Handle];
        reference.Awake = true;
        var pull = new OneBodyLinearServo
        {
            LocalOffset = OffsetOf(body, atRest), Target = ToNumerics(target), SpringSettings = new SpringSettings((float)HandFeel.Quickness, 1),
            ServoSettings = new ServoSettings(float.MaxValue, 0, (float)HandFeel.Strength * body.Mass)
        };
        if (_held is { } held)
        {
            _simulation.Solver.ApplyDescription(held.Pull, pull);
            return;
        }

        // It swings a little and does not spin for ever.
        BepuUtilities.Symmetric3x3.Invert(reference.LocalInertia.InverseInertiaTensor, out var inertia);
        var calm = new OneBodyAngularMotor { TargetVelocity = Vector3.Zero, Settings = new MotorSettings(20 * (inertia.XX + inertia.YY + inertia.ZZ), 0.01f) };
        _held = (body, atRest, _simulation.Solver.Add(body.Handle, pull), _simulation.Solver.Add(body.Handle, calm));
    }

    private void LetGo()
    {
        if (_held is { } held)
        {
            _simulation.Awakener.AwakenBody(held.Body.Handle);
            _simulation.Solver.Remove(held.Pull);
            _simulation.Solver.Remove(held.Calm);
            _held = null;
        }
    }

    // One push at a point that gives this point its speed. Off the middle a part of it goes into turning.
    private void Throw(Body body, Double3 atRest, Double3 speed)
    {
        _simulation.Awakener.AwakenBody(body.Handle);
        var reference = _simulation.Bodies[body.Handle];
        reference.Activity.SleepCandidate = false;
        reference.ComputeInverseInertia(out var tensor);
        var (lightness, ease) = ((double)reference.LocalInertia.InverseMass, new Inertia(tensor.XX, tensor.YY, tensor.ZZ, tensor.YX, tensor.ZY, tensor.ZX));
        var arm = Vector3.Transform(OffsetOf(body, atRest), reference.Pose.Orientation).ToDouble();
        ref var velocity = ref reference.Velocity;
        var (linear, turning) = (velocity.Linear.ToDouble(), velocity.Angular.ToDouble());

        // How much faster the point gets by a push of 1 along each axis.
        var (x, y, z) = (Answer(new Double3(1, 0, 0)), Answer(new Double3(0, 1, 0)), Answer(new Double3(0, 0, 1)));
        var push = new Inertia(x.X, y.Y, z.Z, x.Y, y.Z, z.X).Inverse() * (speed - linear - Double3.Cross(turning, arm));
        turning += ease * Double3.Cross(arm, push);
        var fast = turning.Length;
        turning = fast > HandFeel.FastestTurn ? turning * (HandFeel.FastestTurn / fast) : turning;
        velocity = new BodyVelocity(ToNumerics(linear + push * lightness), ToNumerics(turning));

        Double3 Answer(Double3 way)
        {
            return way * lightness + Double3.Cross(ease * Double3.Cross(arm, way), arm);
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

    private static Layer.Mathematics.Vector3 ToLayer(Vector3 point)
    {
        return new Layer.Mathematics.Vector3(point.X, point.Y, point.Z);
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
