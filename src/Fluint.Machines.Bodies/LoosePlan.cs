//
// LoosePlan.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Localization;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Bodies;

/// <summary>One loose thing: an object, a group that is one piece, or one of the others of a repeat, see <see cref="MovingPart.Copy" />.</summary>
internal sealed record LooseThing(StableId Id, string Name, List<Entity> Objects, List<LevelPiece> Pieces, int? Copy = null);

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

    /// <param name="document">The level.</param>
    /// <param name="forms">Knows the shapes.</param>
    /// <param name="matter">Knows the weights.</param>
    /// <param name="withOthers">Read what stands still also when nothing is marked, because scripts make things loose.</param>
    public static LoosePlan Read(LevelDocument document, ConvexParts forms, IMatter matter, bool withOthers = false)
    {
        var plan = new LoosePlan();
        var registry = document.Registry;
        var marks = new LooseMarks(document);

        // Most levels have nothing loose, and then nobody needs to know what stands still.
        if (!marks.HasAny && !withOthers)
        {
            return plan;
        }

        // What carries a machine is a part of it.
        var carriers = marks.Carriers.ToHashSet();
        var known = new Dictionary<Entity, LooseThing>();
        var copies = new List<LooseThing>();
        foreach (var entity in document.Objects())
        {
            var kind = document.KindOf(entity);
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

            if (kind == LevelObjectKind.Repeat && FallsAlone(entity))
            {
                copies.AddRange(CopiesOf(document, entity));
                continue;
            }

            var pieces = matter.PiecesOf(document, entity);
            if (marks.PieceOf(entity) is not { } around || carriers.Contains(around))
            {
                plan.Others.AddRange(pieces.Select(piece => (entity, piece)));
                continue;
            }

            if (!known.TryGetValue(around, out var thing))
            {
                known.Add(around, thing = new LooseThing(document.IdOf(around), document.NameOf(around), [], []));
            }

            thing.Objects.Add(entity);
            thing.Pieces.AddRange(pieces);
        }

        foreach (var thing in known.Values.Concat(copies).OrderBy(thing => thing.Id))
        {
            var parts = thing.Pieces.Select(forms.Of).ToList();
            if (parts.TrueForAll(form => !form.HasInside))
            {
                plan.Problem("no_volume", thing.Pieces.Count == 0
                    ? $"{thing.Name} is marked as loose, but it has no shape that could fall."
                    : $"{thing.Name} is marked as loose, but it is open or as thin as nothing, so it has no weight. It stands still.", thing.Id,
                    new LocalText("problem.no_volume", "{0} cannot fall.", LocalText.Called(thing.Name)),
                    thing.Pieces.Count == 0 ? new LocalText("problem.no_volume.empty", "It has no shape.") : new LocalText("problem.no_volume.open", "It is open or as thin as nothing, so it has no weight."));
                plan.Others.AddRange(thing.Pieces.Select(piece => (thing.Objects[0], piece)));
                continue;
            }

            if (parts.Exists(form => form.IsRough))
            {
                plan.Problem("rough_shape", $"{thing.Name} is too jagged to be calculated exactly. It collides as if its dents were filled in.", thing.Id);
            }

            plan.Things.Add(thing);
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

        // Whether each of the others of a repeat falls by itself: when the first does.
        bool FallsAlone(Entity repeat)
        {
            if (marks.PieceOf(repeat) is { } with && (with != repeat || registry.TryGet<Loose>(repeat, out var own) && !own.Apart))
            {
                return false; // All together, with something around it or as one piece.
            }

            var first = document.AllMembersOf(repeat).Where(member => document.KindOf(member) != LevelObjectKind.Group && document.PiecesOf(member).Any(piece => piece.Solid != null)).Select(marks.PieceOf).ToList();
            var loose = first.OfType<Entity>().Distinct().Count();
            if (loose == 0 || document.Repeats.Of(repeat) is not { Places.Length: > 0 })
            {
                return false;
            }

            var name = document.NameOf(repeat);
            if (first.Contains(null))
            {
                plan.Problem("partly_loose_repeat", $"Only a part of what {name} repeats is loose. It falls from the first, and the others stand still. make_plain makes normal objects of all, and then it falls from each.", document.IdOf(repeat),
                    new LocalText("problem.partly_loose_repeat", "Only the first one in {0} falls.", LocalText.Called(name)), new LocalText("problem.partly_loose_repeat.why", "The others stand still, because only a part of it is loose."));
                return false;
            }

            if (loose > 1)
            {
                plan.Problem("repeat_in_pieces", $"What {name} repeats is {loose} loose things. Those of the first fall one by one, and each of the others in one piece. make_plain makes normal objects of all, and then all fall one by one.", document.IdOf(repeat),
                    new LocalText("problem.repeat_in_pieces", "Only the first one in {0} falls apart.", LocalText.Called(name)), new LocalText("problem.repeat_in_pieces.why", "Each of the others falls in one piece."));
            }

            return true;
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

    private static IEnumerable<LooseThing> CopiesOf(LevelDocument document, Entity repeat)
    {
        var (id, name, content) = (document.IdOf(repeat), document.NameOf(repeat), document.Repeats.Of(repeat)!);
        for (var i = 0; i < content.Places.Length; i++)
        {
            var place = content.Places[i];
            yield return new LooseThing(IdOf(id, i), string.Create(CultureInfo.InvariantCulture, $"{name}/{i + 2}"), [repeat],
                [.. content.Shape.Where(piece => piece is { Solid: not null, IsHidden: false }).Select(piece => piece with { Pose = place.ToWorld(piece.Pose) })], i);
        }
    }

    // Always the same for the same one, so that a run goes on in another version of this module.
    private static StableId IdOf(StableId repeat, int copy)
    {
        var mixed = (repeat.Peer ^ (repeat.Sequence * 0x9E3779B97F4A7C15)) * 0xBF58476D1CE4E5B9;
        return new StableId((mixed ^ (mixed >> 29)) | 1, (ulong)copy);
    }

    private void Problem(string code, string message, StableId thing, LocalText? inShort = null, LocalText? reason = null)
    {
        Problems.Add(new LooseProblem(code, message, thing) { Short = inShort, Reason = reason });
    }
}
