//
// World.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Flows;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;

namespace Fluint.Flows.Engine;

/// <summary>The objects of the level while something runs on it. The level itself only gets to see what comes out.</summary>
/// <remarks>
///     <para>
///         Not the registry of the level: that belongs to one thread, and here many of them read at once. The objects are never
///         changed but replaced, so whoever shows them in the level can take them without waiting.
///     </para>
///     <para>
///         <b>Several runs at once.</b> All of them see and change the same objects. What each one did to an object that it did not make is also kept
///         apart (<see cref="Edit" />), in the order in which it happened. So one run can end, and be kept or taken back, without what the others did.
///     </para>
/// </remarks>
internal sealed class World
{
    // What was done to an object, and what it was before. Only for those that a run has changed.
    private readonly Dictionary<int, Changed> _changed = [];
    private readonly SpatialIndex _index;
    private readonly HashSet<string> _names;
    private readonly Dictionary<string, int> _nextName = new(StringComparer.Ordinal);
    private readonly List<FlowObject?> _objects;

    // Which run has made an object, as long as that run goes on.
    private readonly Dictionary<int, int> _maker = [];
    private readonly Dictionary<(int Run, string Key), SortedSet<int>> _madeBy = [];
    private readonly Dictionary<int, Tally> _tallies = [];
    private (int[] Ids, FlowPose[] Poses)? _all;

    public World(IReadOnlyList<FlowObject> objects, IEnumerable<string> names)
    {
        _objects = [.. objects];
        _names = new HashSet<string>(names, StringComparer.Ordinal);
        Alive = _objects.Count;

        var sizes = objects.Select(item => (double)Math.Max(item.Bounds.Size.X, item.Bounds.Size.Z)).Where(size => size > 0).Order().ToList();
        _index = new SpatialIndex(sizes.Count == 0 ? 2 : Math.Clamp(sizes[sizes.Count / 2] * 1.5, 0.5, 32));
        foreach (var item in objects)
        {
            _index.Add(item.Number, item.Bounds);
        }
    }

    /// <summary>All of them by number; null for those that were removed.</summary>
    public IReadOnlyList<FlowObject?> Objects => _objects;

    public int Alive
    {
        get;
        private set;
    }

    /// <summary>The objects that are not what they were, since somebody last emptied it.</summary>
    public HashSet<int> Dirty
    {
        get;
    } = [];

    /// <summary>The world as one run sees it. Everything that is changed through it belongs to that run.</summary>
    /// <param name="run">Its number, from 1.</param>
    public IFlowWorld For(int run)
    {
        return new Seen(this, run);
    }

    /// <summary>What a run has done so far.</summary>
    public Tally TallyOf(int run)
    {
        if (!_tallies.TryGetValue(run, out var tally))
        {
            _tallies.Add(run, tally = new Tally());
        }

        return tally;
    }

    /// <summary>The run that has made an object and still goes on, or 0.</summary>
    public int MakerOf(int id)
    {
        return _maker.GetValueOrDefault(id);
    }

    public FlowObject? Find(int id)
    {
        return (uint)id < (uint)_objects.Count ? _objects[id] : null;
    }

    /// <summary>Every object, for ports that get everything.</summary>
    private FlowBatch All()
    {
        if (_all is not var (ids, poses))
        {
            ids = new int[Alive];
            poses = new FlowPose[Alive];
            var count = 0;
            foreach (var item in _objects)
            {
                if (item != null)
                {
                    (ids[count], poses[count++]) = (item.Number, item.Pose);
                }
            }

            _all = (ids, poses);
        }

        return new FlowBatch(FlowKind.Block, ids, null, poses, 0, 0, ids.Length);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Somebody else changes the level, or a run ends
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Takes over how an object is in the level now.</summary>
    /// <param name="id">Its number, or the next free one for a new object.</param>
    /// <param name="item">Null when it is gone.</param>
    /// <param name="keepsEdits">Whether what runs have done to it is done to the new one too. Otherwise it does not count any more.</param>
    public void TakeOver(int id, FlowObject? item, bool keepsEdits = false)
    {
        if (id == _objects.Count)
        {
            _objects.Add(null);
        }

        if (keepsEdits && item != null && _changed.TryGetValue(id, out var changed))
        {
            changed.Before = item;
            Put(id, changed.Now());
            return;
        }

        Forget(id);
        Put(id, item);
        Dirty.Remove(id);
    }

    /// <summary>Lets what a run did become a part of the level, or takes it back. What the others did stays in any case.</summary>
    /// <returns>What the run has touched, in a fixed order.</returns>
    public IReadOnlyList<Outcome> End(int run, bool keep)
    {
        var numbers = _changed.Where(pair => pair.Value.Edits.Exists(edit => edit.Run == run)).Select(pair => pair.Key).Concat(_maker.Where(pair => pair.Value == run).Select(pair => pair.Key))
            .Distinct().Order().ToList();
        var outcomes = new List<Outcome>(numbers.Count);
        foreach (var id in numbers)
        {
            var maker = _maker.GetValueOrDefault(id);
            var changed = _changed.GetValueOrDefault(id);
            if (maker == run && !keep)
            {
                // With it goes what others did to it.
                Forget(id);
                Put(id, null);
                outcomes.Add(new Outcome(id, null, false));
                continue;
            }

            var result = changed == null ? _objects[id] : changed.Before;
            if (changed != null)
            {
                result = keep ? changed.Take(run) : result;
                changed.Edits.RemoveAll(edit => edit.Run == run);
                changed.Before = result;
                Put(id, changed.Now());
                if (changed.Edits.Count == 0 || result == null)
                {
                    _changed.Remove(id);
                }
            }

            if (maker == run)
            {
                Unmake(id);
                maker = 0;
            }

            // What another run has made is not in the level yet. It goes there together with this change, when that one ends.
            if (maker == 0)
            {
                outcomes.Add(new Outcome(id, result, _changed.ContainsKey(id)));
            }
        }

        return outcomes;
    }

    private void Forget(int id)
    {
        _changed.Remove(id);
        Unmake(id);
    }

    private void Unmake(int id)
    {
        if (_maker.Remove(id, out var run) && Find(id)?.MadeBy is { } key && _madeBy.TryGetValue((run, key), out var made))
        {
            made.Remove(id);
        }
    }

    /// <summary>Puts another object where this one was, whatever it was before.</summary>
    private void Put(int id, FlowObject? item)
    {
        var old = _objects[id];
        if (old == item)
        {
            return;
        }

        if (old == null || item == null || item.Place != old.Place || item.Pose != old.Pose || !item.Shape.Equals(old.Shape))
        {
            if (old != null)
            {
                _index.Remove(id, old.Bounds);
            }

            if (item != null)
            {
                _index.Add(id, item.Bounds);
            }

            _all = null;
        }

        if (old?.Name != item?.Name)
        {
            if (old != null)
            {
                _names.Remove(old.Name);
            }

            if (item != null)
            {
                _names.Add(item.Name);
            }
        }

        Alive += (item == null ? 0 : 1) - (old == null ? 0 : 1);
        _objects[id] = item;
        Dirty.Add(id);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Requests
    // ---------------------------------------------------------------------------------------------------------

    private Decision Compare(int run, IReadOnlyList<FlowRequest> requests, ulong seed, int mostMade)
    {
        var decision = new Decision();
        if (requests.Count == 0)
        {
            return decision;
        }

        var best = new Dictionary<(int Block, FlowRequestKind Kind, string What), Candidate>();
        var places = new List<Candidate>();
        for (var i = 0; i < requests.Count; i++)
        {
            var request = requests[i];
            if (request.Kind is not (FlowRequestKind.Place or FlowRequestKind.Show) && Find(request.Block) == null)
            {
                continue; // Another run has removed it in this moment.
            }

            switch (request.Kind)
            {
                case FlowRequestKind.Remove:
                    decision.Removed.Add(request.Block);
                    break;
                case FlowRequestKind.Place:
                    places.Add(new Candidate(WeightOf(seed, request), i, request));
                    break;
                case FlowRequestKind.Show:
                    Compare(run, request, decision, places, i);
                    break;
                default:
                    var key = (request.Block, request.Kind, request.Kind == FlowRequestKind.Property ? request.Text : "");
                    var candidate = new Candidate(WeightOf(seed, request), i, request);
                    if (!best.TryGetValue(key, out var other) || candidate.IsBefore(other))
                    {
                        best[key] = candidate;
                    }

                    break;
            }
        }

        decision.Changes = [.. best.Values.Where(change => change.Request.Kind != FlowRequestKind.Move && !decision.Removed.Contains(change.Request.Block)).OrderBy(change => change.Order)];
        var moves = best.Values.Where(change => change.Request.Kind == FlowRequestKind.Move && !decision.Removed.Contains(change.Request.Block)).ToList();
        ShareRoom(moves, places);
        decision.Moves = [.. moves.OrderBy(move => move.Order)];
        decision.Places = [.. places.OrderBy(place => place.Order)];

        var made = TallyOf(run).Made + places.Count - decision.Removed.Count(id => MakerOf(id) == run);
        if (made > mostMade)
        {
            throw new FlowException(places[^1].Request.Box, $"The flow would have made {made} objects. At most {mostMade} are allowed.",
                "Remove some on the way, make fewer larger ones, or raise the limit in the settings of flows.");
        }

        return decision;
    }

    private void Apply(int run, Decision decision, int[] made)
    {
        var tally = TallyOf(run);
        foreach (var id in decision.Removed)
        {
            if (Find(id) == null)
            {
                continue;
            }

            var maker = MakerOf(id);
            if (maker == run)
            {
                tally.Made--;
                Forget(id);
            }
            else
            {
                Note(run, new FlowRequest(FlowRequestKind.Remove, "", id));
                tally.Touched.Add(id);
                tally.Removed++;
            }

            Put(id, null);
        }

        foreach (var (_, _, request) in decision.Moves.Concat(decision.Changes))
        {
            if (Find(request.Block) is not { } old || Changed.With(old, request) is not { } item || item == old)
            {
                continue;
            }

            if (MakerOf(request.Block) != run)
            {
                tally.Touched.Add(request.Block);
                Note(run, request);
            }
            else if (_changed.ContainsKey(request.Block))
            {
                Note(run, request); // Another run has changed it too, so the order counts.
            }

            Put(request.Block, item);
        }

        foreach (var (_, order, request) in decision.Places)
        {
            var id = _objects.Count;
            var item = Make(request.Shape, id, NameFor(request.Box), request.Key);
            _objects.Add(null);
            _maker.Add(id, run);
            if (!_madeBy.TryGetValue((run, request.Key), out var same))
            {
                _madeBy.Add((run, request.Key), same = []);
            }

            same.Add(id);
            made[order] = id;
            Put(id, item);
            tally.Made++;
        }
    }

    // What a run did last to an object comes last, also when it did the same before.
    private void Note(int run, in FlowRequest request)
    {
        if (!_changed.TryGetValue(request.Block, out var changed))
        {
            _changed.Add(request.Block, changed = new Changed { Before = _objects[request.Block] });
        }

        changed.Note(new Edit(run, request));
    }

    public ulong AddTo(ulong print)
    {
        foreach (var item in _objects)
        {
            if (item == null)
            {
                print = FlowDice.Mix(print, 1);
                continue;
            }

            print = FlowDice.Mix(FlowDice.Mix(FlowDice.Mix(print, item.Name), item.Class), item.Material);
            print = FlowDice.Mix(FlowDice.Mix(print, item.Group), item.MadeBy ?? "");
            print = AddTo(AddTo(print, item.Pose), item.Turn);
            print = Mix(Mix(print, item.Shape.Min), item.Shape.Max);
            print = FlowDice.Mix(print, item.ShapeDirection);
            foreach (var (name, json) in item.Properties)
            {
                print = FlowDice.Mix(FlowDice.Mix(print, name), json);
            }
        }

        return print;
    }

    public static ulong AddTo(ulong print, in FlowPose pose)
    {
        return FlowDice.Mix(Mix(print, pose.Position), pose.Direction);
    }

    public static ulong AddTo(ulong print, SpaceForm form)
    {
        print = AddTo(Mix(print, form.Pose.Position), form.Pose.Rotation);
        return FlowDice.Mix(Mix(print, form.Size), form.Name.Path);
    }

    private static ulong AddTo(ulong print, Quaternion turn)
    {
        return FlowDice.Mix(FlowDice.Mix(FlowDice.Mix(FlowDice.Mix(print, turn.X), turn.Y), turn.Z), turn.W);
    }

    private static ulong Mix(ulong print, Vector3 vector)
    {
        return FlowDice.Mix(FlowDice.Mix(FlowDice.Mix(print, vector.X), vector.Y), vector.Z);
    }

    private static FlowObject Make(in FlowShape shape, int number, string name, string by)
    {
        return new FlowObject
        {
            Number = number, Name = name, MadeBy = by, Pose = shape.Pose, Material = shape.Material, Class = shape.Class,
            Shape = new LevelBounds(shape.Size * -0.5f, shape.Size * 0.5f), Turn = shape.Turn ?? TurnOf(shape.Pose.Direction), ShapeTurn = shape.Turn == null ? null : Quaternion.Identity
        };
    }

    private static Quaternion TurnOf(double direction)
    {
        return direction == 0 ? Quaternion.Identity : Pose.About(LevelAxis.Y, direction);
    }

    /// <summary>How a made object is tilted, or null when it stands upright.</summary>
    // As numbers, because Quaternion treats nearly equal ones as equal, which a key must not.
    private static (float X, float Y, float Z, float W)? TiltOf(Quaternion? turn)
    {
        return turn is { } tilt ? (tilt.X, tilt.Y, tilt.Z, tilt.W) : null;
    }

    private static ulong WeightOf(ulong seed, in FlowRequest request)
    {
        var weight = FlowDice.Mix(FlowDice.Mix(seed, (ulong)request.Block), (ulong)request.Kind);
        weight = AddTo(weight, request.Pose);
        weight = request.Turn is { } turn ? AddTo(weight, turn) : weight;
        weight = FlowDice.Mix(FlowDice.Mix(weight, request.Text), BitConverter.DoubleToUInt64Bits(request.Number));
        if (request.Kind == FlowRequestKind.Place)
        {
            weight = AddTo(Mix(weight, request.Shape.Size), request.Shape.Pose);
            weight = FlowDice.Mix(FlowDice.Mix(weight, request.Shape.Material), request.Shape.Class);
        }

        return weight;
    }

    /// <summary>What a box shows now against what it showed before.</summary>
    private void Compare(int run, in FlowRequest request, Decision decision, List<Candidate> places, int order)
    {
        var (box, key) = (request.Box, request.Key);
        var before = (_madeBy.GetValueOrDefault((run, key)) ?? []).Select(id => _objects[id]).Where(item => item != null).GroupBy(item => (item!.Pose, Tilt: TiltOf(item.ShapeTurn == null ? null : item.Turn), Size: (item.Shape.Size.X, item.Shape.Size.Y, item.Shape.Size.Z), item.Material, item.Class))
            .ToDictionary(group => group.Key, group => new Queue<int>(group.Select(item => item!.Number)));
        foreach (var shape in request.Shapes!)
        {
            // The size goes through the same calculation as that of a made object, or rounding would make a difference.
            var size = shape.Size * 0.5f - shape.Size * -0.5f;
            if (!before.TryGetValue((shape.Pose, TiltOf(shape.Turn), (size.X, size.Y, size.Z), shape.Material, shape.Class), out var same) || !same.TryDequeue(out _))
            {
                places.Add(new Candidate(0, order, new FlowRequest(FlowRequestKind.Place, box, Shape: shape with { NeedsRoom = false }) { Key = key }));
            }
        }

        decision.Removed.UnionWith(before.Values.SelectMany(left => left));
    }

    /// <summary>Takes out what wants a place that is taken, or that somebody else gets.</summary>
    private void ShareRoom(List<Candidate> moves, List<Candidate> places)
    {
        var wanting = moves.Where(move => move.Request.NeedsRoom).Concat(places.Where(place => place.Request.Shape.NeedsRoom)).ToList();
        if (wanting.Count == 0)
        {
            return;
        }

        wanting.Sort((a, b) => a.IsBefore(b) ? -1 : b.IsBefore(a) ? 1 : 0);
        var given = new SpatialIndex(2);
        var refused = new HashSet<int>();
        for (var i = 0; i < wanting.Count; i++)
        {
            var request = wanting[i].Request;
            var isMove = request.Kind == FlowRequestKind.Move;
            var item = isMove ? Changed.Moved(Find(request.Block)!, request) : Make(request.Shape, -1, "", "");
            var bounds = item.Bounds;
            if (_index.Find(bounds, isMove ? request.Block : -1, null) || given.Find(bounds, -1, null))
            {
                refused.Add(wanting[i].Order);
            }
            else
            {
                given.Add(i, bounds);
            }
        }

        moves.RemoveAll(move => refused.Contains(move.Order));
        places.RemoveAll(place => refused.Contains(place.Order));
    }

    private string NameFor(string box)
    {
        var prefix = box.Replace('/', ' ');
        var number = _nextName.GetValueOrDefault(prefix, 1);
        while (_names.Contains($"{prefix}-{number}"))
        {
            number++;
        }

        _nextName[prefix] = number + 1;
        return $"{prefix}-{number}";
    }

    internal readonly record struct Candidate(ulong Weight, int Order, FlowRequest Request)
    {
        public bool IsBefore(in Candidate other)
        {
            return Weight != other.Weight ? Weight < other.Weight : Order < other.Order;
        }
    }

    internal sealed class Decision
    {
        public HashSet<int> Removed
        {
            get;
        } = [];

        public List<Candidate> Moves
        {
            get;
            set;
        } = [];

        public List<Candidate> Changes
        {
            get;
            set;
        } = [];

        public List<Candidate> Places
        {
            get;
            set;
        } = [];
    }

    /// <summary>What a run did to an object that it did not make.</summary>
    private readonly record struct Edit(int Run, FlowRequest Request)
    {
        public bool IsAbout(in FlowRequest other)
        {
            return Request.Kind == other.Kind && (Request.Kind != FlowRequestKind.Property || Request.Text == other.Text);
        }
    }

    private sealed class Changed
    {
        /// <summary>How it is without any of the edits.</summary>
        public FlowObject? Before
        {
            get;
            set;
        }

        public List<Edit> Edits
        {
            get;
        } = [];

        public void Note(Edit edit)
        {
            Edits.RemoveAll(other => other.Run == edit.Run && other.IsAbout(edit.Request));
            Edits.Add(edit);
        }

        public FlowObject? Now()
        {
            return Edits.Aggregate(Before, With);
        }

        /// <summary>How it is with what one run did. Older edits of others that it has covered are forgotten.</summary>
        public FlowObject? Take(int run)
        {
            var result = Edits.Where(edit => edit.Run == run).Aggregate(Before, With);
            for (var i = Edits.Count - 1; i >= 0; i--)
            {
                var edit = Edits[i];
                if (edit.Run != run && Edits.FindIndex(i, later => later.Run == run && later.IsAbout(edit.Request)) >= 0)
                {
                    Edits.RemoveAt(i);
                }
            }

            return result;
        }

        private static FlowObject? With(FlowObject? item, Edit edit)
        {
            return item == null ? null : With(item, edit.Request);
        }

        public static FlowObject? With(FlowObject item, in FlowRequest request)
        {
            return request.Kind switch
            {
                FlowRequestKind.Remove => null,
                FlowRequestKind.Move => Moved(item, request),
                FlowRequestKind.Material => item with { Material = request.Text },
                FlowRequestKind.Class => item with { Class = request.Text },
                _ => item with { Class = item.Class.Length == 0 ? "thing" : item.Class, Properties = item.Properties.WithNumber(request.Text, request.Number) }
            };
        }

        public static FlowObject Moved(FlowObject item, in FlowRequest request)
        {
            if (request.Turn is { } turn)
            {
                return item with { Pose = request.Pose, Turn = turn, ShapeTurn = item.ShapeTurn ?? Quaternion.Conjugate(TurnOf((double)item.Pose.Direction - item.ShapeDirection)) * item.Turn };
            }

            var by = (double)request.Pose.Direction - item.Pose.Direction;
            return item with { Pose = request.Pose, Turn = by == 0 ? item.Turn : Quaternion.Normalize(TurnOf(by) * item.Turn) };
        }
    }

    /// <summary>What one run has done so far.</summary>
    public sealed class Tally
    {
        public HashSet<int> Touched
        {
            get;
        } = [];

        /// <summary>How many of those that it made are still there.</summary>
        public int Made
        {
            get;
            set;
        }

        public int Removed
        {
            get;
            set;
        }
    }

    /// <param name="Id">Which object.</param>
    /// <param name="Result">How it is without the others that go on. Null when it is gone.</param>
    /// <param name="IsShared">Whether another run that goes on has changed it too.</param>
    public readonly record struct Outcome(int Id, FlowObject? Result, bool IsShared);

    private sealed class Seen(World world, int run) : IFlowWorld
    {
        private int[] _made = [];

        public int Alive => world.Alive;

        public FlowObject? Find(int id)
        {
            return world.Find(id);
        }

        public bool FindIn(in LevelBounds bounds, int except, List<int>? found)
        {
            return world._index.Find(bounds, except, found);
        }

        public FlowBatch All()
        {
            return world.All();
        }

        public Action Decide(IReadOnlyList<FlowRequest> requests, ulong seed, int mostMade)
        {
            var decision = world.Compare(run, requests, seed, mostMade);
            return () =>
            {
                _made = new int[requests.Count];
                Array.Fill(_made, -1);
                world.Apply(run, decision, _made);
            };
        }

        public int MadeFor(int request)
        {
            return (uint)request < (uint)_made.Length ? _made[request] : -1;
        }

        public ulong AddTo(ulong print)
        {
            return world.AddTo(print);
        }
    }
}
