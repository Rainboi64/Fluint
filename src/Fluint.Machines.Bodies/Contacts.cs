//
// Contacts.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using BepuPhysics;
using BepuPhysics.Collidables;
using BepuPhysics.CollisionDetection;
using BepuPhysics.Constraints;
using BepuUtilities;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Bodies;

/// <summary>How two things that touch behave: friction, bouncing, and what happens to those that were inside each other from the beginning.</summary>
/// <remarks>Only one thread uses it, so that the order is always the same.</remarks>
internal sealed class ContactBook
{
    // Slower than this, nothing bounces. Otherwise everything would tremble for ever.
    private const float LeastBounce = 0.4f;

    // Nearer than this is touching. What bounces is not always any nearer at the end of a step.
    private const float Near = 0.002f;

    // Something that lies on something else is a little inside of it. More than this at the beginning was like that in the level.
    private const float Touching = 0.0005f;

    private readonly Dictionary<ulong, float> _inside = [];
    private readonly Dictionary<ulong, Impact> _impacts = [];
    private readonly List<ulong> _finished = [];
    private readonly Dictionary<ulong, Meeting> _meetings = [];
    // Two that come apart for less than this and meet again as gently as nothing would bounce are still in the same hit: what comes to rest trembles a little.
    private const long Apart = 12;

    private readonly Dictionary<ulong, CollidablePair> _together = [];

    // When those that have come apart did so.
    private readonly Dictionary<ulong, long> _parted = [];
    private readonly Dictionary<MotionId, int> _numbers = [];
    private readonly List<MotionId> _whos = [];
    private readonly Dictionary<ulong, float> _coming = [];
    private Simulation _simulation = null!;
    private long _step;

    /// <summary>What is new in this step. What it is inside of from the start counts as at the beginning of the run, and is no hit.</summary>
    public HashSet<uint> Fresh { get; } = [];

    /// <summary>The number of somebody, for <see cref="Bodies" /> and <see cref="Fixed" />.</summary>
    public int NumberOf(MotionId who)
    {
        if (!_numbers.TryGetValue(who, out var number))
        {
            _numbers.Add(who, number = _whos.Count);
            _whos.Add(who);
        }

        return number;
    }

    /// <summary>Forgets everything about bodies and fixed pieces that are gone.</summary>
    public void Forget(HashSet<uint> gone)
    {
        if (gone.Count == 0)
        {
            return;
        }

        foreach (var key in _inside.Keys.Where(IsGone))
        {
            _inside.Remove(key);
        }

        foreach (var key in _impacts.Keys.Where(IsGone))
        {
            _impacts.Remove(key);
        }

        foreach (var (key, pair) in _together)
        {
            if (gone.Contains(pair.A.Packed) || gone.Contains(pair.B.Packed))
            {
                _loosely.Add(key);
            }
        }

        Fresh.ExceptWith(gone);

        bool IsGone(ulong key)
        {
            return gone.Contains((uint)(key >> 32)) || gone.Contains((uint)key);
        }
    }

    // Those that touched before one of them got another body. They still do if they are met again in the next step.
    private readonly HashSet<ulong> _loosely = [];

    /// <summary>Two that are near each other in this step.</summary>
    private readonly record struct Meeting(CollidablePair Pair, bool Touches, Vector3 Place, float Speed, bool IsNew);

    /// <summary>What has begun to touch in the last step. Only when <see cref="IsNoticing" />.</summary>
    public List<(MotionId A, MotionId B, Vector3 Place, float Speed)> Begun { get; } = [];

    /// <summary>Whether <see cref="Begun" /> is kept.</summary>
    public bool IsNoticing
    {
        get;
        set;
    }

    private struct Impact
    {
        public CollidablePair Pair;
        public Vector3 Offset, Normal;
        public float Speed, Bounciness;
        public long Step;
    }

    /// <summary>By the number of the body and of the fixed piece, with who it is, see <see cref="NumberOf" />.</summary>
    public List<(float Friction, float Bounciness, float Rolling, int Who)> Bodies { get; } = [];

    public List<(float Friction, float Bounciness, float Rolling, int Who)> Fixed { get; } = [];

    public void Use(Simulation simulation)
    {
        _simulation = simulation;
    }

    private (float Friction, float Bounciness, float Rolling, int Who) MatterOf(CollidableReference one)
    {
        return one.Mobility == CollidableMobility.Static ? Fixed[one.StaticHandle.Value] : Bodies[one.BodyHandle.Value];
    }

    public PairMaterialProperties Meet<TManifold>(CollidablePair pair, ref TManifold manifold, bool isOurs, out float bounciness, out float friction, out float rolling) where TManifold : unmanaged, IContactManifold<TManifold>
    {
        var (a, b) = (MatterOf(pair.A), MatterOf(pair.B));
        var key = ((ulong)pair.A.Packed << 32) | pair.B.Packed;
        var deepest = float.MinValue;
        for (var i = 0; i < manifold.Count; i++)
        {
            deepest = Math.Max(deepest, manifold.GetDepth(i));
        }

        if (IsNoticing && manifold.Count > 0)
        {
            var (offset, normal) = MiddleOf(ref manifold);
            var at = PlaceOf(pair.A) + offset;
            Meet(pair, a.Who, b.Who, deepest > -Near, at, Math.Max(0, Approach(pair, offset, normal)));
        }

        LetBeInside(key, IsFresh(pair), deepest, ref manifold);
        bounciness = Math.Max(a.Bounciness, b.Bounciness);
        friction = MathF.Sqrt(a.Friction * b.Friction);
        rolling = Math.Max(a.Rolling, b.Rolling);
        if (!isOurs && bounciness > 0 && manifold.Count > 0)
        {
            Notice(key, pair, bounciness, ref manifold);
        }

        // Stiff, but slower than the parts of a step. What gets into something else on the way is not shot out of it.
        return new PairMaterialProperties(friction, 0.3f, new SpringSettings(90, 1));
    }

    // Somebody can consist of several bodies, and a ground of many patches. It is one hit all the same, where it is hardest.
    private void Meet(CollidablePair pair, int a, int b, bool touches, Vector3 at, float speed)
    {
        var who = a < b ? ((ulong)a << 32) | (uint)b : ((ulong)b << 32) | (uint)a;
        ref var meeting = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(_meetings, who, out var isKnown);
        var isNew = IsFresh(pair) && (!isKnown || meeting.IsNew);
        if (!isKnown || (touches, speed).CompareTo((meeting.Touches, meeting.Speed)) > 0)
        {
            meeting = new Meeting(pair, touches, at, speed, isNew);
        }
        else
        {
            meeting = meeting with { IsNew = isNew };
        }
    }

    private bool IsFresh(CollidablePair pair)
    {
        return _step == 0 || (Fresh.Count > 0 && (Fresh.Contains(pair.A.Packed) || Fresh.Contains(pair.B.Packed)));
    }

    // Walls that share a corner, and all else that is inside each other when the run begins, is taken to be just touching that deep. It stays as it is until
    // something moves it apart, and then it counts as everything else.
    private void LetBeInside<TManifold>(ulong key, bool isNew, float deepest, ref TManifold manifold) where TManifold : unmanaged, IContactManifold<TManifold>
    {
        if (isNew && deepest > Touching)
        {
            _inside[key] = deepest;
        }
        else if (_inside.Count == 0 || !_inside.TryGetValue(key, out var before))
        {
            return;
        }
        else if (deepest <= Touching)
        {
            _inside.Remove(key);
            return;
        }
        else
        {
            _inside[key] = Math.Min(before, deepest);
        }

        var allowed = _inside[key];
        for (var i = 0; i < manifold.Count; i++)
        {
            TManifold.GetDepthReference(ref manifold, i) -= allowed;
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Bouncing. The library has only springs for it, whose height depends on the length of a step. So here it is done as in a textbook: the speed at which two
    // things hit each other is remembered, and when the contact has stopped them, they get the part of it back that their materials say.
    // ---------------------------------------------------------------------------------------------------------

    private void Notice<TManifold>(ulong key, CollidablePair pair, float bounciness, ref TManifold manifold) where TManifold : unmanaged, IContactManifold<TManifold>
    {
        var (offset, normal) = MiddleOf(ref manifold);
        if (normal == Vector3.Zero)
        {
            return;
        }

        var speed = Approach(pair, offset, normal);
        ref var impact = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(_impacts, key, out var isKnown);
        impact = new Impact { Pair = pair, Offset = offset, Normal = normal, Bounciness = bounciness, Step = _step, Speed = isKnown ? Math.Max(impact.Speed, speed) : speed };
    }

    private static (Vector3 Offset, Vector3 Normal) MiddleOf<TManifold>(ref TManifold manifold) where TManifold : unmanaged, IContactManifold<TManifold>
    {
        var (offset, normal) = (Vector3.Zero, Vector3.Zero);
        for (var i = 0; i < manifold.Count; i++)
        {
            manifold.GetContact(i, out var own, out var direction, out _, out _);
            (offset, normal) = (offset + own, normal + direction);
        }

        return (offset / manifold.Count, normal.LengthSquared() < 1e-6f ? Vector3.Zero : Vector3.Normalize(normal));
    }

    // A pair that is not there in a step has come apart, or both of them sleep.
    private void CompareMeetings()
    {
        Begun.Clear();
        foreach (var (key, meeting) in _meetings)
        {
            if (!meeting.Touches)
            {
                Part(key);
                _coming[key] = meeting.Speed;
                continue;
            }

            var isKnown = !_together.TryAdd(key, meeting.Pair);
            _together[key] = meeting.Pair;
            _loosely.Remove(key);
            if (!isKnown && !meeting.IsNew)
            {
                // When they touch, the contact may already have stopped them. How hard it was is what they had just before.
                var speed = Math.Max(meeting.Speed, _coming.GetValueOrDefault(key));
                if (speed >= LeastBounce || !_parted.TryGetValue(key, out var parted) || _step - parted > Apart)
                {
                    Begun.Add((_whos[(int)(key >> 32)], _whos[(int)(uint)key], meeting.Place, speed));
                }
            }

            _parted.Remove(key);
        }

        foreach (var key in _loosely)
        {
            _together.Remove(key);
        }

        _loosely.Clear();
        foreach (var (key, pair) in _together)
        {
            if (!_meetings.ContainsKey(key) && (IsAwake(pair.A) || IsAwake(pair.B)))
            {
                Part(key);
            }
        }

        foreach (var (key, step) in _parted)
        {
            if (_step - step > Apart)
            {
                _parted.Remove(key);
            }
        }

        foreach (var key in _coming.Keys)
        {
            if (_together.ContainsKey(key) || !_meetings.ContainsKey(key))
            {
                _coming.Remove(key);
            }
        }

        _meetings.Clear();
    }

    private void Part(ulong key)
    {
        if (_together.Remove(key))
        {
            _parted[key] = _step;
        }
    }

    private bool IsAwake(CollidableReference one)
    {
        return one.Mobility == CollidableMobility.Dynamic && _simulation.Bodies[one.BodyHandle].Awake;
    }

    /// <summary>Called after each step.</summary>
    public void Bounce()
    {
        if (IsNoticing)
        {
            CompareMeetings();
        }

        foreach (var (key, impact) in _impacts)
        {
            if (impact.Step != _step || impact.Speed < LeastBounce)
            {
                _finished.Add(key); // They missed each other, or lie on each other.
                continue;
            }

            var left = Approach(impact.Pair, impact.Offset, impact.Normal);
            if (left > impact.Speed * 0.1f)
            {
                continue; // Not there yet.
            }

            _finished.Add(key);
            var missing = impact.Bounciness * impact.Speed + left;
            if (missing > 0)
            {
                Push(impact, missing);
            }
        }

        foreach (var key in _finished)
        {
            _impacts.Remove(key);
        }

        _finished.Clear();
        Fresh.Clear();
        _step++;
    }

    // How fast they come nearer to each other. The normal points from B to A.
    private float Approach(CollidablePair pair, Vector3 offset, Vector3 normal)
    {
        var at = PlaceOf(pair.A) + offset;
        return -Vector3.Dot(SpeedAt(pair.A, at) - SpeedAt(pair.B, at), normal);
    }

    private Vector3 PlaceOf(CollidableReference one)
    {
        return one.Mobility == CollidableMobility.Static ? _simulation.Statics[one.StaticHandle].Pose.Position : _simulation.Bodies[one.BodyHandle].Pose.Position;
    }

    private Vector3 SpeedAt(CollidableReference one, Vector3 point)
    {
        if (one.Mobility == CollidableMobility.Static)
        {
            return Vector3.Zero;
        }

        var body = _simulation.Bodies[one.BodyHandle];
        return body.Velocity.Linear + Vector3.Cross(body.Velocity.Angular, point - body.Pose.Position);
    }

    private void Push(in Impact impact, float speed)
    {
        var at = PlaceOf(impact.Pair.A) + impact.Offset;
        var give = Give(impact.Pair.A, at, impact.Normal) + Give(impact.Pair.B, at, impact.Normal);
        if (give <= 0)
        {
            return;
        }

        var push = impact.Normal * (speed / give);
        Apply(impact.Pair.A, at, push);
        Apply(impact.Pair.B, at, -push);
    }

    // How much faster a point of it gets from a push of 1.
    private float Give(CollidableReference one, Vector3 at, Vector3 direction)
    {
        if (one.Mobility != CollidableMobility.Dynamic)
        {
            return 0;
        }

        var body = _simulation.Bodies[one.BodyHandle];
        var arm = at - body.Pose.Position;
        body.ComputeInverseInertia(out var inertia);
        Symmetric3x3.TransformWithoutOverlap(Vector3.Cross(arm, direction), inertia, out var turn);
        return body.LocalInertia.InverseMass + Vector3.Dot(Vector3.Cross(turn, arm), direction);
    }

    private void Apply(CollidableReference one, Vector3 at, Vector3 push)
    {
        if (one.Mobility == CollidableMobility.Dynamic)
        {
            var body = _simulation.Bodies[one.BodyHandle];
            body.ApplyImpulse(push, at - body.Pose.Position);
        }
    }
}

/// <summary>Hands the questions of the library on to the book.</summary>
internal readonly struct Contacts(ContactBook book, MachineTouches touches) : INarrowPhaseCallbacks
{
    public void Initialize(Simulation simulation)
    {
        book.Use(simulation);
    }

    public bool AllowContactGeneration(int worker, CollidableReference a, CollidableReference b, ref float speculativeMargin)
    {
        return a.Mobility == CollidableMobility.Dynamic || b.Mobility == CollidableMobility.Dynamic || touches.CanTouch(a, b);
    }

    public bool AllowContactGeneration(int worker, CollidablePair pair, int childA, int childB)
    {
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool ConfigureContactManifold<TManifold>(int worker, CollidablePair pair, ref TManifold manifold, out PairMaterialProperties material)
        where TManifold : unmanaged, IContactManifold<TManifold>
    {
        var isOurs = touches.Handles(pair);
        material = book.Meet(pair, ref manifold, isOurs, out var bounciness, out var friction, out var rolling);
        touches.Meet(pair, ref manifold, isOurs, friction, bounciness, rolling);
        return !isOurs;
    }

    public bool ConfigureContactManifold(int worker, CollidablePair pair, int childA, int childB, ref ConvexContactManifold manifold)
    {
        return true;
    }

    public void Dispose()
    {
    }
}

/// <summary>Weight, what machines push with, and the air when there is any.</summary>
internal struct Falling(MachineTouches touches, Blown blown) : IPoseIntegratorCallbacks
{
    public const float Gravity = 9.81f;

    private Vector<float> _change;

    public readonly AngularIntegrationMode AngularIntegrationMode => AngularIntegrationMode.ConserveMomentum;

    // Also what falls freely goes in the small parts of a step, so that it falls as the formula says.
    public readonly bool AllowSubstepsForUnconstrainedBodies => true;

    public readonly bool IntegrateVelocityForKinematics => false;

    public readonly void Initialize(Simulation simulation)
    {
        blown.Use(simulation);
    }

    public void PrepareForIntegration(float dt)
    {
        _change = new Vector<float>(-Gravity * dt);
    }

    public readonly void IntegrateVelocity(Vector<int> bodyIndices, Vector3Wide position, QuaternionWide orientation, BodyInertiaWide localInertia, Vector<int> integrationMask,
        int workerIndex, Vector<float> dt, ref BodyVelocityWide velocity)
    {
        velocity.Linear.Y += _change;
        if (touches.IsPushing)
        {
            touches.Push(bodyIndices, ref velocity);
        }

        if (blown.IsBlowing)
        {
            blown.Push(bodyIndices, dt, ref velocity);
        }
    }
}
