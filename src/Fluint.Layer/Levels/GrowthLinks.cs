//
// GrowthLinks.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;

namespace Fluint.Layer.Levels;

/// <summary>Follows what grows on what in a level, once. Make a new one after the level has changed.</summary>
public sealed class GrowthLinks(LevelDocument document)
{
    private readonly Dictionary<StableId, IReadOnlyList<Entity>> _opened = [];
    private ILookup<StableId, Entity>? _members;

    /// <summary>
    ///     The objects with a form that a thing stands for: itself, everything in a group, and for a piece that was changed by hand
    ///     the living object it belongs to. Always in the same order. Empty when it is not there.
    /// </summary>
    public IReadOnlyList<Entity> Open(StableId thing)
    {
        if (_opened.TryGetValue(thing, out var known))
        {
            return known;
        }

        var found = new List<Entity>();
        var seen = new HashSet<StableId>();
        var waiting = new Queue<StableId>([thing]);
        while (waiting.TryDequeue(out var id))
        {
            if (!seen.Add(id) || !document.Registry.TryGetEntity(id, out var entity))
            {
                continue;
            }

            if (document.Registry.Has<GroupMarker>(entity))
            {
                foreach (var member in MembersOf(id))
                {
                    waiting.Enqueue(document.IdOf(member));
                }

                if (document.Registry.Has<Repeat>(entity))
                {
                    found.Add(entity); // The others, beside the first.
                }
            }
            else if (document.Registry.Has<ByHand>(entity) && document.GroupOf(entity) is { } whole)
            {
                waiting.Enqueue(document.IdOf(whole));
            }
            else
            {
                found.Add(entity);
            }
        }

        return _opened[thing] = [.. found.OrderBy(document.IdOf)];
    }

    /// <summary>What is directly in a group or a living object, in a fixed order.</summary>
    public IEnumerable<Entity> MembersOf(StableId group)
    {
        if (_members == null)
        {
            var all = new List<(StableId Group, StableId Id, Entity Entity)>();
            foreach (var row in document.Registry.View<GroupMember>())
            {
                all.Add((row.Item1.Group, document.IdOf(row.Entity), row.Entity));
            }

            _members = all.OrderBy(member => member.Id).ToLookup(member => member.Group, member => member.Entity);
        }

        return _members[group];
    }

    /// <summary>Why something would have to be there before itself, as a sentence, or null when there is no circle.</summary>
    /// <param name="from">An object in it: a living one, or something in a group that others grow on.</param>
    public string? CircleThrough(StableId from)
    {
        if (!document.Registry.TryGetEntity(from, out var start))
        {
            return null;
        }

        var cameFrom = new Dictionary<Entity, Entity>();
        var waiting = new Queue<Entity>([start]);
        while (waiting.TryDequeue(out var entity))
        {
            foreach (var next in Needs(entity))
            {
                if (next == start)
                {
                    var names = new List<string> { document.NameOf(start) };
                    for (var step = entity; step != start; step = cameFrom[step])
                    {
                        names.Insert(0, document.NameOf(step));
                    }

                    names.Insert(0, document.NameOf(start));
                    return names.Count == 2 ? $"{names[0]} would grow on itself." : $"{names[0]} would grow on itself, by way of {string.Join(" and ", names.Skip(1).SkipLast(1))}.";
                }

                if (cameFrom.TryAdd(next, entity))
                {
                    waiting.Enqueue(next);
                }
            }
        }

        return null;
    }

    // What has to have its form before this has one.
    private IEnumerable<Entity> Needs(Entity entity)
    {
        var id = document.IdOf(entity);
        if (document.Registry.TryGet<GrownOn>(entity, out var on))
        {
            foreach (var thing in on.Things)
            {
                if (document.Registry.TryGetEntity(thing, out var below))
                {
                    yield return below;
                }
            }
        }

        if (document.Registry.Has<GroupMarker>(entity))
        {
            foreach (var member in MembersOf(id))
            {
                yield return member;
            }
        }
        else if (document.Registry.Has<ByHand>(entity) && document.GroupOf(entity) is { } whole)
        {
            yield return whole;
        }
    }
}
