//
// ChangeSet.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Fluint.Layer.Ecs;
using Fluint.Layer.Levels;

namespace Fluint.Levels.Editor;

/// <summary>
///     Calculations on lists of recorded changes. This is all there is to undo: no operation knows how to undo
///     itself, because the record of what it changed is enough. (<i>Command pattern</i> without the commands; also
///     called a <i>change log</i> or <i>delta</i>.)
/// </summary>
internal static class ChangeSet
{
    /// <summary>
    ///     Reduces changes to their net effect: at most one per component, from the first old value to the last new
    ///     one. Something that was created and deleted again disappears.
    /// </summary>
    public static ImmutableArray<Change> Net(IEnumerable<Change> changes)
    {
        var result = ImmutableArray.CreateBuilder<Change>();
        foreach (var entity in GroupByEntity(changes))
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

    /// <summary>
    ///     Takes changes back, except where somebody else has changed the same value since. The registry records
    ///     what this does like any other edit, which is how redo gets its list.
    /// </summary>
    /// <returns>A sentence for everything that was left as it is.</returns>
    public static List<string> Revert(LevelDocument document, IEnumerable<Change> changes)
    {
        var registry = document.Registry;
        var kept = new List<string>();
        var entities = GroupByEntity(changes);
        entities.Reverse();
        foreach (var step in entities)
        {
            var exists = registry.TryGetEntity(step.Id, out var entity);
            switch (step.Before, step.After)
            {
                case (false, true) when exists:
                    // Undoing a creation. Only if the object is still exactly what was created.
                    if (IsAsLeft(registry, entity, step))
                    {
                        registry.Destroy(entity);
                    }
                    else
                    {
                        kept.Add($"{document.NameOf(entity)} was not removed, because it has been changed since.");
                    }

                    break;

                case (true, false) when !exists:
                    registry.Create(step.Id);
                    foreach (var (type, (old, _)) in step.Components)
                    {
                        if (old != null)
                        {
                            registry.Apply(Change.ComponentAdded(step.Id, type, old));
                        }
                    }

                    break;

                case (true, true) when exists:
                    foreach (var (type, (old, left)) in step.Components)
                    {
                        if (Equals(old, left))
                        {
                            continue;
                        }

                        var current = Current(registry, entity, type);
                        if (!Equals(current, left))
                        {
                            kept.Add($"{document.NameOf(entity)} keeps its {type}, because it has been changed since.");
                            continue;
                        }

                        registry.Apply(old == null
                            ? Change.ComponentRemoved(step.Id, type, left!)
                            : Change.ComponentAdded(step.Id, type, old));
                    }

                    break;

                case (true, true):
                    kept.Add($"An object ({step.Id}) was not changed back, because it has been deleted since.");
                    break;
            }
        }

        return kept;
    }

    private static bool IsAsLeft(Registry registry, Entity entity, EntityChanges step)
    {
        var current = registry.GetComponents(entity);
        return current.Count == step.Components.Count(pair => pair.Value.New != null)
               && current.All(component => step.Components.TryGetValue(component.TypeName, out var values)
                                           && Equals(component.Value, values.New));
    }

    private static object? Current(Registry registry, Entity entity, string type)
    {
        foreach (var component in registry.GetComponents(entity))
        {
            if (component.TypeName == type)
            {
                return component.Value;
            }
        }

        return null;
    }

    private static List<EntityChanges> GroupByEntity(IEnumerable<Change> changes)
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

    private sealed class EntityChanges(StableId id, bool before)
    {
        public StableId Id
        {
            get;
        } = id;

        public bool Before
        {
            get;
        } = before;

        public bool After
        {
            get;
            set;
        } = true;

        // Sorted, so that the same edit always gives the same list.
        public SortedDictionary<string, (object? Old, object? New)> Components
        {
            get;
        } = new(System.StringComparer.Ordinal);
    }
}
