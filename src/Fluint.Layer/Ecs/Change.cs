//
// Change.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;

namespace Fluint.Layer.Ecs;

public enum ChangeKind : byte
{
    EntityCreated,
    EntityDestroyed,
    ComponentAdded,
    ComponentChanged,
    ComponentRemoved
}

/// <summary>The outcome of <see cref="Registry.TryApply" />.</summary>
public enum ApplyResult : byte
{
    Applied,

    /// <summary>The change refers to an entity this registry does not have (for example it was deleted here first).</summary>
    EntityNotFound,

    /// <summary>The change creates an entity whose stable id is already taken.</summary>
    EntityAlreadyExists,

    /// <summary>The change names a component type the catalogue has not seen (the module that defines it is not loaded).</summary>
    UnknownComponentType
}

/// <summary>
///     One change to the shared part of a registry, described without runtime handles or CLR types, so that it
///     can be kept, written down or sent away.
/// </summary>
/// <remarks>
///     <para>
///         It names the entity by <see cref="StableId" /> and the component by its stable name, and carries the
///         value before and after. That is enough for three consumers of the same stream: undo (apply
///         <see cref="Invert" />), incremental save (write the row named by entity id and type name) and
///         replication (send it; the receiver calls <see cref="Registry.Apply" />).
///     </para>
///     <para>
///         Values are boxed copies of the component structs. Boxing happens only when somebody listens to
///         <see cref="Registry.ChangeEmitted" />, and only for named components on entities with a stable id.
///     </para>
/// </remarks>
public readonly record struct Change
{
    private Change(ChangeKind kind, StableId entityId, string? typeName, object? oldValue, object? newValue)
    {
        if (entityId.IsNone)
        {
            throw new ArgumentException("A change must name its entity by a stable id.", nameof(entityId));
        }

        Kind = kind;
        EntityId = entityId;
        TypeName = typeName;
        OldValue = oldValue;
        NewValue = newValue;
    }

    public ChangeKind Kind
    {
        get;
    }

    public StableId EntityId
    {
        get;
    }

    /// <summary>The component's stable name. Null for the two entity kinds.</summary>
    public string? TypeName
    {
        get;
    }

    /// <summary>The value before the change: set for <see cref="ChangeKind.ComponentChanged" /> and <see cref="ChangeKind.ComponentRemoved" />.</summary>
    public object? OldValue
    {
        get;
    }

    /// <summary>The value after the change: set for <see cref="ChangeKind.ComponentAdded" /> and <see cref="ChangeKind.ComponentChanged" />.</summary>
    public object? NewValue
    {
        get;
    }

    public static Change EntityCreated(StableId entityId)
    {
        return new Change(ChangeKind.EntityCreated, entityId, null, null, null);
    }

    public static Change EntityDestroyed(StableId entityId)
    {
        return new Change(ChangeKind.EntityDestroyed, entityId, null, null, null);
    }

    public static Change ComponentAdded(StableId entityId, string typeName, object value)
    {
        return new Change(ChangeKind.ComponentAdded, entityId, Required(typeName), null, Required(value));
    }

    public static Change ComponentChanged(StableId entityId, string typeName, object oldValue, object newValue)
    {
        return new Change(ChangeKind.ComponentChanged, entityId, Required(typeName), Required(oldValue),
            Required(newValue));
    }

    public static Change ComponentRemoved(StableId entityId, string typeName, object oldValue)
    {
        return new Change(ChangeKind.ComponentRemoved, entityId, Required(typeName), Required(oldValue), null);
    }

    /// <summary>
    ///     The change that undoes this one. To undo a list of changes, apply the inverse of each one in reverse
    ///     order.
    /// </summary>
    public Change Invert()
    {
        return Kind switch
        {
            ChangeKind.EntityCreated => EntityDestroyed(EntityId),
            ChangeKind.EntityDestroyed => EntityCreated(EntityId),
            ChangeKind.ComponentAdded => ComponentRemoved(EntityId, TypeName!, NewValue!),
            ChangeKind.ComponentChanged => ComponentChanged(EntityId, TypeName!, NewValue!, OldValue!),
            ChangeKind.ComponentRemoved => ComponentAdded(EntityId, TypeName!, OldValue!),
            _ => throw new InvalidOperationException($"Unknown change kind {Kind}.")
        };
    }

    public override string ToString()
    {
        return Kind switch
        {
            ChangeKind.EntityCreated or ChangeKind.EntityDestroyed => $"{Kind} {EntityId}",
            ChangeKind.ComponentAdded => $"{Kind} {EntityId} {TypeName} = {NewValue}",
            ChangeKind.ComponentChanged => $"{Kind} {EntityId} {TypeName}: {OldValue} -> {NewValue}",
            _ => $"{Kind} {EntityId} {TypeName} (was {OldValue})"
        };
    }

    /// <summary>The same change with its values replaced by <paramref name="convert" />.</summary>
    internal Change With(Func<object, object> convert)
    {
        return new Change(Kind, EntityId, TypeName, OldValue is null ? null : convert(OldValue),
            NewValue is null ? null : convert(NewValue));
    }

    private static T Required<T>(T value) where T : class
    {
        ArgumentNullException.ThrowIfNull(value);
        return value;
    }
}
