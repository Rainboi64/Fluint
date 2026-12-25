//
// World.Loose.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;

namespace Fluint.Scripts.Playing;

/// <summary>What of the objects is loose. Something else calculates how it falls; here it only has to be known who falls with whom.</summary>
/// <remarks>
///     Either a script moves something or it is loose, never both. A script that wants to move something loose has to take hold of it first, and is told so otherwise.
/// </remarks>
internal sealed partial class World
{
    // Groups and copies that fall as one piece go with one of their parts: which one leads, and where the whole is as seen from it.
    private readonly Dictionary<int, List<(int Whole, Pose From)>> _led = [];
    private readonly Dictionary<int, int> _leaderOf = [];

    // Which objects fall as each piece, and which of the pieces scripts have made loose.
    private readonly Dictionary<int, SortedSet<int>> _members = [];
    private readonly HashSet<int> _byScripts = [];

    // What has been loose at some time.
    private readonly HashSet<int> _haveFallen = [];
    private readonly Dictionary<int, WorldLoose?> _wishes = [];

    /// <summary>Makes what is in a copy known one by one, so that each piece can fall for itself.</summary>
    public Action<int>? TakeApart
    {
        get;
        init;
    }

    /// <summary>What was pushed since somebody last emptied it.</summary>
    public List<(int Block, WorldPush Push)> Pushes
    {
        get;
    } = [];

    /// <summary>Whether something that was just made has to be loose: what was asked for, or null when only its marks count.</summary>
    public WorldLoose? TakeWish(int id)
    {
        return _wishes.Remove(id, out var wish) ? wish : null;
    }

    /// <summary>The objects that a group or a copy consists of, or the object itself. Without those that are gone.</summary>
    public List<int> LeavesOf(int id)
    {
        var leaves = new List<int>();
        Add(id);
        return leaves;

        void Add(int one)
        {
            if (_parts.TryGetValue(one, out var parts))
            {
                parts.ForEach(Add);
            }
            else if (Find(one) != null && !leaves.Contains(one))
            {
                leaves.Add(one);
            }
        }
    }

    /// <summary>The groups and copies that something is in, the nearest first.</summary>
    public IEnumerable<int> WholesAround(int id)
    {
        return _wholesOf.TryGetValue(id, out var wholes) ? wholes.Concat(wholes.SelectMany(WholesAround)).Distinct() : [];
    }

    /// <summary>Whether it is loose, or was until somebody took hold of it.</summary>
    public bool HasFallen(int id)
    {
        return _haveFallen.Contains(id);
    }

    /// <summary>Whether all of it is loose, so that nothing is left to move.</summary>
    private bool IsLoose(int id)
    {
        return !_parts.ContainsKey(id) ? Find(id)?.FallsWith != null : LeavesOf(id) is { Count: > 0 } leaves && leaves.TrueForAll(leaf => Find(leaf)!.FallsWith != null);
    }

    /// <summary>Says that objects of the level are one loose piece from the start.</summary>
    public void Fall(int id, int with)
    {
        foreach (var leaf in LeavesOf(id))
        {
            SetPiece(leaf, with);
        }

        if (_parts.ContainsKey(id) && Find(id) is { } whole)
        {
            // It is known where it is, so nobody has to lead it.
            _objects[id] = whole with { FallsWith = with };
            return;
        }

        Lead(WholesAround(id));
    }

    /// <summary>Lets something fall, or takes hold of it.</summary>
    public void Loosen(int id, WorldLoose wish)
    {
        if (wish is { IsLoose: true, Apart: true })
        {
            TakeApart?.Invoke(id);
        }

        var leaves = LeavesOf(id);
        if (!wish.IsLoose)
        {
            // Nobody can hold half of a piece.
            leaves = [.. leaves.Select(leaf => Find(leaf)!.FallsWith).OfType<int>().Distinct().SelectMany(with => _members[with])];
        }

        foreach (var leaf in leaves)
        {
            LoosenOne(leaf, !wish.IsLoose ? null : wish.Apart ? leaf : id);
        }

        Lead(leaves.SelectMany(WholesAround).ToHashSet());
    }

    /// <summary>Lets some objects fall as one piece.</summary>
    public void Loosen(IReadOnlyCollection<int> parts, int with)
    {
        foreach (var part in parts)
        {
            LoosenOne(part, with);
        }

        Lead(parts.SelectMany(WholesAround).ToHashSet());
    }

    /// <summary>All that fall as this piece, from the lowest number up. Itself when it is no piece.</summary>
    public IReadOnlyCollection<int> FallingWith(int with)
    {
        return _members.TryGetValue(with, out var members) ? members : [with];
    }

    private void LoosenOne(int leaf, int? with)
    {
        SetPiece(leaf, with);
        if (with is { } piece)
        {
            _byScripts.Add(piece);
        }
    }

    private void SetPiece(int leaf, int? with)
    {
        var item = Find(leaf)!;
        if (item.FallsWith == with)
        {
            return;
        }

        Leave(leaf, item);
        _objects[leaf] = with == null ? item with { FallsWith = null, Speed = Vector3.Zero, Turning = Vector3.Zero, IsAsleep = false } : item with { FallsWith = with };
        Dirty.Add(leaf);
        if (with is { } piece)
        {
            if (!_members.TryGetValue(piece, out var members))
            {
                _members.Add(piece, members = []);
            }

            members.Add(leaf);
            _haveFallen.Add(leaf);
        }
    }

    private void Leave(int leaf, WorldObject item)
    {
        if (item.FallsWith is { } with && _members.TryGetValue(with, out var members) && members.Remove(leaf) && members.Count == 0)
        {
            _members.Remove(with);
            _byScripts.Remove(with);
        }
    }

    // One that is loose is gone.
    private void Lose(int id, WorldObject item)
    {
        if (!_parts.ContainsKey(id))
        {
            Leave(id, item);
            Lead(WholesAround(id));
        }
    }

    // A group or a copy goes along when all of it is one piece. Otherwise it stays where it was, and only its parts go.
    private void Lead(IEnumerable<int> wholes)
    {
        foreach (var id in wholes)
        {
            if (_leaderOf.Remove(id, out var before))
            {
                _led[before].RemoveAll(one => one.Whole == id);
            }

            if (Find(id) is not { } whole)
            {
                continue;
            }

            var leaves = LeavesOf(id);
            var with = leaves.Count > 0 ? Find(leaves[0])!.FallsWith : null;
            if (with == null || !leaves.TrueForAll(leaf => Find(leaf)!.FallsWith == with))
            {
                _objects[id] = whole with { FallsWith = null, Speed = Vector3.Zero, Turning = Vector3.Zero, IsAsleep = false };
                continue;
            }

            if (!_led.TryGetValue(leaves[0], out var led))
            {
                _led.Add(leaves[0], led = []);
            }

            led.Add((id, Find(leaves[0])!.Place.ToLocal(whole.Place)));
            _leaderOf[id] = leaves[0];
            _objects[id] = whole with { FallsWith = with };
        }
    }

    private void FollowWholes(int leader)
    {
        if (_led.Count == 0 || !_led.TryGetValue(leader, out var led))
        {
            return;
        }

        var item = Find(leader)!;
        foreach (var (id, from) in led)
        {
            // Without its parts, which something else has moved already.
            var place = item.Place.ToWorld(from);
            var arm = (Double3)place.Position - item.Pose.Position;
            _objects[id] = Changed.Moved(Find(id)!, MoveTo(id, place)) with { Speed = (item.Speed + Double3.Cross(item.Turning, arm)).ToVector3(), Turning = item.Turning, IsAsleep = item.IsAsleep };
        }
    }

    // What somebody takes hold of in this moment.
    private HashSet<int> HeldBy(IReadOnlyList<WorldRequest> requests)
    {
        var held = new HashSet<int>();
        foreach (var request in requests)
        {
            if (request is { Kind: WorldRequestKind.Loose, Loose.IsLoose: false } && Find(request.Block) != null)
            {
                held.UnionWith(LeavesOf(request.Block));
            }
        }

        return held;
    }

    private void ApplyLoose(Decision decision, bool isLoose)
    {
        foreach (var (_, _, request) in decision.Changes)
        {
            if (request.Kind == WorldRequestKind.Loose && request.Loose.IsLoose == isLoose)
            {
                Loosen(request.Block, request.Loose);
            }
        }
    }

    private void CheckLoose(Decision decision, int most)
    {
        var (more, box) = (0, "");
        foreach (var (_, _, request) in decision.Changes)
        {
            if (request is { Kind: WorldRequestKind.Loose, Loose: { IsLoose: true, Apart: var apart } })
            {
                (more, box) = (more + (apart ? LeavesOf(request.Block).Count(leaf => Find(leaf)!.FallsWith == null) : IsLoose(request.Block) ? 0 : 1), request.Box);
            }
        }

        foreach (var (_, _, request) in decision.Places)
        {
            var (_, _, marked, pieces) = _prefabs.GetValueOrDefault(request.Shape.Prefab);
            var own = request.Shape.Loose is not { } wish ? marked : !wish.IsLoose ? 0 : wish.Apart ? Math.Max(1, pieces) : 1;
            (more, box) = (more + own, own > 0 ? request.Box : box);
        }

        var all = more > 0 ? _byScripts.Count - decision.Removed.Count(_byScripts.Contains) + more : 0;
        if (all > most)
        {
            throw new ScriptException(box, $"It would have made {all} pieces loose. At most {most} are allowed.", $"Take some away on the way, take hold of what lies still (\"set-loose\" with loose off), or make fewer larger ones. {RunLimits.Hint}");
        }
    }
}
