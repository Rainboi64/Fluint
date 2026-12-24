//
// EntityChanges.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace Fluint.Layer.Ecs;

/// <summary>
///     What a list of changes did to one entity: whether it was there before and after, and the first and last value of
///     every component. Undo and sharing both need this, and have to agree on it.
/// </summary>
public sealed class EntityChanges
{
    private EntityChanges(StableId id, bool before)
    {
        Id = id;
        Before = before;
    }

    public StableId Id
    {
        get;
    }

    /// <summary>Whether it existed before the first change.</summary>
    public bool Before
    {
        get;
    }

    /// <summary>Whether it exists after the last one.</summary>
    public bool After
    {
        get;
        private set;
    } = true;

    /// <summary>By type name; null means that the component was not there. Sorted, so that the same edit always gives the same list.</summary>
    public SortedDictionary<string, (object? Old, object? New)> Components
    {
        get;
    } = new(StringComparer.Ordinal);

    /// <summary>One entry per entity, in the order the entities were first changed.</summary>
    public static List<EntityChanges> Group(IEnumerable<Change> changes)
    {
        var order = new List<EntityChanges>();
        var byId = new Dictionary<StableId, EntityChanges>();
        foreach (var change in changes)
        {
            if (!byId.TryGetValue(change.EntityId, out var entity))
            {
                // It existed before unless the first thing that happened to it is that it was created.
                entity = new EntityChanges(change.EntityId, change.Kind != ChangeKind.EntityCreated);
                byId.Add(change.EntityId, entity);
                order.Add(entity);
            }

            switch (change.Kind)
            {
                case ChangeKind.EntityCreated:
                    entity.After = true;
                    break;
                case ChangeKind.EntityDestroyed:
                    entity.After = false;
                    break;
                default:
                    var old = entity.Components.TryGetValue(change.TypeName!, out var known) ? known.Old : change.OldValue;
                    entity.Components[change.TypeName!] = (old, change.NewValue);
                    break;
            }
        }

        return order;
    }

    /// <summary>
    ///     Reduces changes to their net effect: at most one per component, from the first old value to the last new
    ///     one. Something that was created and deleted again disappears.
    /// </summary>
    public static ImmutableArray<Change> Net(IEnumerable<Change> changes)
    {
        var result = ImmutableArray.CreateBuilder<Change>();
        foreach (var entity in Group(changes))
        {
            switch (entity.Before, entity.After)
            {
                case (false, true):
                    result.Add(Change.EntityCreated(entity.Id));
                    result.AddRange(entity.Components.Where(pair => pair.Value.New != null)
                        .Select(pair => Change.ComponentAdded(entity.Id, pair.Key, pair.Value.New!)));
                    break;
                case (true, false):
                    result.AddRange(entity.Components.Where(pair => pair.Value.Old != null)
                        .Select(pair => Change.ComponentRemoved(entity.Id, pair.Key, pair.Value.Old!)));
                    result.Add(Change.EntityDestroyed(entity.Id));
                    break;
                case (true, true):
                    foreach (var (type, (old, current)) in entity.Components)
                    {
                        if (Equals(old, current))
                        {
                            continue;
                        }

                        result.Add(old == null ? Change.ComponentAdded(entity.Id, type, current!)
                            : current == null ? Change.ComponentRemoved(entity.Id, type, old)
                            : Change.ComponentChanged(entity.Id, type, old, current));
                    }

                    break;
            }
        }

        return result.ToImmutable();
    }
}
