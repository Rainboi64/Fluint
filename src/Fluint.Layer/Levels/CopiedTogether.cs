//
// CopiedTogether.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using Fluint.Layer.Ecs;

namespace Fluint.Layer.Levels;

/// <summary>
///     What an object was copied from, and what was copied along with it. A script that came along with a cart then means the wheels of its own
///     cart, though it is the same file as before.
/// </summary>
/// <param name="Origin">The first one of all. A copy of a copy has the same.</param>
/// <param name="Batch">The same for everything that was copied in one go.</param>
[Component("fluint.copied")]
public readonly record struct CopiedTogether(StableId Origin, StableId Batch);

/// <summary>Finds what belongs to a copy, for one document as it is now.</summary>
public sealed class CopiedThings(LevelDocument document)
{
    private readonly Dictionary<CopiedTogether, Entity> _all = Known(document);

    /// <summary>What somebody means that says "this object": the one that was copied along with them, or the one with this id.</summary>
    /// <param name="who">Who says it. What is around it counts as well, so that a thing added to a copied group belongs to the copy.</param>
    /// <param name="id">What was pointed at.</param>
    /// <returns>Null when there is neither.</returns>
    public Entity? Meant(Entity who, StableId id)
    {
        Entity? itself = document.Registry.TryGetEntity(id, out var entity) ? entity : null;
        if (_all.Count == 0)
        {
            return itself;
        }

        var origin = itself is { } there && document.Registry.TryGet<CopiedTogether>(there, out var from) ? from.Origin : id;
        Entity? around = who;
        for (var i = 0; around is { } holder && i < 100; i++)
        {
            if (document.Registry.TryGet<CopiedTogether>(holder, out var own) && _all.TryGetValue(own with { Origin = origin }, out var found))
            {
                return found;
            }

            around = document.GroupOf(holder);
        }

        return itself;
    }

    private static Dictionary<CopiedTogether, Entity> Known(LevelDocument document)
    {
        var all = new Dictionary<CopiedTogether, Entity>();
        foreach (var entity in document.Objects())
        {
            if (document.Registry.TryGet<CopiedTogether>(entity, out var copied))
            {
                all.TryAdd(copied, entity);
            }
        }

        return all;
    }
}
