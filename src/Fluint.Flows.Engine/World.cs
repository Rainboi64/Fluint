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

/// <summary>The objects of the level while a flow runs. The level itself only gets to see what comes out.</summary>
/// <remarks>
///     Not the registry of the level: that belongs to one thread, and here many of them read at once. The objects are never
///     changed but replaced, so whoever shows them in the level can take them without waiting.
/// </remarks>
internal sealed class World : IFlowWorld
{
    private readonly SpatialIndex _index;
    private readonly HashSet<string> _names;
    private readonly Dictionary<string, int> _nextName = new(StringComparer.Ordinal);
    private readonly List<FlowObject?> _objects;
    private (int[] Ids, FlowPose[] Poses)? _all;

    public World(IReadOnlyList<FlowObject> objects, IEnumerable<string> names)
    {
        _objects = [.. objects];
        _names = new HashSet<string>(names, StringComparer.Ordinal);
        Alive = _objects.Count;
        AtStart = _objects.Count;

        var sizes = objects.Select(item => (double)Math.Max(item.Bounds.Size.X, item.Bounds.Size.Z)).Where(size => size > 0).Order().ToList();
        _index = new SpatialIndex(sizes.Count == 0 ? 2 : Math.Clamp(sizes[sizes.Count / 2] * 1.5, 0.5, 32));
        foreach (var item in objects)
        {
            _index.Add(item.Number, item.Bounds);
        }
    }

    /// <summary>All of them by number; null for those that were removed.</summary>
    public IReadOnlyList<FlowObject?> Objects => _objects;

    /// <summary>How many there were when the flow started. Those with higher numbers were made by it.</summary>
    public int AtStart
    {
        get;
    }

    public int Alive
    {
        get;
        private set;
    }

    public int Made
    {
        get;
        private set;
    }

    public int Removed
    {
        get;
        private set;
    }

    /// <summary>The objects that are not what they were, since somebody last emptied it.</summary>
    public HashSet<int> Dirty
    {
        get;
    } = [];

    public FlowObject? Find(int id)
    {
        return (uint)id < (uint)_objects.Count ? _objects[id] : null;
    }

    public bool FindIn(in LevelBounds bounds, int except, List<int>? found)
    {
        return _index.Find(bounds, except, found);
    }

    /// <summary>Every object, for ports that get everything.</summary>
    public FlowBatch All()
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

    /// <inheritdoc />
    public Action Decide(IReadOnlyList<FlowRequest> requests, ulong seed, int mostMade)
    {
        var decision = Compare(requests, seed, mostMade);
        return () => Apply(decision);
    }

    private Decision Compare(IReadOnlyList<FlowRequest> requests, ulong seed, int mostMade)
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
            switch (request.Kind)
            {
                case FlowRequestKind.Remove:
                    decision.Removed.Add(request.Block);
                    break;
                case FlowRequestKind.Place:
                    places.Add(new Candidate(WeightOf(seed, request), i, request));
                    break;
                case FlowRequestKind.Show:
                    Compare(request, decision, places, i);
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

        var made = Made + places.Count - decision.Removed.Count(id => Find(id)?.MadeBy != null);
        if (made > mostMade)
        {
            throw new FlowException(places[^1].Request.Box, $"The flow would have made {made} objects. At most {mostMade} are allowed.",
                "Remove some on the way, make fewer larger ones, or raise the limit in the settings of flows.");
        }

        return decision;
    }

    private void Apply(Decision decision)
    {
        foreach (var id in decision.Removed)
        {
            if (Find(id) is { } item)
            {
                _index.Remove(id, item.Bounds);
                _objects[id] = null;
                _names.Remove(item.Name);
                Alive--;
                Dirty.Add(id);
                if (item.MadeBy != null)
                {
                    Made--;
                }
                else
                {
                    Removed++;
                }
            }
        }

        foreach (var (_, _, request) in decision.Moves)
        {
            Replace(request.Block, item => Moved(item, request));
        }

        foreach (var (_, _, request) in decision.Changes)
        {
            Replace(request.Block, item => request.Kind switch
            {
                FlowRequestKind.Material => item with { Material = request.Text },
                FlowRequestKind.Class => item with { Class = request.Text },
                _ => item with { Class = item.Class.Length == 0 ? "thing" : item.Class, Properties = item.Properties.WithNumber(request.Text, request.Number) }
            });
        }

        foreach (var (_, _, request) in decision.Places)
        {
            var made = Make(request.Shape, _objects.Count, NameFor(request.Box), request.Key);
            _objects.Add(made);
            _index.Add(made.Number, made.Bounds);
            Dirty.Add(made.Number);
            Alive++;
            Made++;
        }

        if (decision.Removed.Count + decision.Moves.Count + decision.Places.Count > 0)
        {
            _all = null;
        }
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

    private static FlowObject Moved(FlowObject item, in FlowRequest request)
    {
        if (request.Turn is { } turn)
        {
            return item with { Pose = request.Pose, Turn = turn, ShapeTurn = item.ShapeTurn ?? Quaternion.Conjugate(TurnOf((double)item.Pose.Direction - item.ShapeDirection)) * item.Turn };
        }

        var by = (double)request.Pose.Direction - item.Pose.Direction;
        return item with { Pose = request.Pose, Turn = by == 0 ? item.Turn : Quaternion.Normalize(TurnOf(by) * item.Turn) };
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
    private void Compare(in FlowRequest request, Decision decision, List<Candidate> places, int order)
    {
        var (box, key) = (request.Box, request.Key);
        var before = _objects.Where(item => item?.MadeBy == key).GroupBy(item => (item!.Pose, Tilt: TiltOf(item.ShapeTurn == null ? null : item.Turn), Size: (item.Shape.Size.X, item.Shape.Size.Y, item.Shape.Size.Z), item.Material, item.Class))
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
            var item = isMove ? Moved(Find(request.Block)!, request) : Make(request.Shape, -1, "", "");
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

    private void Replace(int id, Func<FlowObject, FlowObject> change)
    {
        if (Find(id) is not { } old)
        {
            return;
        }

        var item = change(old);
        if (item == old)
        {
            return;
        }

        if (item.Place != old.Place || item.Pose != old.Pose)
        {
            _index.Remove(id, old.Bounds);
            _index.Add(id, item.Bounds);
        }

        _objects[id] = item;
        Dirty.Add(id);
    }

    private string NameFor(string box)
    {
        var prefix = box.Replace('/', ' ');
        var number = _nextName.GetValueOrDefault(prefix, 1);
        while (!_names.Add($"{prefix}-{number}"))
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
}
