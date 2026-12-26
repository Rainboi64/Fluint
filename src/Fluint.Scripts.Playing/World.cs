//
// World.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Fluint.Layer.Properties;

namespace Fluint.Scripts.Playing;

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
internal sealed partial class World
{
    // What was done to an object, and what it was before. Only for those that a run has changed.
    private readonly Dictionary<int, Changed> _changed = [];
    private readonly SpatialIndex _index;
    private readonly Dictionary<string, int> _names;
    private readonly ConcurrentDictionary<string, (LevelBounds Bounds, EntityClass? Class, int Loose, int Pieces)> _prefabs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _nextName = new(StringComparer.Ordinal);
    private readonly List<WorldObject?> _objects;

    // Which run has made an object, as long as that run goes on.
    private readonly Dictionary<int, int> _maker = [];
    private readonly Dictionary<(int Run, string Key), SortedSet<int>> _madeBy = [];
    private readonly Dictionary<int, Tally> _tallies = [];
    private int[]? _all;

    // Several objects that move as one: the parts of each, and which of them are copies whose parts are known.
    private readonly Dictionary<int, List<int>> _parts = [];
    private readonly HashSet<int> _opened = [];
    private readonly Dictionary<int, List<int>> _wholesOf = [];

    // Many threads look for things at once, and each needs a list for it.
    private readonly ConcurrentBag<List<int>> _lists = [];
    private readonly Dictionary<(int Copy, string Name), int> _inside = [];
    private readonly Dictionary<int, string> _held = [];
    private readonly bool _forgets;

    /// <summary>Finds what somebody has pointed at, from inside of these copies. Without it only the name counts.</summary>
    public Func<ImmutableArray<int>, StableId, string, int>? Pointing
    {
        get;
        init;
    }

    /// <param name="objects">By number.</param>
    /// <param name="names">All names that are taken in the level.</param>
    /// <param name="forgets">Whether nobody will ask what each run did, because everything is put back at the end.</param>
    public World(IReadOnlyList<WorldObject> objects, IEnumerable<string> names, bool forgets = false)
    {
        _forgets = forgets;
        _objects = [.. objects];
        _names = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            _names.TryAdd(name, -1); // Of groups and others that are no objects here.
        }

        foreach (var item in objects)
        {
            _names[item.Name] = item.Number;
        }

        Alive = _objects.Count;

        var sizes = objects.Select(item => (double)Math.Max(item.Bounds.Size.X, item.Bounds.Size.Z)).Where(size => size > 0).Order().ToList();
        _index = new SpatialIndex(sizes.Count == 0 ? 2 : Math.Clamp(sizes[sizes.Count / 2] * 1.5, 0.5, 32));
        foreach (var item in objects.Where(IsInSpace))
        {
            _index.Add(item.Number, item.Bounds);
        }
    }

    // Whether others can meet it.
    private static bool IsInSpace(WorldObject item)
    {
        return item is { IsHidden: false, IsOnlyPointedAt: false };
    }

    /// <summary>All of them by number; null for those that were removed.</summary>
    public IReadOnlyList<WorldObject?> Objects => _objects;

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
    /// <param name="copies">The copies of prefabs that it is in, from the outermost to the innermost.</param>
    public IPlayWorld For(int run, ImmutableArray<int> copies = default)
    {
        return new Seen(this, run, copies.IsDefault ? [] : copies);
    }

    /// <summary>Adds an object that is there from the start, or a part of a copy.</summary>
    /// <returns>Its number.</returns>
    public int Add(Func<int, WorldObject> make)
    {
        var id = _objects.Count;
        _objects.Add(null);
        Put(id, make(id));
        return id;
    }

    /// <summary>Makes objects the parts of another one: they move with it, and nobody meets the whole but only the parts.</summary>
    /// <param name="whole">A group, or a copy of a prefab.</param>
    /// <param name="parts">What is in it.</param>
    /// <param name="isCopy">Whether only those inside can tell the parts apart.</param>
    public void Bind(int whole, List<int> parts, bool isCopy)
    {
        if (_parts.TryAdd(whole, parts) && Find(whole) is { } item)
        {
            _index.Remove(whole, item.Bounds);
            _all = null;
            foreach (var part in parts)
            {
                if (!_wholesOf.TryGetValue(part, out var wholes))
                {
                    _wholesOf.Add(part, wholes = []);
                }

                wholes.Add(whole);
            }
        }

        if (isCopy)
        {
            _opened.Add(whole);
        }
    }

    /// <summary>What moves with an object, or null.</summary>
    public IReadOnlyList<int>? PartsOf(int id)
    {
        return _parts.GetValueOrDefault(id);
    }

    /// <summary>Whether it is a copy whose parts are known one by one.</summary>
    public bool IsOpened(int id)
    {
        return _opened.Contains(id);
    }

    /// <summary>Something else moves an object now, so nobody here can.</summary>
    /// <param name="id">Which object.</param>
    /// <param name="by">Who does, as in "The joint does".</param>
    public void Hold(int id, string by)
    {
        _held[id] = by;
    }

    /// <summary>Puts an object where something else has moved it.</summary>
    public void Follow(int id, Pose place, Vector3 speed = default, Vector3 turning = default, bool isAsleep = false)
    {
        if (Find(id) is { } item)
        {
            Put(id, Changed.Moved(item, MoveTo(id, place)) with { Speed = speed, Turning = turning, IsAsleep = isAsleep });
            FollowWholes(id);
        }
    }

    private static WorldRequest MoveTo(int id, Pose place)
    {
        return new WorldRequest(WorldRequestKind.Move, "", id, new UprightPose(place.Position, UprightPose.DirectionOf(place.Rotation))) { Turn = place.Rotation };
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

    public WorldObject? Find(int id)
    {
        return (uint)id < (uint)_objects.Count ? _objects[id] : null;
    }

    /// <summary>The number of an object by its name, or -1.</summary>
    public int Find(string name)
    {
        return _names.GetValueOrDefault(name, -1);
    }

    /// <summary>Makes a prefab known, so that copies of it can be made.</summary>
    /// <param name="path">Its file.</param>
    /// <param name="content">What is in it.</param>
    public void Know(string path, PrefabContent content)
    {
        _prefabs[path] = (content.Pieces.Where(piece => !piece.IsHidden).Aggregate((LevelBounds?)null, (box, piece) => LevelBounds.Union(box, piece.Bounds())) ?? default, ClassOf(content), MarkedLoose.In(content), content.Pieces.Count(piece => piece is { IsHidden: false, IsPoint: false }));
    }

    /// <summary>What a copy is for those that see it as one object: what the first thing in it is that has a class.</summary>
    public static EntityClass? ClassOf(PrefabContent? content)
    {
        foreach (var piece in content?.Pieces ?? [])
        {
            if (piece is { IsHidden: false, Role: { ClassName.Length: > 0 } role })
            {
                return role;
            }
        }

        return null;
    }

    /// <summary>The numbers of all objects that somebody outside of copies knows.</summary>
    private int[] All()
    {
        return _all ??= [.. _objects.Where(item => item is { In: null } && IsInSpace(item) && (!_parts.ContainsKey(item.Number) || _opened.Contains(item.Number))).Select(item => item!.Number)];
    }

    // ---------------------------------------------------------------------------------------------------------
    // Somebody else changes the level, or a run ends
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Takes over how an object is in the level now.</summary>
    /// <param name="id">Its number, or the next free one for a new object.</param>
    /// <param name="item">Null when it is gone.</param>
    /// <param name="keepsEdits">Whether what runs have done to it is done to the new one too. Otherwise it does not count any more.</param>
    public void TakeOver(int id, WorldObject? item, bool keepsEdits = false)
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
    private void Put(int id, WorldObject? item)
    {
        var old = _objects[id];
        if (old == item)
        {
            return;
        }

        var isWhole = _parts.TryGetValue(id, out var parts);
        var (wasThere, isThere) = (old != null && IsInSpace(old), item != null && IsInSpace(item));
        if (wasThere != isThere || old == null || item == null || item.Place != old.Place || item.Pose != old.Pose || !item.Shape.Equals(old.Shape))
        {
            if (wasThere && !isWhole)
            {
                _index.Remove(id, old!.Bounds);
            }

            if (isThere && !isWhole)
            {
                _index.Add(id, item!.Bounds);
            }

            _all = wasThere != isThere ? null : _all;
        }

        if (isWhole)
        {
            foreach (var part in parts!)
            {
                // What is loose has left the whole, unless all of it falls as one piece.
                if (Find(part) is { } own && (item == null || own.FallsWith == null || own.FallsWith == item.FallsWith))
                {
                    // Where the part is seen from the whole stays the same.
                    Put(part, item == null || old == null ? null
                        : (item.Place == old.Place ? own : Changed.Moved(own, MoveTo(part, item.Place.ToWorld(old.Place.ToLocal(own.Place))))) with { IsHidden = item.IsHidden == old.IsHidden ? own.IsHidden : item.IsHidden });
                }
            }
        }

        if ((old ?? item)!.In is { } copy)
        {
            // Of several with the same name the first counts, as long as it is there.
            var key = (copy, (item ?? old)!.Name);
            if (!_inside.TryGetValue(key, out var first) || first < 0 || first == id)
            {
                _inside[key] = item == null ? -1 : id;
            }
        }
        else if (old?.Name != item?.Name)
        {
            if (old != null)
            {
                _names.Remove(old.Name);
            }

            if (item != null)
            {
                _names[item.Name] = id;
            }
        }

        Alive += (item == null ? 0 : 1) - (old == null ? 0 : 1);
        _objects[id] = item;
        Dirty.Add(id);
        if (item == null && old!.FallsWith != null)
        {
            Lose(id, old);
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Requests
    // ---------------------------------------------------------------------------------------------------------

    private Decision Compare(int run, IReadOnlyList<WorldRequest> requests, ulong seed, RunLimits limits)
    {
        var decision = new Decision();
        if (requests.Count == 0)
        {
            return decision;
        }

        // By far the most common: a script on an object moves it. There is nothing to compare it with.
        if (requests is [{ Kind: WorldRequestKind.Move, NeedsRoom: false } only] && Find(only.Block) != null && !_held.ContainsKey(only.Block) && !IsLoose(only.Block))
        {
            decision.Moves.Add(new Candidate(0, 0, only));
            return decision;
        }

        var best = new Dictionary<(int Block, WorldRequestKind Kind, string What), Candidate>();
        var places = new List<Candidate>();
        var held = HeldBy(requests);
        for (var i = 0; i < requests.Count; i++)
        {
            var request = requests[i];
            if (request.Kind is not (WorldRequestKind.Place or WorldRequestKind.Show) && Find(request.Block) == null)
            {
                continue; // Another run has removed it in this moment.
            }

            if (request.Kind == WorldRequestKind.Move && _held.TryGetValue(request.Block, out var by))
            {
                throw new ScriptException(request.Box, $"\"{Find(request.Block)!.Name}\" cannot be moved. {by} already.", "Move something else, or let the script set the speed of the motor.");
            }

            if (request.Kind == WorldRequestKind.Move && IsLoose(request.Block) && !LeavesOf(request.Block).Exists(held.Contains))
            {
                throw new ScriptException(request.Box, $"\"{Find(request.Block)!.Name}\" cannot be moved. It is loose, so it falls and collides already.", "Use \"push\", or take hold of it first: \"set-loose\" with loose off.");
            }

            if (request is { Kind: WorldRequestKind.Loose, Loose.IsLoose: true } && LeavesOf(request.Block).Append(request.Block).Select(_held.GetValueOrDefault).FirstOrDefault(by => by != null) is { } holder)
            {
                throw new ScriptException(request.Box, $"\"{Find(request.Block)!.Name}\" cannot be loose. {holder}.", "Something in a joint stays in it.");
            }

            switch (request.Kind)
            {
                case WorldRequestKind.Push when request.Push is { } push:
                    decision.Pushes.Add((request.Block, push));
                    break;
                case WorldRequestKind.Push:
                    break;
                case WorldRequestKind.Remove:
                    decision.Removed.Add(request.Block);
                    break;
                case WorldRequestKind.Place:
                    CheckPrefab(request.Box, request.Shape);
                    places.Add(new Candidate(WeightOf(seed, request), i, request));
                    break;
                case WorldRequestKind.Show:
                    Compare(run, request, decision, places, i);
                    break;
                default:
                    var key = (request.Block, request.Kind, request.Kind is WorldRequestKind.Property or WorldRequestKind.Value ? request.Text : "");
                    var candidate = new Candidate(WeightOf(seed, request), i, request);
                    if (!best.TryGetValue(key, out var other) || candidate.IsBefore(other))
                    {
                        best[key] = candidate;
                    }

                    break;
            }
        }

        decision.Changes = [.. best.Values.Where(change => change.Request.Kind != WorldRequestKind.Move && !decision.Removed.Contains(change.Request.Block)).OrderBy(change => change.Order)];
        var moves = best.Values.Where(change => change.Request.Kind == WorldRequestKind.Move && !decision.Removed.Contains(change.Request.Block)).ToList();
        ShareRoom(moves, places);
        decision.Moves = [.. moves.OrderBy(move => move.Order)];
        decision.Places = [.. places.OrderBy(place => place.Order)];

        var made = TallyOf(run).Made + places.Count - decision.Removed.Count(id => MakerOf(id) == run);
        CheckLoose(decision, limits.LoosePieces);
        if (made > limits.MadeObjects)
        {
            throw new ScriptException(places[^1].Request.Box, $"It would have made {made} objects. At most {limits.MadeObjects} are allowed.",
                $"Remove some on the way, or make fewer larger ones. {RunLimits.Hint}");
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
                Note(run, new WorldRequest(WorldRequestKind.Remove, "", id));
                if (!_forgets)
                {
                    tally.Touched.Add(id);
                }

                tally.Removed++;
            }

            Put(id, null);
        }

        // Who takes hold of something can move it in the same moment.
        ApplyLoose(decision, false);
        foreach (var (_, _, request) in decision.Changes.Count == 0 ? decision.Moves : decision.Moves.Concat(decision.Changes.Where(change => change.Request.Kind != WorldRequestKind.Loose)))
        {
            if (Find(request.Block) is not { } old || Changed.With(old, request) is not { } item || item == old)
            {
                continue;
            }

            if (MakerOf(request.Block) != run)
            {
                if (!_forgets)
                {
                    tally.Touched.Add(request.Block);
                }

                Note(run, request);
            }
            else if (_changed.ContainsKey(request.Block))
            {
                Note(run, request); // Another run has changed it too, so the order counts.
            }

            Put(request.Block, item);
        }

        ApplyLoose(decision, true);
        Pushes.AddRange(decision.Pushes);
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
            if (request.Shape is { Loose: { IsLoose: true } } or { Prefab.Length: > 0 })
            {
                _wishes.Add(id, request.Shape.Loose);
            }

            if (request.Shape.Push is { } push)
            {
                Pushes.Add((id, push));
            }
        }
    }

    // What a run did last to an object comes last, also when it did the same before.
    private void Note(int run, in WorldRequest request)
    {
        if (_forgets)
        {
            return;
        }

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
                print = SeededDice.Mix(print, 1);
                continue;
            }

            print = SeededDice.Mix(SeededDice.Mix(SeededDice.Mix(print, item.Name), item.Class), item.Material);
            print = SeededDice.Mix(SeededDice.Mix(print, item.Group), item.MadeBy ?? "");
            print = AddTo(AddTo(print, item.Pose), item.Turn);
            print = Mix(Mix(print, item.Shape.Min), item.Shape.Max);
            print = SeededDice.Mix(print, item.ShapeDirection);
            print = item.IsHidden ? SeededDice.Mix(print, 2) : print;
            foreach (var (type, value) in item.Parts.All)
            {
                print = SeededDice.Mix(SeededDice.Mix(print, type.Name), value?.ToString() ?? "");
            }

            print = item.Prefab.Length == 0 ? print : SeededDice.Mix(print, item.Prefab);
            print = item.FallsWith is { } whole ? Mix(Mix(SeededDice.Mix(print, (ulong)whole), item.Speed), item.Turning) : print;
            foreach (var (name, json) in item.Properties)
            {
                print = SeededDice.Mix(SeededDice.Mix(print, name), json);
            }
        }

        return print;
    }

    public static ulong AddTo(ulong print, in UprightPose pose)
    {
        return SeededDice.Mix(Mix(print, pose.Position), pose.Direction);
    }

    public static ulong AddTo(ulong print, SpaceForm form)
    {
        print = AddTo(Mix(print, form.Pose.Position), form.Pose.Rotation);
        return SeededDice.Mix(Mix(print, form.Size), form.Name.Path);
    }

    private static ulong AddTo(ulong print, Quaternion turn)
    {
        return SeededDice.Mix(SeededDice.Mix(SeededDice.Mix(SeededDice.Mix(print, turn.X), turn.Y), turn.Z), turn.W);
    }

    private static ulong Mix(ulong print, Vector3 vector)
    {
        return SeededDice.Mix(SeededDice.Mix(SeededDice.Mix(print, vector.X), vector.Y), vector.Z);
    }

    private WorldObject Make(in WorldShape shape, int number, string name, string by)
    {
        var turn = shape.Turn ?? TurnOf(shape.Pose.Direction);
        var item = new WorldObject
        {
            Number = number, Name = name, MadeBy = by, Pose = shape.Pose, Material = shape.Material, Class = shape.Class, Properties = shape.Properties,
            Shape = new LevelBounds(shape.Size * -0.5f, shape.Size * 0.5f), Turn = turn, ShapeTurn = shape.Turn == null ? null : Quaternion.Identity
        };
        if (shape.Prefab.Length == 0)
        {
            return item;
        }

        var (bounds, role, _, _) = _prefabs.GetValueOrDefault(shape.Prefab);
        item = item with { Prefab = shape.Prefab, Shape = bounds, ShapeTurn = Quaternion.Identity };
        return item.Class.Length > 0 || role is not { } own ? item : item with { Class = own.ClassName, Properties = own.Properties };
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

    private static ulong WeightOf(ulong seed, in WorldRequest request)
    {
        var weight = SeededDice.Mix(SeededDice.Mix(seed, (ulong)request.Block), (ulong)request.Kind);
        weight = AddTo(weight, request.Pose);
        weight = request.Turn is { } turn ? AddTo(weight, turn) : weight;
        weight = SeededDice.Mix(SeededDice.Mix(weight, request.Text), BitConverter.DoubleToUInt64Bits(request.Number));
        weight = request.Property is { } property ? SeededDice.Mix(weight, property.Write(request.Value)) : weight;
        if (request.Kind == WorldRequestKind.Place)
        {
            weight = AddTo(Mix(weight, request.Shape.Size), request.Shape.Pose);
            weight = SeededDice.Mix(SeededDice.Mix(weight, request.Shape.Material), request.Shape.Class);
        }

        return weight;
    }

    /// <summary>What a box shows now against what it showed before.</summary>
    private void Compare(int run, in WorldRequest request, Decision decision, List<Candidate> places, int order)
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
                places.Add(new Candidate(0, order, new WorldRequest(WorldRequestKind.Place, box, Shape: shape with { NeedsRoom = false }) { Key = key }));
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
            var isMove = request.Kind == WorldRequestKind.Move;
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

    private void CheckPrefab(string box, in WorldShape shape)
    {
        if (shape.Prefab.Length > 0 && !_prefabs.ContainsKey(shape.Prefab))
        {
            throw new ScriptException(box, $"The prefab \"{shape.Prefab}\" is not ready.", "Write its whole path, such as prefabs/flower.prefab, into the box, or into a variable of the script. Then it is read before the script begins.");
        }
    }

    private string NameFor(string box)
    {
        var prefix = box.Replace('/', ' ');
        var number = _nextName.GetValueOrDefault(prefix, 1);
        while (_names.ContainsKey($"{prefix}-{number}"))
        {
            number++;
        }

        _nextName[prefix] = number + 1;
        return $"{prefix}-{number}";
    }

    internal readonly record struct Candidate(ulong Weight, int Order, WorldRequest Request)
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

        public List<(int Block, WorldPush Push)> Pushes
        {
            get;
        } = [];

        public List<Candidate> Places
        {
            get;
            set;
        } = [];
    }

    /// <summary>What a run did to an object that it did not make.</summary>
    private readonly record struct Edit(int Run, WorldRequest Request)
    {
        public bool IsAbout(in WorldRequest other)
        {
            return Request.Kind == other.Kind && (Request.Kind is not (WorldRequestKind.Property or WorldRequestKind.Value) || Request.Text == other.Text);
        }
    }

    private sealed class Changed
    {
        /// <summary>How it is without any of the edits.</summary>
        public WorldObject? Before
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

        public WorldObject? Now()
        {
            return Edits.Aggregate(Before, With);
        }

        /// <summary>How it is with what one run did. Older edits of others that it has covered are forgotten.</summary>
        public WorldObject? Take(int run)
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

        private static WorldObject? With(WorldObject? item, Edit edit)
        {
            return item == null ? null : With(item, edit.Request);
        }

        public static WorldObject? With(WorldObject item, in WorldRequest request)
        {
            return request.Kind switch
            {
                WorldRequestKind.Remove => null,
                WorldRequestKind.Move => Moved(item, request),
                WorldRequestKind.Material => item with { Material = request.Text },
                WorldRequestKind.Class => item with { Class = request.Text },
                WorldRequestKind.Loose or WorldRequestKind.Push => item,
                WorldRequestKind.Value => With(item, request.Property!.Change(item, request.Value)),
                _ => item with { Class = item.Class.Length == 0 ? "thing" : item.Class, Properties = item.Properties.WithNumber(request.Text, request.Number) }
            };
        }

        private static WorldObject With(WorldObject item, ItemChange? change)
        {
            return change switch
            {
                ItemChange.Paint paint => item with { Material = paint.Material },
                ItemChange.Act act => item with { Class = act.Class, Properties = act.Properties },
                ItemChange.Hide hide => item with { IsHidden = hide.IsHidden },
                ItemChange.Grow grow => item.WithSize(grow.Size),
                ItemChange.Put put => Moved(item, MoveTo(item.Number, put.Place)),
                ItemChange.Have have => item with { Parts = have.Ends is { } ended ? item.Parts.With(have.Type, have.Value).With(ended, null) : item.Parts.With(have.Type, have.Value) },
                _ => item
            };
        }

        public static WorldObject Moved(WorldObject item, in WorldRequest request)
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
    public readonly record struct Outcome(int Id, WorldObject? Result, bool IsShared);

    private sealed class Seen(World world, int run, ImmutableArray<int> copies) : IPlayWorld
    {
        private int[] _made = [];

        public int Alive => world.Alive;

        public WorldObject? Find(int id)
        {
            return world.Find(id);
        }

        public int Find(string name)
        {
            // What is nearest counts.
            for (var i = copies.Length - 1; i >= 0; i--)
            {
                if (world._inside.TryGetValue((copies[i], name), out var part) && part >= 0)
                {
                    return part;
                }
            }

            return world.Find(name);
        }

        public int Point(StableId id, string name)
        {
            return world.Pointing?.Invoke(copies, id, name) ?? Find(name);
        }

        public bool FindIn(in LevelBounds bounds, int except, List<int>? found)
        {
            if (world._opened.Count == 0)
            {
                return world._index.Find(bounds, except, found);
            }

            // Of a copy that it is not in, it only sees that there is one.
            if (!world._lists.TryTake(out var met))
            {
                met = [];
            }

            world._index.Find(bounds, except, met);
            var isThere = Know(met, except, found);
            met.Clear();
            world._lists.Add(met);
            return isThere;
        }

        private bool Know(List<int> met, int except, List<int>? found)
        {
            var last = -1;
            var isSorted = true;
            foreach (var id in met)
            {
                var seen = id;
                while (world.Find(seen)!.In is { } copy && !copies.Contains(copy))
                {
                    seen = copy;
                }

                if (seen == except)
                {
                    continue;
                }

                if (found == null)
                {
                    return true;
                }

                if (seen != last)
                {
                    isSorted &= seen > last;
                    found.Add(last = seen);
                }
            }

            if (!isSorted)
            {
                var all = found!.Distinct().Order().ToArray();
                found!.Clear();
                found.AddRange(all);
            }

            return last >= 0;
        }

        public IReadOnlyList<int> All()
        {
            // Its own copies are not objects among others for it, but what is in them.
            return copies.IsEmpty ? world.All() : [.. world.All().Concat(copies.SelectMany(copy => world._parts[copy]).Where(id => world.Find(id) != null)).Where(id => !copies.Contains(id)).Order()];
        }

        public Action Decide(IReadOnlyList<WorldRequest> requests, ulong seed, RunLimits limits)
        {
            var decision = world.Compare(run, requests, seed, limits);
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
