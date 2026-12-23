//
// Entity.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;

namespace Fluint.Layer.Ecs;

/// <summary>
///     A handle to an entity inside one <see cref="Registry" />: a slot index plus a version (a "generational index").
/// </summary>
/// <remarks>
///     <para>
///         An entity owns no data. It is only a key that component pools use. When an entity is destroyed its slot
///         index is recycled for the next entity, but the version stored with the slot is increased. A handle that
///         still carries the old version no longer matches the slot, so <see cref="Registry.IsAlive" /> returns false
///         for it instead of silently pointing at the new occupant.
///     </para>
///     <para>
///         A handle is only meaningful for the registry that created it and only inside this process. Never write it
///         to a file or send it over a network; use the entity's <see cref="StableId" /> for that.
///     </para>
/// </remarks>
public readonly struct Entity : IEquatable<Entity>
{
    // Low 32 bits: slot index. High 32 bits: version. One 64-bit compare tests both.
    private readonly ulong _value;

    internal Entity(int index, uint version)
    {
        _value = ((ulong)version << 32) | (uint)index;
    }

    /// <summary>
    ///     The handle that refers to no entity. It equals <c>default(Entity)</c>: live versions start at 1, so a
    ///     zero-initialised field can never be mistaken for a real entity.
    /// </summary>
    public static Entity Null => default;

    /// <summary>The slot this handle points at. Slots are reused after an entity is destroyed.</summary>
    public int Index => (int)(uint)_value;

    /// <summary>How many times the slot had been handed out when this handle was made. Zero only for <see cref="Null" />.</summary>
    public uint Version => (uint)(_value >> 32);

    public bool IsNull => Version == 0;

    public bool Equals(Entity other)
    {
        return _value == other._value;
    }

    public override bool Equals(object? obj)
    {
        return obj is Entity other && Equals(other);
    }

    public override int GetHashCode()
    {
        return _value.GetHashCode();
    }

    public static bool operator ==(Entity left, Entity right)
    {
        return left._value == right._value;
    }

    public static bool operator !=(Entity left, Entity right)
    {
        return left._value != right._value;
    }

    public override string ToString()
    {
        return IsNull ? "Entity(null)" : $"Entity({Index}v{Version})";
    }
}
