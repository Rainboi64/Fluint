//
// KeepThings.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Levels.Geometry;
using Fluint.Layer.Levels.Operations;
using Fluint.Layer.Machines;
using Fluint.Layer.Mathematics;
using Fluint.Layer.Playing;
using Fluint.Layer.Properties;
using Fluint.Layer.Scripts;

namespace Fluint.Levels.Operations;

/// <summary>Makes what a run has done to things a part of the level.</summary>
public sealed record KeepThingsRequest
{
    [Description("Names or ids of objects, \"@selection\" for what is selected, or for what scripts have made: the name of the script, of the prefab, or of a single thing while it plays. Everything when left out.")]
    public IReadOnlyList<string>? Objects
    {
        get;
        init;
    }
}

public sealed class KeepThings(ILevelScripts? scripts = null) : LevelOperation<KeepThingsRequest>
{
    // One step in a shared level has room for no more, see Limits in Fluint.Multiplayer. A block says all its corners, and a copy only its prefab.
    private const int MostOfAGuest = 9_000, MostBlocksOfAGuest = 2_000;

    private const int LongestName = 80;

    public override string Name => "keep_things";

    public override string Description =>
        "Writes what this moment of a run has made of things into the level: where loose things lie, what scripts have moved, changed or removed, and what they have made. A copy of a prefab stays a copy, and what one script has made is in one group with its name. A copy that fell apart becomes a group of blocks. What is new and loose stays loose. "
        + "A machine that nothing joins to the level stays where it has come to, with its joints at rest. What other joints move is left as it is. machine-keep does this and ends the run.";

    protected override void Execute(KeepThingsRequest request, IEditContext context)
    {
        var (document, motion) = (context.Document, context.Document.Motion);
        if (motion.State == MotionState.Stopped)
        {
            throw new LevelEditException("not_running", "Nothing has changed, because the level does not run.", "Use machine-play or machine-run first.");
        }

        var changes = scripts?.ChangesIn(document) ?? [];
        // What a script has taken out of it is among the changes.
        var replaced = motion.Replaced();
        var loose = motion.Parts.Where(part => part.IsLoose && !part.Objects.All(replaced.Contains)).ToList();
        var machines = motion.Parts.Where(part => part.IsFree && !part.Objects.All(replaced.Contains)).ToList();
        if (request.Objects is { } names)
        {
            var parts = loose.Concat(machines).ToList();
            (parts, changes) = Choose(context, names, parts, changes);
            loose = [.. parts.Where(part => part.IsLoose)];
            // Whoever names a wheel means the machine. Without the others it would come apart.
            var named = parts.Where(part => part.IsFree).Select(part => part.Machine).ToHashSet();
            machines.RemoveAll(part => !named.Contains(part.Machine));
        }

        if (loose.Count == 0 && machines.Count == 0 && !changes.Any(change => change.CanKeep))
        {
            throw new LevelEditException("nothing_to_keep", request.Objects == null ? "Nothing here is other than the level says." : $"Nothing in {string.Join(", ", request.Objects)} is other than the level says.",
                "What is loose (set_loose) falls, and scripts on objects make, move and change things. What joints move is only kept as a whole, when nothing joins it to the level.");
        }

        CheckRoom(document, changes);
        MakeRepeatsPlain(context, [.. loose, .. machines], changes);
        foreach (var part in loose.Where(part => part.Motion != RigidMotion.None && part.Copy == null))
        {
            context.MoveWithTextures([.. part.Objects.Where(entity => document.Registry.TryGetEntity(document.IdOf(entity), out _) && !replaced.Contains(entity))], part.Motion.Moved, part.Motion.Moved);
        }

        foreach (var machine in machines.GroupBy(part => part.Machine))
        {
            MoveMachine(context, [.. machine]);
        }

        foreach (var change in changes.Where(change => change is { Of: not null, IsGone: false }))
        {
            Change(context, change.Of!.Value, change);
        }

        Make(context, [.. changes.Where(change => change.Of == null)]);
        Remove(context, [.. changes.Where(change => change.IsGone).Select(change => change.Of!.Value)]);
        if (changes.Where(change => change is { IsOtherInside: true }).Select(change => change.Name).ToList() is { Count: > 0 } others)
        {
            context.Warn($"In {Some(others)} scripts have moved or changed single parts. A copy is always as its prefab says, so those parts are at rest again. detach_copy, before the level plays, makes normal objects of a copy, and those are kept with all parts.");
        }
    }

    // All of it as what carries it has moved. So the joints fit as before, and the wheels are turned as the level says.
    private static void MoveMachine(IEditContext context, IReadOnlyList<MovingPart> parts)
    {
        var document = context.Document;
        var motion = parts.Single(part => part.Carries).Motion;
        if (motion == RigidMotion.None)
        {
            return;
        }

        var objects = parts.SelectMany(part => part.Objects).ToHashSet();
        foreach (var part in parts)
        {
            if (document.Registry.TryGetEntity(part.Id, out var entity))
            {
                objects.UnionWith(document.AllMembersOf(entity).Where(document.Registry.Has<Joint>));
            }
        }

        context.MoveWithTextures([.. objects.OrderBy(document.IdOf)], motion.Moved, motion.Moved);
    }

    // The others of a repeat follow the first. When only some of them have moved that would not be what is seen now, so they become normal objects.
    private static void MakeRepeatsPlain(IEditContext context, IReadOnlyList<MovingPart> loose, IReadOnlyList<StageChange> changes)
    {
        var document = context.Document;
        if (!document.Repeats.HasAny)
        {
            return;
        }

        var together = new Dictionary<Entity, MovingPart>();
        var moved = new List<(Entity Entity, bool IsCopy)>();
        foreach (var part in loose.Where(part => part.Motion != RigidMotion.None))
        {
            moved.AddRange(part.Objects.Select(entity => (entity, part.Copy != null)));
            foreach (var entity in part.Copy == null ? part.Objects : [])
            {
                together[entity] = part;
            }
        }

        moved.AddRange(changes.Where(change => change.Of != null).Select(change => (change.Of!.Value, false)));
        // A script that moves a repeat has moved the first with it.
        var whole = changes.Where(change => change is { Of: not null, Place: not null, IsGone: false }).Select(change => change.Of!.Value).Where(document.Registry.Has<Repeat>).ToHashSet();
        var found = new List<Entity>();
        foreach (var (entity, isCopy) in moved)
        {
            // The outermost first: each of its others gets the inner ones as they are, and then the inner one of the first is made plain.
            for (var repeat = isCopy ? entity : document.Repeats.Around(entity); repeat is { } around; repeat = document.Repeats.Around(around))
            {
                if (!(together.TryGetValue(entity, out var part) && together.GetValueOrDefault(around) == part) && !found.Contains(around) && (isCopy || !whole.Contains(around)) && document.Repeats.Of(around) is { Places.Length: > 0 })
                {
                    found.Add(around);
                }
            }
        }

        foreach (var repeat in found.OrderBy(repeat => Depth(document, repeat)))
        {
            var name = document.NameOf(repeat);
            var others = PlainRepeats.Convert(context, repeat);
            foreach (var part in loose.Where(part => part.Copy != null && part.Objects[0] == repeat && part.Motion != RigidMotion.None))
            {
                context.MoveWithTextures(others[part.Copy!.Value], part.Motion.Moved, part.Motion.Moved);
            }

            context.Warn($"{name} is no repeat any more but a group of normal objects, because they have not all moved in the same way.");
        }

        static int Depth(LevelDocument document, Entity entity)
        {
            var depth = 0;
            for (var group = document.GroupOf(entity); group is { } around && depth < 64; group = document.GroupOf(around))
            {
                depth++;
            }

            return depth;
        }
    }

    // A name can mean an object, and also what was made: after the second Keep there are a script "settlers" and a group of that name.
    private static (List<MovingPart>, IReadOnlyList<StageChange>) Choose(IEditContext context, IReadOnlyList<string> names, List<MovingPart> loose, IReadOnlyList<StageChange> changes)
    {
        var made = new HashSet<StageChange>(ReferenceEqualityComparer.Instance);
        var others = new List<string>();
        foreach (var name in names)
        {
            var found = changes.Where(change => change.Of == null && (IsCalled(change, name) || (change.Whole is { Of: null } whole && IsCalled(whole, name)))).ToList();
            made.UnionWith(found);
            if (found.Count == 0 || context.Document.FindByName(name).Count > 0)
            {
                others.Add(name);
            }
        }

        var objects = others.Count == 0 ? [] : context.FindAll(others).SelectMany(entity => context.Document.AllMembersOf(entity).Prepend(entity)).ToHashSet();
        if (others.Count > 0)
        {
            objects.UnionWith(others.Where(name => context.FindAll([name]).Any(entity => context.Document.KindOf(entity) == LevelObjectKind.Layer)).SelectMany(name => context.FindMembers([name])));
        }

        return ([.. loose.Where(part => part.Objects.Any(objects.Contains))], [.. changes.Where(change => (change.Of ?? change.Whole?.Of) is { } of ? objects.Contains(of) : made.Contains(change))]);

        static bool IsCalled(StageChange change, string name)
        {
            return change.Name == name || change.By == name || TitleOf(change) == name || change.Prefab == name || (change.Prefab.Length > 0 && LevelFiles.PrefabNameOf(change.Prefab) == name);
        }
    }

    private static void CheckRoom(LevelDocument document, IReadOnlyList<StageChange> changes)
    {
        if (document.Sharing is not { IsActive: true, Me: not LevelSharing.HostNumber })
        {
            return;
        }

        var (things, blocks) = (changes.Count, changes.Count(change => change.Piece != null));
        if (things > MostOfAGuest || blocks > MostBlocksOfAGuest)
        {
            throw new LevelEditException("too_many_objects", string.Create(CultureInfo.InvariantCulture, $"That would be {things} things, {blocks} of them new blocks. One step of a guest in a shared level can have at most {MostOfAGuest}, and {MostBlocksOfAGuest} new blocks."),
                "Keep some of them by name, or ask the host of the level to keep it.");
        }
    }

    private static void Change(IEditContext context, Entity entity, StageChange change)
    {
        if (change.Factor is { } factor)
        {
            ItemWriter.Grow(context, entity, factor);
        }

        if (change.Place is { } place)
        {
            var before = context.Document.PoseOf(entity);
            context.MoveWithTextures([entity], point => place.ToWorld(before.ToLocal(point)), _ => place);
        }

        if (change.Material is { } material && context.Document.TryGetSolid(entity, out var solid))
        {
            context.Set(entity, new SolidShape(solid.WithFaces(face => face with { Material = material })));
        }

        if (change.Role is { ClassName.Length: > 0 } role)
        {
            context.Set(entity, role);
        }
        else if (change.Role != null)
        {
            context.Remove<EntityClass>(entity);
        }

        if (change.IsHidden is { } isHidden)
        {
            ItemWriter.Write(context, entity, new ItemChange.Hide(isHidden));
        }

        foreach (var (type, value) in change.Parts)
        {
            context.SetPart(entity, type, value);
        }
    }

    private static void Make(IEditContext context, IReadOnlyList<StageChange> made)
    {
        if (made.Count == 0)
        {
            return;
        }

        var document = context.Document;
        var names = new NewNames(document);
        var groups = new Dictionary<string, StableId>(StringComparer.Ordinal);
        var broken = new Dictionary<StageChange, StableId>(ReferenceEqualityComparer.Instance);
        var pieces = made.Where(change => change is { Whole: not null, FallsWith: not null }).CountBy(change => change.FallsWith!.Value).Where(pair => pair.Value > 1).ToDictionary(pair => pair.Key, _ => StableId.None);

        // On a layer that is hidden nobody would see any more what was there a moment ago.
        var isUnseen = document.Registry.TryGetEntity(context.Session.ActiveLayer, out var layer) && document.IsHidden(layer);
        foreach (var change in made)
        {
            var isPieceOfMany = change is { Whole: not null, FallsWith: { } with } && pieces.ContainsKey(with);
            var place = change.Place!.Value;
            var entity = New(names.Numbered(change.Prefab.Length > 0 ? LevelFiles.PrefabNameOf(change.Prefab) : WithoutNumber(change.Name[(change.Name.LastIndexOf('/') + 1)..])));
            context.Set(entity, new GroupMember(isPieceOfMany ? PieceFor(change) : change.Whole is { } whole ? BrokenFor(whole) : MadeBy(change)));
            if (change.Whole?.Of is { } from)
            {
                StayOnLayer(entity, from);
            }

            if (change.FallsWith != null && !isPieceOfMany)
            {
                context.Set(entity, new Loose());
            }

            context.Set(entity, place);
            if (change.Prefab.Length > 0)
            {
                context.Set(entity, new PrefabLink(change.Prefab).WithFactor(change.Factor ?? Vector3.One));
            }
            else if (change.Piece is { Solid: { } solid } piece)
            {
                // Its place is the middle of it, as for every block, and its texture stays as it was seen.
                var inside = solid.WithPositions(vertex => piece.Pose.ToWorld(vertex.Position).ToVector3());
                context.Set(entity, new SolidShape(inside.KeepTextures(piece.TexturePose.ToWorld(piece.Pose.ToLocal(Pose.Identity)), place)));
            }

            if (change.Role is { ClassName.Length: > 0 } role)
            {
                context.Set(entity, role);
            }
        }

        Entity New(string name)
        {
            var entity = context.Create(name, name);
            if (isUnseen)
            {
                context.Remove<OnLayer>(entity);
            }

            return entity;
        }

        StableId MadeBy(StageChange change)
        {
            var title = TitleOf(change);
            if (!groups.TryGetValue(title, out var group))
            {
                groups.Add(title, group = document.IdOf(GroupFor(title)));
            }

            return group;
        }

        // The pieces of a copy stay together, where the copy was.
        StableId BrokenFor(StageChange whole)
        {
            if (broken.TryGetValue(whole, out var known))
            {
                return known;
            }

            var group = New(names.Numbered(whole.Of is { } copy ? WithoutNumber(document.NameOf(copy)) : LevelFiles.PrefabNameOf(whole.Prefab)));
            context.Set(group, new GroupMarker());
            if (whole.Of is not { } of)
            {
                context.Set(group, new GroupMember(MadeBy(whole)));
            }
            else
            {
                StayOnLayer(group, of);
                if (document.GroupOf(of) is { } around)
                {
                    context.Set(group, new GroupMember(document.IdOf(around)));
                }
            }

            broken.Add(whole, known = document.IdOf(group));
            return known;
        }

        void StayOnLayer(Entity entity, Entity copy)
        {
            if (document.Registry.TryGet<OnLayer>(copy, out var on))
            {
                context.Set(entity, on);
            }
            else
            {
                context.Remove<OnLayer>(entity);
            }
        }

        // Several blocks that fall as one.
        StableId PieceFor(StageChange change)
        {
            var with = change.FallsWith!.Value;
            if (pieces[with].IsNone)
            {
                var group = New(names.Numbered(change.Group.Length > 0 ? WithoutNumber(change.Group) : "piece"));
                context.Set(group, new GroupMarker());
                context.Set(group, new Loose());
                context.Set(group, new GroupMember(BrokenFor(change.Whole!)));
                if (change.Whole!.Of is { } of)
                {
                    StayOnLayer(group, of);
                }

                pieces[with] = document.IdOf(group);
            }

            return pieces[with];
        }

        // The second time a run is kept, what it has made comes to the rest, unless somebody has given that group a meaning of its own.
        Entity GroupFor(string title)
        {
            foreach (var known in document.FindByName(title))
            {
                if (document.KindOf(known) == LevelObjectKind.Group && document.GroupOf(known) == null && !document.IsHidden(known) && !document.Registry.Has<Loose>(known) && !document.Registry.Has<ObjectScripts>(known)
                    && !document.MembersOf(known).Any(document.Registry.Has<Joint>))
                {
                    return known;
                }
            }

            var group = New(names.Free(title));
            context.Set(group, new GroupMarker());
            return group;
        }
    }

    private static void Remove(IEditContext context, IReadOnlyList<Entity> gone)
    {
        if (gone.Count == 0)
        {
            return;
        }

        var document = context.Document;
        var groups = gone.Where(entity => document.KindOf(entity) == LevelObjectKind.Group).ToList();
        context.DeleteJointsOf(gone);
        foreach (var entity in gone.Except(groups).Where(document.Registry.IsAlive))
        {
            context.Delete(entity);
        }

        // Something hidden in it was never there for scripts, so it stays.
        foreach (var group in groups.Where(group => document.AllMembersOf(group).All(groups.Contains)))
        {
            context.Delete(group);
        }
    }

    private static string TitleOf(StageChange change)
    {
        var title = Clean(ScriptFiles.TitleOf(change.By));
        return title.Length > 0 ? title : "made";
    }

    // The box "make" makes make-1, make-2 and so on.
    private static string WithoutNumber(string name)
    {
        var dash = name.LastIndexOf('-');
        var clean = Clean(dash > 0 && int.TryParse(name.AsSpan(dash + 1), NumberStyles.None, CultureInfo.InvariantCulture, out _) ? name[..dash] : name);
        return clean.Length > 0 ? clean : "block";
    }

    private static string Clean(string name)
    {
        var clean = string.Concat(name.Where(letter => !char.IsControl(letter))).TrimStart('@', ' ');
        return (clean.Length > LongestName ? clean[..LongestName] : clean).Trim();
    }

    private static string Some(List<string> names)
    {
        return string.Join(", ", names.Take(3)) + (names.Count > 3 ? string.Create(CultureInfo.InvariantCulture, $" and {names.Count - 3} more") : "");
    }
}
