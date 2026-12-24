//
// GrownOnStep.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Editor;

/// <summary>
///     What an edit means for things that grow on what it changed. Here and not in the operations, so that none of them has to know
///     about it, also not those that somebody writes later. It is a part of the same step, so undo needs to know nothing either.
/// </summary>
internal static class GrownOnStep
{
    // What a person cannot see. Two ways of calculating the same movement differ by less.
    private const float Same = 1e-3f;

    /// <param name="context">Of the edit.</param>
    /// <param name="changes">All that it has changed.</param>
    /// <exception cref="LevelEditException">Something would grow on itself.</exception>
    public static void Finish(IEditContext context, IReadOnlyList<Change> changes)
    {
        var document = context.Document;
        if (changes.Count == 0 || !HasAny(document))
        {
            return;
        }

        var edited = EntityChanges.Group(changes).Where(entity => entity.Before || entity.After).ToDictionary(entity => entity.Id);
        var links = new GrowthLinks(document);
        RefuseCircles(document, edited.Values, links);
        var above = Above(document);
        KeepPlaces(context, edited, above);
        Follow(context, edited, above, links);
    }

    private static bool HasAny(LevelDocument document)
    {
        foreach (var _ in document.Registry.View<GrownOn>())
        {
            return true;
        }

        return false;
    }

    private static void RefuseCircles(LevelDocument document, IEnumerable<EntityChanges> edited, GrowthLinks links)
    {
        foreach (var entity in edited)
        {
            if (entity.After && entity.Components.Values.Any(value => value.New is GrownOn or GroupMember) && links.CircleThrough(entity.Id) is { } circle)
            {
                throw new LevelEditException("grows_in_circle", circle, "What something grows on has to be there first. Let it grow on something else (set_growth with \"on\").");
            }
        }
    }

    /// <summary>By what is named in <see cref="GrownOn" />: the objects that grow on it, in a fixed order.</summary>
    private static ILookup<StableId, (StableId Id, Entity Entity, GrownOn On)> Above(LevelDocument document)
    {
        var all = new List<(StableId Id, Entity Entity, GrownOn On)>();
        foreach (var row in document.Registry.View<GrownOn>())
        {
            all.Add((document.IdOf(row.Entity), row.Entity, row.Item1));
        }

        return all.OrderBy(one => one.Id).SelectMany(one => one.On.Things.Distinct().Select(thing => (Thing: thing, One: one))).ToLookup(pair => pair.Thing, pair => pair.One);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Deleted
    // ---------------------------------------------------------------------------------------------------------

    private static void KeepPlaces(IEditContext context, Dictionary<StableId, EntityChanges> edited, ILookup<StableId, (StableId Id, Entity Entity, GrownOn On)> above)
    {
        var registry = context.Document.Registry;
        foreach (var deleted in edited.Values.Where(entity => entity is { Before: true, After: false }))
        {
            foreach (var (_, entity, _) in above[deleted.Id])
            {
                var name = deleted.Components.Values.Select(value => value.Old).OfType<ObjectName>().Select(old => old.Value).FirstOrDefault() ?? "";
                registry.TryGet<GrownOnGone>(entity, out var gone);
                context.Set(entity, new GrownOnGone([.. gone.Things.Where(one => one.Id != deleted.Id), context.Document.Growths.Keep(entity, deleted.Id, name)]));
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Moved
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>
    ///     When a thing is moved or turned without getting another form, everything on it goes with it. It would grow again anyway;
    ///     this way it stays where it is on the thing, and as what it is relative to it is the same, nothing has to be calculated.
    /// </summary>
    private static void Follow(IEditContext context, Dictionary<StableId, EntityChanges> edited, ILookup<StableId, (StableId Id, Entity Entity, GrownOn On)> above, GrowthLinks links)
    {
        var document = context.Document;
        var registry = document.Registry;
        var moved = new Dictionary<StableId, (Pose Old, Pose New)>();
        foreach (var (id, entity) in edited)
        {
            if (entity is { Before: true, After: true } && !HasOtherForm(entity)
                && entity.Components.Values.FirstOrDefault(value => value is { Old: Pose, New: Pose }) is { Old: Pose old, New: Pose now } && old != now)
            {
                moved.Add(id, (old, now));
            }
        }

        var waiting = new Queue<StableId>(moved.Keys.Order());
        while (waiting.TryDequeue(out var id))
        {
            foreach (var thing in Named(id))
            {
                foreach (var (upper, entity, on) in above[thing])
                {
                    // What was moved itself in this edit goes where the person wants it.
                    if (moved.ContainsKey(upper) || (edited.TryGetValue(upper, out var own) && (!own.Before || own.Components.Values.Any(value => value.Old is Pose || value.New is Pose)))
                        || !registry.TryGet<Pose>(entity, out var pose) || Together(on, pose) is not { } motion
                        || document.Sharing?.HoldOver(document, [upper], hold => ReferenceEquals(hold.Session, context.Session)) != null)
                    {
                        continue;
                    }

                    var next = Moved(pose, motion);
                    context.Set(entity, next);
                    moved.Add(upper, (pose, next));
                    waiting.Enqueue(upper);
                    foreach (var member in links.MembersOf(upper).Where(member => registry.Has<ByHand>(member)))
                    {
                        if (!edited.ContainsKey(document.IdOf(member)) && registry.TryGet<Pose>(member, out var place))
                        {
                            context.Set(member, Moved(place, motion));
                        }
                    }
                }
            }
        }

        // What others may call this object: itself, and the groups around it.
        IEnumerable<StableId> Named(StableId id)
        {
            var seen = new HashSet<StableId>();
            for (StableId? current = id; current is { } name && seen.Add(name);)
            {
                yield return name;
                current = registry.TryGetEntity(name, out var entity) && document.GroupOf(entity) is { } group ? document.IdOf(group) : null;
            }
        }

        // The movement that all it grows on have made, or null when one of them stayed or went somewhere else.
        (Pose Old, Pose New)? Together(GrownOn on, Pose pose)
        {
            (Pose Old, Pose New)? first = null;
            var expected = default(Pose);
            foreach (var part in on.Things.SelectMany(links.Open))
            {
                if (!moved.TryGetValue(document.IdOf(part), out var motion))
                {
                    return null;
                }

                if (first == null)
                {
                    (first, expected) = (motion, Moved(pose, motion));
                }
                else if (Moved(pose, motion) is var other && ((other.Position - expected.Position).Length() > Same || !IsSameTurn(other.Rotation, expected.Rotation)))
                {
                    return null;
                }
            }

            return first;
        }
    }

    private static bool IsSameTurn(Quaternion a, Quaternion b)
    {
        return Math.Abs(a.X * b.X + a.Y * b.Y + a.Z * b.Z + a.W * b.W) > 0.999999f;
    }

    private static Pose Moved(Pose pose, (Pose Old, Pose New) motion)
    {
        // Only pushed: then its rotation stays the same to the last digit, however often that happens.
        return motion.Old.Rotation == motion.New.Rotation
            ? pose with { Position = ((Double3)pose.Position + ((Double3)motion.New.Position - motion.Old.Position)).ToVector3() }
            : motion.New.ToWorld(motion.Old.ToLocal(pose));
    }

    // Making something larger moves its middle too, but not what is on it.
    private static bool HasOtherForm(EntityChanges entity)
    {
        return entity.Components.Values.Any(value => value switch
        {
            { Old: SolidShape old, New: SolidShape now } => !old.Solid.Vertices.AsSpan().SequenceEqual(now.Solid.Vertices.AsSpan()),
            { Old: PrefabLink old, New: PrefabLink now } => old != now,
            { Old: SolidShape or PrefabLink } or { New: SolidShape or PrefabLink } => true,
            _ => false
        });
    }
}
