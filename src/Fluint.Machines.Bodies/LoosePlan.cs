//
// LoosePlan.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Bodies;

/// <summary>One loose thing: an object, or a group that is one piece.</summary>
internal sealed record LooseThing(StableId Id, string Name, List<Entity> Objects, List<LevelPiece> Pieces);

/// <summary>What of a level is loose and what stands still, read once and used until something about it changes.</summary>
internal sealed class LoosePlan
{
    private readonly List<(StableId Id, object Value)> _signature = [];
    private readonly List<(StableId Id, object Value)> _fixedSignature = [];

    public List<LooseThing> Things { get; } = [];

    /// <summary>What stands still, and what joints move, with the object that says which it is at the moment.</summary>
    public List<(Entity Object, LevelPiece Piece)> Others { get; } = [];

    /// <summary>Surfaces over a grid. They can change while the level plays, so what they look like is asked for later.</summary>
    public List<(StableId Id, Entity Entity, string Material)> Grounds { get; } = [];

    public List<LooseProblem> Problems { get; } = [];

    /// <summary>Whether the same things are loose, and nothing has happened to them.</summary>
    public bool IsSame(LoosePlan other)
    {
        return _signature.SequenceEqual(other._signature);
    }

    /// <summary>Whether what they can hit is the same too.</summary>
    public bool HasSameOthers(LoosePlan other)
    {
        return _fixedSignature.SequenceEqual(other._fixedSignature);
    }

    public static LoosePlan Read(LevelDocument document, ConvexParts forms)
    {
        var plan = new LoosePlan();
        var registry = document.Registry;
        var hasLoose = false;
        foreach (var _ in registry.View<Loose>())
        {
            hasLoose = true;
            break;
        }

        // Most levels have nothing loose, and then nobody needs to know what stands still.
        if (!hasLoose)
        {
            return plan;
        }

        var joined = new Dictionary<Entity, Entity>();
        foreach (var row in registry.View<Joint>())
        {
            var joint = row.Item1;
            if (joint.Carries && registry.TryGetEntity(joint.Part, out var part) && (joint.On.IsNone || registry.TryGetEntity(joint.On, out _)))
            {
                joined.TryAdd(part, row.Entity);
            }
        }

        var owners = new Dictionary<Entity, (Entity? Root, bool Apart)>();
        var things = new Dictionary<Entity, LooseThing>();
        foreach (var entity in document.Objects())
        {
            var kind = document.KindOf(entity);
            if (registry.Has<Loose>(entity) && joined.ContainsKey(entity))
            {
                plan.Problem("joined", $"{document.NameOf(entity)} is marked as loose, but a joint moves it. So it goes where the joint says and does not fall.", document.IdOf(entity));
            }

            if (kind is LevelObjectKind.Group or LevelObjectKind.Layer or LevelObjectKind.Joint || document.IsHidden(entity))
            {
                continue;
            }

            if (registry.TryGet<HeightSurface>(entity, out var ground))
            {
                plan.Grounds.Add((document.IdOf(entity), entity, ground.Material));
                plan._fixedSignature.Add((document.IdOf(entity), ground));
                continue;
            }

            var pieces = document.PiecesOf(entity).Where(piece => piece is { IsPoint: false, IsPlaceholder: false } && !IsTrigger(piece)).ToList();
            var (root, apart) = Owner(entity, 0);
            if (root is not { } around)
            {
                plan.Others.AddRange(pieces.Select(piece => (entity, piece)));
                continue;
            }

            if (apart)
            {
                // What somebody has changed on something living stays with it.
                around = registry.Has<ByHand>(entity) && document.GroupOf(entity) is { } living ? living : entity;
            }

            if (!things.TryGetValue(around, out var thing))
            {
                things.Add(around, thing = new LooseThing(document.IdOf(around), document.NameOf(around), [], []));
            }

            thing.Objects.Add(entity);
            thing.Pieces.AddRange(pieces);
        }

        foreach (var thing in things.Values.OrderBy(thing => thing.Id))
        {
            var parts = thing.Pieces.Select(forms.Of).ToList();
            if (parts.TrueForAll(form => !form.HasInside))
            {
                plan.Problem("no_volume", thing.Pieces.Count == 0
                    ? $"{thing.Name} is marked as loose, but it has no shape that could fall."
                    : $"{thing.Name} is marked as loose, but it is open or as thin as nothing, so it has no weight. It stands still.", thing.Id);
                plan.Others.AddRange(thing.Pieces.Select(piece => (thing.Objects[0], piece)));
                continue;
            }

            if (parts.Exists(form => form.IsRough))
            {
                plan.Problem("rough_shape", $"{thing.Name} is too jagged to be calculated exactly. It collides as if its dents were filled in.", thing.Id);
            }

            plan.Things.Add(thing);
        }

        foreach (var row in registry.View<Joint>())
        {
            var joint = row.Item1;
            if (joint.Carries && registry.TryGetEntity(joint.On, out var on) && Owner(on, 0).Root != null && registry.TryGetEntity(joint.Part, out var part))
            {
                plan.Problem("joint_on_loose", $"{document.NameOf(row.Entity)} joins {document.NameOf(part)} with {document.NameOf(on)}, which is loose. {document.NameOf(on)} falls alone, because joints cannot hold loose things yet.", document.IdOf(on));
            }
        }

        foreach (var thing in plan.Things)
        {
            foreach (var entity in thing.Objects)
            {
                Sign(plan._signature, thing.Id, entity);
            }
        }

        foreach (var entity in plan.Others.Select(one => one.Object).Distinct())
        {
            Sign(plan._fixedSignature, StableId.None, entity);
        }

        return plan;

        // The nearest thing around an object that says how it moves: a joint, a mark, or nothing.
        (Entity? Root, bool Apart) Owner(Entity entity, int depth)
        {
            if (owners.TryGetValue(entity, out var known))
            {
                return known;
            }

            var own = joined.ContainsKey(entity) ? (null, false)
                : registry.TryGet<Loose>(entity, out var loose) ? (entity, loose.Apart && registry.Has<GroupMarker>(entity))
                : depth < 64 && document.GroupOf(entity) is { } group ? Owner(group, depth + 1)
                : ((Entity?)null, false);
            owners[entity] = own;
            return own;
        }

        void Sign(List<(StableId, object)> signature, StableId thing, Entity entity)
        {
            var id = document.IdOf(entity);
            signature.Add((id, (thing, document.PoseOf(entity))));
            if (document.ContentOf(entity) is { } content)
            {
                signature.Add((id, content));
            }
            else if (document.TryGetSolid(entity, out var solid))
            {
                signature.Add((id, solid));
            }
        }
    }

    // People walk through it, so stones fall through it.
    private static bool IsTrigger(LevelPiece piece)
    {
        return piece.Role is { } role && role.ClassName.StartsWith("trigger", StringComparison.OrdinalIgnoreCase);
    }

    private void Problem(string code, string message, StableId thing)
    {
        Problems.Add(new LooseProblem(code, message, thing));
    }
}
