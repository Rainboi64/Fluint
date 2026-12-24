//
// PartChoice.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;
using Fluint.Layer.Machines;

namespace Fluint.Machines.Editor;

/// <summary>Which part of a machine somebody means who points at an object: the block itself or one of the groups around it.</summary>
internal static class PartChoice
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
            return around[known];
        }

        var shared = other is { } second ? Around(document, second) : [];
        var machines = moving.Select(id => document.Registry.TryGetEntity(id, out var part) ? (Entity?)part : null).OfType<Entity>()
            .SelectMany(part => Around(document, part)).ToHashSet();
        var best = around[0];
        foreach (var item in around.Skip(1).TakeWhile(item => !shared.Contains(item) && !machines.Contains(item)))
        {
            best = item;
        }

        return best;
    }
}
