//
// PlainRepeats.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Mathematics;

namespace Fluint.Levels.Operations;

/// <summary>Turns repeats into normal objects.</summary>
internal static class PlainRepeats
{
    private const int Most = 20_000, MostOfAGuest = 9_000;

    /// <summary>The repeats among these. A group stands for those in it, and a repeat only for itself: one in it stays one, in each of the others too.</summary>
    public static List<Entity> FindRepeats(this IEditContext context, IReadOnlyList<string> references)
    {
        var (document, registry) = (context.Document, context.Document.Registry);
        if (!document.Repeats.HasAny)
        {
            return [];
        }

        var found = new List<Entity>();
        foreach (var entity in context.FindAll(references))
        {
            if (registry.Has<Repeat>(entity))
            {
                found.Add(entity);
            }
            else if (document.KindOf(entity) is LevelObjectKind.Group or LevelObjectKind.Layer)
            {
                var inside = document.KindOf(entity) == LevelObjectKind.Group ? document.AllMembersOf(entity) : document.Objects().Where(member => document.LayerOf(member) == entity);
                found.AddRange(inside.Where(registry.Has<Repeat>));
            }
        }

        var all = found.Distinct().ToList();
        var within = all.SelectMany(document.AllMembersOf).ToHashSet();
        return [.. all.Where(entity => !within.Contains(entity))];
    }

    /// <summary>Makes a copy of the first for each of the others. The repeat becomes a group with all of them.</summary>
    /// <returns>For each of the others what of it has a place of its own.</returns>
    public static IReadOnlyList<IReadOnlyList<Entity>> Convert(IEditContext context, Entity repeat)
    {
        var (document, registry) = (context.Document, context.Document.Registry);
        registry.TryGet<Repeat>(repeat, out var numbers);
        var (name, frame) = (document.NameOf(repeat), document.PoseOf(repeat));
        if (document.Repeats.Of(repeat)?.Problem is { } problem)
        {
            throw new LevelEditException("too_large", $"{name} cannot become normal objects. {problem}");
        }

        var places = document.Repeats.Of(repeat)!.Places;
        var trees = document.MembersOf(repeat).Select(member => (IReadOnlyList<Entity>)[member, .. document.AllMembersOf(member)]).ToList();
        CheckRoom(document, name, trees.Sum(tree => tree.Count) * (long)places.Length);
        var isMirror = numbers.Kind == RepeatKind.Mirror;
        if (isMirror && trees.SelectMany(tree => tree).FirstOrDefault(registry.Has<Grown>) is { IsNull: false } living)
        {
            throw new LevelEditException("cannot_mirror", $"{document.NameOf(living)} has grown from a script, and what grows cannot be mirrored.", $"Use make_plain on {document.NameOf(living)} first, or leave it out of {name}.");
        }

        var names = new NewNames(document);
        var made = new List<IReadOnlyList<Entity>>();
        foreach (var place in places)
        {
            var ids = new Dictionary<StableId, StableId>();
            var copies = new List<Entity>();
            foreach (var tree in trees)
            {
                CopyTree(context, tree, names, ids, copies);
            }

            foreach (var copy in copies)
            {
                context.MapOn(copy, ids);
            }

            context.KeepTogether(ids);

            var movable = copies.Where(copy => document.KindOf(copy) != LevelObjectKind.Group && (registry.Has<Pose>(copy) || !registry.Has<ByHand>(copy))).ToList();
            made.Add(movable);
            if (isMirror)
            {
                // Blocks exactly as they were shown: which way an image lies in a mirror is a choice.
                foreach (var block in movable.Where(copy => document.KindOf(copy) == LevelObjectKind.Solid))
                {
                    var pose = document.PoseOf(block);
                    document.TryGetSolid(block, out var solid);
                    var mirrored = RepeatContent.Mirror(new LevelPiece(StableId.None, "", solid, pose, pose), frame);
                    context.Set(block, mirrored.Pose);
                    context.Set(block, new SolidShape(mirrored.Solid!));
                }

                context.MapObjects([.. movable.Where(copy => document.KindOf(copy) != LevelObjectKind.Solid)], point => Repeat.Reflect(frame, point), true);
            }
            else
            {
                context.MoveWithTextures(movable, place.ToWorld, place.ToWorld);
            }
        }

        context.LetGoOf(repeat); // What was measured on one of the others would not know which object that is now.
        context.Remove<Repeat>(repeat);
        context.Remove<Pose>(repeat);
        return made;
    }

    private static void CheckRoom(LevelDocument document, string name, long count)
    {
        var most = document.Sharing is { IsActive: true, Me: not LevelSharing.HostNumber } ? MostOfAGuest : Most;
        if (count > most)
        {
            throw new LevelEditException("too_many_objects", string.Create(CultureInfo.InvariantCulture, $"{name} would become {count:#,0} normal objects, and one step can make at most {most:#,0}."),
                "Use fewer, or make a prefab of what is repeated, which is one object.");
        }
    }

    private static void CopyTree(IEditContext context, IReadOnlyList<Entity> tree, NewNames names, Dictionary<StableId, StableId> ids, List<Entity> copies)
    {
        var (document, registry) = (context.Document, context.Document.Registry);
        var oldName = document.NameOf(tree[0]);
        var newName = names.Next(oldName);
        foreach (var entity in tree)
        {
            var name = entity == tree[0] ? newName : LevelNames.InStep(document.NameOf(entity), oldName, newName) is { } inStep ? names.Free(inStep) : names.Next(document.NameOf(entity));
            var copy = context.Copy(entity, name);
            ids.Add(document.IdOf(entity), document.IdOf(copy));
            copies.Add(copy);

            // Groups come before their members, so the new group's id is known.
            if (registry.TryGet<GroupMember>(copy, out var member) && ids.TryGetValue(member.Group, out var group))
            {
                context.Set(copy, new GroupMember(group));
            }
        }
    }
}
