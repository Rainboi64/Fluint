//
// LevelMotion.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Input;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;

namespace Fluint.Layer.Machines;

public enum MotionState
{
    /// <summary>Everything is where the level says.</summary>
    Stopped,

    /// <summary>Time goes on.</summary>
    Playing,

    /// <summary>The parts are where the run or a person has moved them, and time stands still.</summary>
    Paused
}

/// <summary>A part that moves: one object, or a group with all that is in it.</summary>
/// <param name="Id">Of the object or the group.</param>
/// <param name="Objects">Everything with a place of its own that moves with it.</param>
/// <param name="IsLoose">It falls and collides, see <see cref="Loose" />. Otherwise joints move it.</param>
public sealed record MovingPart(StableId Id, IReadOnlyList<Entity> Objects, bool IsLoose = false)
{
    /// <summary>
    ///     One of the others that a <see cref="Repeat" /> shows, when each falls by itself: which of its <see cref="RepeatContent.Places" />. <see cref="Objects" /> is
    ///     the repeat then, and <see cref="Id" /> is of nothing in the level. Null for everything else.
    /// </summary>
    public int? Copy
    {
        get;
        init;
    }

    /// <summary>For a part that joints move: the number of its machine, which is everything that is joined with it. Parts of one machine never touch each other. -1 for all others.</summary>
    public int Machine
    {
        get;
        init;
    } = -1;

    /// <summary>
    ///     For a part that joints move: nothing joins its machine to the level, so it falls and rolls as a whole and touches everything. Such a part has a <see cref="Speed" />, like a
    ///     loose one, and can be <see cref="IsAsleep" />.
    /// </summary>
    public bool IsFree
    {
        get;
        init;
    }

    /// <summary>For one part of each machine that <see cref="IsFree" />: the others are joined to it, directly or by others in between, and nothing says where it is but itself.</summary>
    public bool Carries
    {
        get;
        init;
    }

    /// <summary>From where it is in the level to where it is now.</summary>
    public RigidMotion Motion
    {
        get;
        private set;
    } = RigidMotion.None;

    /// <summary>For a part that joints move: <see cref="Motion" /> before the step that is being made, or the last one that was made.</summary>
    public RigidMotion Before
    {
        get;
        private set;
    } = RigidMotion.None;

    /// <summary>For a loose part and one that <see cref="IsFree" />: how fast its centre of mass moves, in metres per second.</summary>
    public Double3 Speed
    {
        get;
        private set;
    }

    /// <summary>For the same: the axis it turns about, as long as it is fast, in radians per second.</summary>
    public Double3 Turning
    {
        get;
        private set;
    }

    /// <summary>For the same: it has come to rest, and nothing is calculated for it until something touches it.</summary>
    public bool IsAsleep
    {
        get;
        private set;
    }

    /// <summary>
    ///     For a part that joints move: its machine feels its weight, so it gives way when something pushes it, and <see cref="IMachines.StepTogether" /> moves
    ///     it. Until it has done that, <see cref="Motion" /> is where the part would go if nothing were in the way. Only for the <see cref="IMover" /> whose
    ///     part it is.
    /// </summary>
    public bool FeelsWeight
    {
        get;
        set;
    }

    /// <summary>A script moves it, maybe only every few steps. Loose things meet it as if it went evenly from one place to the next.</summary>
    public bool GoesEvenly
    {
        get;
        init;
    }

    /// <summary>Goes up when it has moved.</summary>
    public long Version
    {
        get;
        private set;
    }

    /// <summary>For a part that joints move: how fast a point of it moves, from the last step. The point is where it is in the level at rest.</summary>
    public Double3 SpeedAt(Double3 atRest)
    {
        return (Motion.Moved(atRest) - Before.Moved(atRest)) / LevelMotion.TimeStep;
    }

    /// <summary>For the same: how fast a point of it moves. The point is in the world, where it is now.</summary>
    public Double3 SpeedOf(Double3 point)
    {
        return Speed + Double3.Cross(Turning, point - Middle);
    }

    /// <summary>For the same: where its centre of mass is now, in the world.</summary>
    public Double3 Middle
    {
        get;
        private set;
    }

    /// <summary>Says where it is now. Only for the <see cref="IMover" /> whose part it is.</summary>
    public void Move(in RigidMotion motion, Double3 speed = default, Double3 turning = default, bool isAsleep = false, Double3 middle = default)
    {
        if (motion != Motion)
        {
            Motion = motion;
            Version++;
        }

        (Speed, Turning, IsAsleep, Middle) = (speed, turning, isAsleep, middle);
    }

    /// <summary>
    ///     For one that <see cref="IsFree" />: something comes near it, or what it stood on goes away, so its machine has to be calculated again. For whoever knows what is around it.
    /// </summary>
    public void Wake()
    {
        IsAsleep = false;
    }

    internal void Settle()
    {
        Before = Motion;
    }
}

/// <summary>Who moves or stands somewhere while a level runs.</summary>
/// <param name="Object">An object or a group of the level. None for a thing.</param>
/// <param name="Thing">Otherwise the number of a <see cref="StageThing" />, or that by which several of them fall as one piece.</param>
public readonly record struct MotionId(StableId Object, int Thing = -1)
{
    public static MotionId Of(int thing)
    {
        return new MotionId(StableId.None, thing);
    }
}

/// <summary>Somebody pushes something loose.</summary>
/// <param name="What">Which one.</param>
/// <param name="Speed">How much faster it gets, whatever it weighs, in metres per second.</param>
/// <param name="Turning">How much faster it turns, as an axis in radians per second.</param>
public readonly record struct Push(MotionId What, Vector3 Speed, Vector3 Turning);

/// <summary>A hand that holds something while the level runs. See <see cref="ILevelHand" />.</summary>
/// <param name="What">What it holds.</param>
/// <param name="AtRest">Where it holds it: the place from which <see cref="LevelMotion.WayOf" /> leads to where that point is now.</param>
/// <param name="Target">Where that point should go, in the world.</param>
public sealed record MotionHand(MotionId What, Double3 AtRest, Double3 Target);

/// <summary>Something is thrown.</summary>
/// <param name="What">Which one.</param>
/// <param name="AtRest">A point of it, as in <see cref="MotionHand" />.</param>
/// <param name="Speed">How fast that point should move then, in metres per second.</param>
public readonly record struct Throw(MotionId What, Double3 AtRest, Double3 Speed);

/// <summary>Two things have begun to touch. One of them at least is loose.</summary>
/// <param name="One">An object or a group of the level, or a thing.</param>
/// <param name="Other">The other one.</param>
/// <param name="Place">Where, in the world.</param>
/// <param name="Speed">How fast they came together, in metres per second.</param>
public readonly record struct Touch(MotionId One, MotionId Other, Vector3 Place, double Speed);

/// <summary>What a joint does at the moment. All in radians, metres and steps, in the direction of the joint's axis.</summary>
/// <param name="Value">How far it has turned or moved since the machine stood still. A hinge keeps counting after a whole turn.</param>
/// <param name="Around">For gears and cables: how far the line between the two has turned, which also keeps counting.</param>
/// <param name="From">For a motor: the value when it got its speed.</param>
/// <param name="Since">For a motor: the step when it got its speed. Its value is calculated from there, so that no errors add up.</param>
/// <param name="Speed">For a motor: per second. Null without a motor.</param>
/// <param name="IsSet">The speed was set from outside and not by the level. See <see cref="IMachines.SetSpeed" />.</param>
/// <param name="Rate">In a machine that feels its weight: how fast <paramref name="Value" /> changes, per second.</param>
/// <param name="Forces">In a machine that feels its weight: the forces in the last step. Otherwise null.</param>
/// <param name="Taken">In a machine that somebody holds, or has let go a short time ago. Otherwise null. Then <paramref name="Rate" /> counts in every machine.</param>
/// <param name="HasLetGo">The motor has let go and does nothing any more, see <see cref="Motor.LetsGo" />.</param>
/// <param name="To">For a motor that goes to a place: where that is.</param>
/// <param name="Friction">Set from outside, see <see cref="IMachines.SetFriction" />. Null when it is what the level says.</param>
public readonly record struct JointState(double Value, double Around = 0, double From = 0, long Since = 0, double? Speed = null, bool IsSet = false, double Rate = 0, JointForces? Forces = null, TakenJoint? Taken = null,
    bool HasLetGo = false, double? To = null, double? Friction = null);

/// <summary>A joint whose machine a hand has taken from its motors.</summary>
/// <param name="LetGo">The step in which it was let go, or null while it is held.</param>
/// <param name="Rate">How fast the joint moved then.</param>
public readonly record struct TakenJoint(long? LetGo, double Rate);

/// <summary>The forces in a joint, each as the middle of one step.</summary>
/// <param name="Motor">What the motor gives, positive in the direction of the joint: a turning force in N·m for a hinge, a force in N for a slider. 0 without a motor.</param>
/// <param name="Most">The most that the motor has given since the level stood still, without a sign.</param>
/// <param name="Load">
///     In N. For a hinge, a slider and a fixed joint how hard the two parts pull or push at each other, for gears the force between two teeth along their
///     circles, and for a cable how hard it is pulled; less than 0 when it would have to push. For a cam how hard the outline pushes the part, 0 while they do not touch.
/// </param>
/// <param name="Gap">For a cam: how far the part is away from the outline, in metres. 0 while they touch.</param>
public readonly record struct JointForces(double Motor, double Most, double Load, double Gap = 0);

/// <summary>
///     Where the moving parts of a level are while it runs, joined ones and loose ones. It is not part of the level: never saved, never undone, and it does not
///     mark the level as changed. <see cref="LevelDocument.PoseOf" /> always tells where something is at rest, and
///     <see cref="PoseOf" /> where it is now.
/// </summary>
/// <remarks>It is plain data, so the level goes on running when the modules that move it are replaced. <see cref="ILevelRunner" /> and the movers change it, everyone else only reads it.</remarks>
public sealed class LevelMotion
{
    /// <summary>The time from one step to the next in seconds. It never depends on the computer or on how fast pictures are drawn.</summary>
    public const double TimeStep = 1.0 / 120;

    /// <summary>In so many equal parts a step is calculated where things push each other. A machine that is fast or has a stiff spring divides each of them further, for itself.</summary>
    public const int PartsOfStep = 4;

    private readonly HashSet<Entity> _covered = [];
    private readonly Dictionary<Entity, MovingPart> _partOf = [];

    // Those of a repeat that move by themselves, by their place in it.
    private readonly Dictionary<Entity, MovingPart?[]> _copies = [];
    private readonly SortedDictionary<int, StageThing> _things = [];
    private readonly Dictionary<string, LevelField> _fields = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

    private readonly Dictionary<Entity, Dictionary<Type, object?>> _properties = [];

    private readonly List<Push> _pushes = [];
    private List<Throw> _throws = [], _throwsNext = [];
    private List<Touch> _touches = [], _touchesBefore = [];

    // Which keys are held, from which step on. Those before _nextKeys have been carried out.
    private readonly List<KeyMoment> _keyMoments = [];
    private int _nextKeys;
    private MotionId? _taken;

    // The versions of all parts together, when they were shown last.
    private long _moved;
    private bool _isInStep;

    /// <summary>Whether a step is being made now. Then nothing else can have changed the level, and everybody shows where things are after it.</summary>
    public bool IsInStep => _isInStep;

    internal LevelMotion()
    {
    }

    public MotionState State
    {
        get;
        private set;
    }

    /// <summary>How many steps have gone by since the level stood still.</summary>
    public long Step
    {
        get;
        private set;
    }

    /// <summary>The time on the level's own clock, in seconds.</summary>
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

    /// <summary>All parts that move, whether or not they do so at the moment. None while the level is stopped.</summary>
    public IReadOnlyList<MovingPart> Parts
    {
        get;
        private set;
    } = [];

    /// <summary>By joint. Empty while the level is stopped.</summary>
    public IReadOnlyDictionary<StableId, JointState> Joints
    {
        get;
        private set;
    } = new Dictionary<StableId, JointState>();

    /// <summary>Why the level was paused or stopped by themselves, as a sentence, or null.</summary>
    public string? Message
    {
        get;
        private set;
    }

    /// <summary>What is only there while the level runs, by number. See <see cref="StageThing" />.</summary>
    public IReadOnlyCollection<StageThing> Things => _things.Values;

    /// <summary>What the values of cells are while the level runs, by their names. Ask <see cref="LevelValues" />, which also knows them when it does not run.</summary>
    public IReadOnlyDictionary<string, LevelField> Fields => _fields;

    /// <summary>What the values are that the level has one of, as JSON, by their names, while it runs.</summary>
    public IReadOnlyDictionary<string, string> Values => _values;

    /// <summary>Puts the cells of a value there. Only for the mover that calculates them; from then on it changes them and says so to the field itself.</summary>
    public void Put(LevelField field)
    {
        _fields[field.Name] = field;
        PartsVersion++;
    }

    /// <summary>Says what a value is that the level has one of. Only for the mover that calculates it.</summary>
    public void Put(string value, string json)
    {
        _values[value] = json;
    }

    /// <summary>
    ///     Goes up when a component of an object is not what it was, see <see cref="Put(Entity, Type, object)" />. Whoever calculates with components compares it, and asks
    ///     <see cref="LevelDocument.TryGetNow{T}" /> for them.
    /// </summary>
    public long PropertiesVersion
    {
        get;
        private set;
    }

    /// <summary>Says what a component of an object is while the level runs. The level itself keeps its own.</summary>
    /// <param name="entity">Which object.</param>
    /// <param name="type">The type of the component.</param>
    /// <param name="value">What it is now, or null when the object does not have it.</param>
    public void Put(Entity entity, Type type, object? value)
    {
        if (!_properties.TryGetValue(entity, out var known))
        {
            _properties.Add(entity, known = []);
        }

        if (!known.TryGetValue(type, out var before) || !Equals(before, value))
        {
            known[type] = value;
            PropertiesVersion++;
        }
    }

    /// <summary>Whether a component of an object is not what the level says, and what it is then. Null when the object does not have it now.</summary>
    public bool IsChanged(Entity entity, Type type, out object? value)
    {
        value = null;
        return _properties.Count > 0 && _properties.TryGetValue(entity, out var known) && known.TryGetValue(type, out value);
    }

    /// <summary>Whether anything was said about the components of an object.</summary>
    public bool IsChanged(Entity entity)
    {
        return _properties.ContainsKey(entity);
    }

    /// <summary>Whether anybody wants to know about <see cref="Touches" />. Nobody has to notice them otherwise.</summary>
    public bool AreTouchesWanted
    {
        get;
        set;
    }

    /// <summary>What began to touch in the last step that was made, always in the same order.</summary>
    public IReadOnlyList<Touch> Touches => _touchesBefore;

    /// <summary>Says that two things have begun to touch. Only for the mover that calculates it.</summary>
    public void Add(in Touch touch)
    {
        _touches.Add(touch);
    }

    /// <summary>
    ///     Whether somebody has to know after each step where what is loose is, and not only when a picture is drawn. Otherwise what they do would depend on how fast
    ///     that happens.
    /// </summary>
    public bool ArePlacesWanted
    {
        get;
        set;
    }

    /// <summary>What was pushed in the step that is being made. The mover that lets things fall carries it out.</summary>
    public IReadOnlyList<Push> Pushes => _pushes;

    /// <summary>Pushes something loose, in this step. What is not loose does not notice.</summary>
    public void Add(in Push push)
    {
        _pushes.Add(push);
    }

    /// <summary>What is held by hand, or null. Each mover pulls it when it is one of its own. Only <see cref="ILevelHand" /> changes it.</summary>
    public MotionHand? Hand
    {
        get;
        private set;
    }

    /// <summary>What is thrown in the step that is being made.</summary>
    public IReadOnlyList<Throw> Throws => _throws;

    /// <summary>Holds something else, or nothing. Only for the <see cref="ILevelHand" />.</summary>
    public void Hold(MotionHand? hand)
    {
        Hand = hand;
    }

    /// <summary>Throws something in the next step. Only for the <see cref="ILevelHand" />.</summary>
    public void Add(in Throw thrown)
    {
        _throwsNext.Add(thrown);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Keys
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>What is taken over with the keyboard, or null. <see cref="ILevelKeys" /> changes it from outside, and scripts change it with <see cref="TakeOver" />.</summary>
    public MotionId? Taken
    {
        get
        {
            for (var i = _keyMoments.Count - 1; i >= _nextKeys; i--)
            {
                if (_keyMoments[i].Step <= Step && _keyMoments[i].Take is { } take)
                {
                    return take.What;
                }
            }

            return _taken;
        }
    }

    /// <summary>What is taken over in the step that is being made. What somebody does between two steps only counts from the next one on.</summary>
    public MotionId? TakenInStep => _taken;

    /// <summary>Whether a script has taken over what <see cref="Taken" /> says. Then the keyboard of the person at the screen comes along by itself.</summary>
    public bool IsTakenByScript
    {
        get;
        private set;
    }

    /// <summary>The keys that are held in the step that is being made, or were in the last one.</summary>
    public ImmutableArray<Key> Keys
    {
        get;
        private set;
    } = [];

    /// <summary>Goes up when other keys are held, or something else is taken over. So whoever listens has nothing to do in all other steps.</summary>
    public long KeysVersion
    {
        get;
        private set;
    }

    /// <summary>How the view should go along with something, or null when no script says it. It counts until something else is taken over.</summary>
    public MotionCamera? Camera
    {
        get;
        set;
    }

    /// <summary>What was done from outside in this run and what is planned, in the order of the steps. The same moments in another run of the same level give the same result.</summary>
    public IReadOnlyList<KeyMoment> KeyMoments => _keyMoments;

    /// <summary>What is held after a step that has not been made yet, as far as it is known now.</summary>
    public ImmutableArray<Key> KeysAfter(long step)
    {
        for (var i = _keyMoments.Count - 1; i >= _nextKeys; i--)
        {
            if (_keyMoments[i].Step <= step)
            {
                return _keyMoments[i].Keys;
            }
        }

        return Keys;
    }

    /// <summary>From the next step on this is taken over, or with null given back. No key is held then, and nothing is planned. Only for the <see cref="ILevelKeys" />.</summary>
    public void Take(MotionId? what)
    {
        Forget();
        _keyMoments.Add(new KeyMoment(Step, new KeyTake(what), []));
    }

    /// <summary>From the next step on this is held, and nothing else is planned. Only for the <see cref="ILevelKeys" />.</summary>
    public void Press(ImmutableArray<Key> keys)
    {
        var take = _keyMoments.Find(moment => moment.Step == Step)?.Take;
        Forget();
        if (take != null || !KeysAfter(Step).AsSpan().SequenceEqual(keys.AsSpan()))
        {
            _keyMoments.Add(new KeyMoment(Step, take, keys));
        }
    }

    // All that is for steps that have not been made yet.
    private void Forget()
    {
        _keyMoments.RemoveAll(moment => moment.Step >= Step);
        _nextKeys = Math.Min(_nextKeys, _keyMoments.Count);
    }

    /// <summary>Plans what is held after a step that has not been made yet, in place of what was planned for the same one. Only for the <see cref="ILevelKeys" />.</summary>
    public void Plan(KeyMoment moment)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(moment.Step, Step);
        var at = _keyMoments.FindIndex(other => other.Step >= moment.Step);
        if (at >= 0 && _keyMoments[at] is var old && old.Step == moment.Step)
        {
            _keyMoments[at] = moment with { Take = moment.Take ?? old.Take };
        }
        else
        {
            _keyMoments.Insert(at < 0 ? _keyMoments.Count : at, moment);
        }

        _nextKeys = Math.Min(_nextKeys, _keyMoments.Count(other => other.Step < Step));
    }

    /// <summary>Goes on to the keys that count for the step after this one. Only for the <see cref="ILevelRunner" />.</summary>
    public void NextKeys(long step)
    {
        for (; _nextKeys < _keyMoments.Count && _keyMoments[_nextKeys].Step <= step; _nextKeys++)
        {
            var moment = _keyMoments[_nextKeys];
            if (moment.Take is { } take)
            {
                (_taken, IsTakenByScript, Camera) = (take.What, false, null);
            }

            Keys = moment.Keys;
            KeysVersion++;
        }
    }

    /// <summary>A script takes something over, or with null gives it back. Those who hear it do so in the next step. Only for the mover that runs scripts, in a step.</summary>
    public void TakeOver(MotionId? what)
    {
        if (_taken == what)
        {
            return;
        }

        (_taken, IsTakenByScript, Camera) = (what, what != null, null);
        // Whoever still holds a key when nobody hears it has to press it again.
        Keys = what == null ? [] : Keys;
        KeysVersion++;
    }

    /// <summary>What an object moves with, if a hand can move that, or null. What goes where a script says obeys nobody else.</summary>
    public MotionId? MoverOf(Entity entity)
    {
        return MoverOf(PartOf(entity));
    }

    /// <inheritdoc cref="MoverOf(Entity)" />
    public static MotionId? MoverOf(MovingPart? part)
    {
        return part is null or { GoesEvenly: true } ? null : new MotionId(part.Id);
    }

    /// <inheritdoc cref="MoverOf(Entity)" />
    public MotionId? MoverOf(StageThing thing)
    {
        return thing.IsLoose ? MotionId.Of(thing.FallsWith!.Value) : thing is { IsOnlyLook: true, Owner: { } owner } ? MoverOf(owner) : null;
    }

    /// <summary>
    ///     From where something is at rest to where it is now, or null when it is not there or no hand can move it. For things that a script has made it leads from how the
    ///     first of them sees itself.
    /// </summary>
    public RigidMotion? WayOf(MotionId what)
    {
        if (!what.Object.IsNone)
        {
            foreach (var part in Parts)
            {
                if (part.Id == what.Object)
                {
                    return part.GoesEvenly ? null : part.Motion;
                }
            }

            return null;
        }

        foreach (var thing in _things.Values)
        {
            if (thing.IsLoose && thing.FallsWith == what.Thing)
            {
                return RigidMotion.Of(thing.Pose);
            }
        }

        return null;
    }

    /// <summary>How many of <see cref="Things" /> are loose.</summary>
    public int LooseThings
    {
        get;
        private set;
    }

    /// <summary>The objects that <see cref="IsCovered" /> is true for.</summary>
    public IReadOnlyCollection<Entity> Covered => _covered;

    /// <summary>Whether an object of the level is not to be seen now, because it is gone or things are there in its place.</summary>
    public bool IsCovered(Entity entity)
    {
        return _covered.Contains(entity);
    }

    /// <summary>The objects that are gone, or in whose place things go their own way. What only looks different is still there, and is not among them.</summary>
    public HashSet<Entity> Replaced()
    {
        HashSet<Entity> replaced = [.. _covered];
        if (replaced.Count > 0)
        {
            replaced.ExceptWith(_things.Values.Where(thing => thing is { IsOnlyLook: true, Owner: not null }).Select(thing => thing.Owner!.Value));
        }

        return replaced;
    }

    /// <summary>The part that one of the others of a repeat moves with, or null.</summary>
    /// <param name="repeat">The repeat.</param>
    /// <param name="copy">Which of its <see cref="RepeatContent.Places" />.</param>
    public MovingPart? PartOfCopy(Entity repeat, int copy)
    {
        return _copies.TryGetValue(repeat, out var parts) ? parts.ElementAtOrDefault(copy) : PartOf(repeat);
    }

    /// <summary>Those of the others of a repeat that move by themselves. Empty when they do not, or move together.</summary>
    public IEnumerable<MovingPart> CopiesOf(Entity repeat)
    {
        return _copies.GetValueOrDefault(repeat)?.OfType<MovingPart>() ?? [];
    }

    /// <summary>The part that an object moves with, or null. For a repeat whose copies move by themselves it is null.</summary>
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
        Clear();
        foreach (var copies in parts.Where(part => part.Copy != null).GroupBy(part => part.Objects[0]))
        {
            var known = _copies[copies.Key] = new MovingPart?[copies.Max(part => part.Copy!.Value) + 1];
            foreach (var part in copies)
            {
                known[part.Copy!.Value] = part;
            }
        }

        foreach (var part in parts.Where(part => part.Copy == null))
        {
            foreach (var entity in part.Objects)
            {
                _partOf[entity] = part;
            }
        }

        _moved = 0;
        (Parts, Joints, Step, State, Message) = (parts, new Dictionary<StableId, JointState>(), 0, MotionState.Paused, null);
        Version++;
        PartsVersion++;
    }

    /// <summary>Adds a part that nobody knew at the beginning would move.</summary>
    public void Add(MovingPart part)
    {
        foreach (var entity in part.Objects)
        {
            _partOf[entity] = part;
        }

        Parts = [.. Parts, part];
        PartsVersion++;
    }

    /// <summary>Puts a thing there, in place of the one with the same number.</summary>
    public void Put(StageThing thing)
    {
        LooseThings += (thing.IsLoose ? 1 : 0) - (_things.GetValueOrDefault(thing.Number)?.IsLoose == true ? 1 : 0);
        _things[thing.Number] = thing;
        PartsVersion++;
    }

    /// <summary>Takes a thing away.</summary>
    public void Take(int number)
    {
        if (_things.Remove(number, out var thing))
        {
            LooseThings -= thing.IsLoose ? 1 : 0;
            PartsVersion++;
        }
    }

    /// <summary>An object of the level is not to be seen until the level stops, or is there again.</summary>
    public void Cover(Entity entity, bool isCovered = true)
    {
        if (isCovered ? _covered.Add(entity) : _covered.Remove(entity))
        {
            PartsVersion++;
        }
    }

    private void Clear()
    {
        _partOf.Clear();
        _copies.Clear();
        _covered.Clear();
        _things.Clear();
        PropertiesVersion += _properties.Count > 0 ? 1 : 0;
        _properties.Clear();
        _fields.Clear();
        _values.Clear();
        _touches.Clear();
        _touchesBefore.Clear();
        _pushes.Clear();
        _throws.Clear();
        _throwsNext.Clear();
        _keyMoments.Clear();
        (Hand, Keys, _nextKeys, _isInStep) = (null, [], 0, false);
        (_taken, IsTakenByScript, Camera) = (null, false, null);
        LooseThings = 0;
        (AreTouchesWanted, ArePlacesWanted) = (false, false);
    }

    /// <summary>What each joint does now. Only for the mover that has joints.</summary>
    public void SetJoints(IReadOnlyDictionary<StableId, JointState> joints)
    {
        Joints = joints;
    }

    /// <summary>
    ///     Called before each step: from here on <see cref="MovingPart.Before" /> is where everything is now. In the middle of a step, for whoever gives a motor another speed there, it is
    ///     only that: what was pushed, thrown and touched still counts.
    /// </summary>
    public void BeginStep()
    {
        if (!_isInStep)
        {
            (_touches, _touchesBefore) = (_touchesBefore, _touches);
            _touches.Clear();
            _pushes.Clear();
            _throws.Clear();
            (_throws, _throwsNext) = (_throwsNext, _throws);
        }

        foreach (var part in Parts)
        {
            // What is loose knows its speed, and says where it is only after the last of several steps.
            if (!part.IsLoose)
            {
                part.Settle();
            }
        }
    }

    /// <summary>A step is being made, or is done. Only for the <see cref="ILevelRunner" />.</summary>
    public void BeInStep(bool isInStep)
    {
        _isInStep = isInStep;
    }

    /// <summary>Lets everybody see where the parts are now.</summary>
    /// <param name="step">See <see cref="Step" />.</param>
    public void Show(long step)
    {
        Step = step;
        var moved = 0L;
        foreach (var part in Parts)
        {
            moved += part.Version;
        }

        foreach (var thing in _things.Values)
        {
            moved += thing.Version;
        }

        foreach (var field in _fields.Values)
        {
            moved += field.Version;
        }

        if (moved != _moved)
        {
            _moved = moved;
            Version++;
        }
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

        Clear();
        (Parts, Joints, Step, State) = ([], new Dictionary<StableId, JointState>(), 0, MotionState.Stopped);
        Version++;
        PartsVersion++;
    }
}
