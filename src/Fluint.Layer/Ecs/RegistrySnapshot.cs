//
// RegistrySnapshot.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;

namespace Fluint.Layer.Ecs;

/// <summary>One named component of one entity, as a snapshot or a saved row describes it.</summary>
public readonly record struct ComponentRecord(StableId EntityId, string TypeName, object Value);

/// <summary>
///     A copy of the shared part of a registry at one moment: every entity that has a stable id and every named
///     component on those entities.
/// </summary>
/// <remarks>
///     <para>
///         A snapshot holds no runtime handles and no references into the registry, so it can be handed to another
///         thread (a background save, an export) while the main thread keeps editing.
///     </para>
///     <para>
///         <see cref="Entities" /> is sorted by stable id and <see cref="Components" /> by stable id and then by
///         type name. Two registries with the same content therefore produce equal snapshots, whatever order their
///         contents were created in.
///     </para>
/// </remarks>
public sealed class RegistrySnapshot
{
    public RegistrySnapshot(IReadOnlyList<StableId> entities, IReadOnlyList<ComponentRecord> components)
    {
        Entities = entities;
        Components = components;
    }

    /// <summary>Puts what was collected into the order that a snapshot has: by entity, then by the name of the type. It can be done on any thread.</summary>
    internal static RegistrySnapshot Sorted(StableId[] entities, List<ComponentRecord> components)
    {
        Array.Sort(entities);
        components.Sort(static (left, right) =>
        {
            var byEntity = left.EntityId.CompareTo(right.EntityId);
            return byEntity != 0 ? byEntity : string.CompareOrdinal(left.TypeName, right.TypeName);
        });
        return new RegistrySnapshot(entities, components);
    }

    /// <summary>Every entity, including those without components.</summary>
    public IReadOnlyList<StableId> Entities
    {
        get;
    }

    public IReadOnlyList<ComponentRecord> Components
    {
        get;
    }
}
