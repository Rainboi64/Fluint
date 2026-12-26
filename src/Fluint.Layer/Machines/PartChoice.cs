//
// PartChoice.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;

namespace Fluint.Layer.Machines;

/// <summary>Which part of a machine somebody means who points at an object: the block itself or one of the groups around it.</summary>
public static class PartChoice
{
    /// <summary>The object and every group around it, the smallest first.</summary>
    public static List<Entity> Around(LevelDocument document, Entity entity)
    {
        var found = new List<Entity>();
        for (Entity? current = entity; current is { } item && !found.Contains(item); current = document.GroupOf(item))
        {
            found.Add(item);
        }

        return found;
    }

    /// <summary>
    ///     What moves already moves on as it is. Otherwise it is the largest group that the other object is not in too, and that has no moving
    ///     part inside of it: that is the whole machine and not a part.
    /// </summary>
    public static Entity Of(LevelDocument document, Entity entity, Entity? other)
    {
        var around = Around(document, entity);
        var (known, wide) = Look(document, around, other);
        return known ?? around[wide];
    }

    /// <summary>The groups that can be meant, the smallest first, and only what moves already when there is such a thing.</summary>
    public static IReadOnlyList<Entity> Possible(LevelDocument document, Entity entity, Entity? other)
    {
        var around = Around(document, entity);
        var (known, wide) = Look(document, around, other);
        return known is { } moves ? [moves] : around[..(wide + 1)];
    }

    /// <summary>The joint that moves an object: its own or that of the nearest group around it. Null for what stands still.</summary>
    public static Entity? MovedBy(LevelDocument document, StableId id)
    {
        if (!document.Registry.TryGetEntity(id, out var entity))
        {
            return null;
        }

        foreach (var part in Around(document, entity).Select(document.IdOf))
        {
            foreach (var row in document.Registry.View<Joint>())
            {
                if (row.Item1.Part == part && row.Item1.Carries)
                {
                    return row.Entity;
                }
            }
        }

        return null;
    }

    // What moves already, and otherwise how far one can go outwards.
    private static (Entity? Known, int Wide) Look(LevelDocument document, List<Entity> around, Entity? other)
    {
        var moving = new HashSet<StableId>();
        foreach (var row in document.Registry.View<Joint>())
        {
            if (row.Item1.Carries)
            {
                moving.Add(row.Item1.Part);
            }
        }

        if (around.FindIndex(item => moving.Contains(document.IdOf(item))) is >= 0 and var known)
        {
            return (around[known], known);
        }

        var shared = other is { } second ? Around(document, second) : [];
        var machines = moving.Select(id => document.Registry.TryGetEntity(id, out var part) ? (Entity?)part : null).OfType<Entity>()
            .SelectMany(part => Around(document, part)).ToHashSet();
        return (null, around.Skip(1).TakeWhile(item => !shared.Contains(item) && !machines.Contains(item)).Count());
    }
}
