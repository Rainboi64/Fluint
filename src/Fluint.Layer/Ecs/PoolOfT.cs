//
// PoolOfT.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Fluint.Layer.DependencyInjection;

namespace Fluint.Layer.Ecs;

/// <summary>
///     All components of one type in a registry: a sparse set of entities plus a packed array of values.
/// </summary>
/// <remarks>
///     <para>
///         Values are structs stored side by side in one array, so a loop over a pool reads memory in order and no
///         value is ever boxed. <see cref="Get" /> returns a <c>ref</c> into that array: writing through it changes
///         the stored value directly, with no copy in or out.
///     </para>
///     <para>
///         <b>A write through a <c>ref</c> is invisible.</b> It is a plain memory write, so no signal is raised and
///         no change record is produced. A change that undo, saving or other peers must see has to go through
///         <see cref="Set" />, <see cref="Patch" /> or <see cref="MarkChanged" />.
///     </para>
///     <para>
///         A <c>ref</c> (and the <see cref="Components" /> span) is only valid until the next add or remove on this
///         pool: adding may move the whole array, removing moves the last value into the hole.
///     </para>
///     <para>
///         Components may contain managed references such as a <c>string</c>. A named component must still behave
///         like a value: old and new values are captured by copying the struct, which copies references, not the
///         objects behind them. So a named component may only reference immutable objects, and must refer to other
///         entities by <see cref="StableId" />, never by <see cref="Entity" />. A runtime-only component may
///         reference anything (a mesh object, a GPU buffer).
///     </para>
/// </remarks>
public sealed class Pool<T> : Pool where T : struct
{
    // Slots that held references must be cleared on removal, or the garbage collector would keep the objects alive.
    private static readonly bool ContainsReferences = RuntimeHelpers.IsReferenceOrContainsReferences<T>();

    private T[] _components = [];

    internal Pool(Registry registry, ComponentTypeInfo info) : base(registry, info)
    {
    }

    /// <summary>
    ///     The values, packed, in the same order as <see cref="Pool.Entities" />. This is the fastest way to visit
    ///     one component type. Writes through the span are invisible, like writes through <see cref="Get" />.
    /// </summary>
    public Span<T> Components => new(_components, 0, _count);

    /// <summary>Raised after a component was added. The entity already has it.</summary>
    public event ComponentAddedHandler<T>? Added;

    /// <summary>Raised after <see cref="Set" />, <see cref="Patch" /> or <see cref="MarkChanged" /> replaced a value.</summary>
    public event ComponentChangedHandler<T>? Changed;

    /// <summary>Raised after a component was removed. The entity no longer has it.</summary>
    public event ComponentRemovedHandler<T>? Removed;

    /// <summary>Gives the entity this component. Throws when it already has one; use <see cref="Set" /> to replace.</summary>
    public void Add(Entity entity, in T value = default)
    {
        if (IndexOf(entity) >= 0)
        {
            throw new InvalidOperationException($"{entity} already has a {typeof(T).Name}. Use Set to replace it.");
        }

        Insert(entity, value);
    }

    /// <summary>
    ///     Adds the component, or replaces its value when the entity already has one, and raises the added or
    ///     changed signal. This is the visible way to change a value.
    /// </summary>
    public void Set(Entity entity, in T value)
    {
        var position = IndexOf(entity);
        if (position < 0)
        {
            Insert(entity, value);
            return;
        }

        var newValue = value;
        var oldValue = _components[position];
        _components[position] = newValue;
        RaiseChanged(entity, oldValue, newValue);
    }

    /// <summary>
    ///     Runs <paramref name="edit" /> on the component and raises the changed signal with the value before and
    ///     after. Use it to change part of a component visibly.
    /// </summary>
    public void Patch(Entity entity, RefAction<T> edit)
    {
        ArgumentNullException.ThrowIfNull(edit);
        var position = IndexOf(entity);
        if (position < 0)
        {
            ThrowMissing(entity);
        }

        // Edit a copy and store it afterwards, so the callback cannot be left holding a ref into a moved array.
        var oldValue = _components[position];
        var newValue = oldValue;
        edit(ref newValue);

        position = IndexOf(entity);
        if (position < 0)
        {
            ThrowMissing(entity);
        }

        _components[position] = newValue;
        RaiseChanged(entity, oldValue, newValue);
    }

    /// <summary>
    ///     Announces a change that was already made through a <c>ref</c>: the stored value is the new value and
    ///     <paramref name="previous" /> is what it was before.
    /// </summary>
    /// <remarks>
    ///     This is for edits that take many frames, such as dragging a gizmo: write through the <c>ref</c> while
    ///     the mouse moves, then call this once on release so that the whole drag becomes one change.
    /// </remarks>
    public void MarkChanged(Entity entity, in T previous)
    {
        var position = IndexOf(entity);
        if (position < 0)
        {
            ThrowMissing(entity);
        }

        RaiseChanged(entity, previous, _components[position]);
    }

    /// <summary>
    ///     A reference to the entity's component, for reading and for fast in-place writes that nobody needs to
    ///     observe. Throws when the entity does not have the component (which includes stale handles).
    /// </summary>
    public ref T Get(Entity entity)
    {
        var position = IndexOf(entity);
        if (position < 0)
        {
            ThrowMissing(entity);
        }

        return ref _components[position];
    }

    /// <summary>Copies the entity's component into <paramref name="value" />, or returns false when it has none.</summary>
    public bool TryGet(Entity entity, out T value)
    {
        var position = IndexOf(entity);
        if (position < 0)
        {
            value = default;
            return false;
        }

        value = _components[position];
        return true;
    }

    public override bool Remove(Entity entity)
    {
        var position = IndexOf(entity);
        if (position < 0)
        {
            return false;
        }

        ThrowIfRemoveLocked(entity);

        var oldValue = _components[position];
        var last = _count - 1;
        _components[position] = _components[last];
        if (ContainsReferences)
        {
            _components[last] = default;
        }

        SwapRemoveAt(position);

        if (Name != null && _registry.ShouldEmit(entity, out var id))
        {
            _registry.Emit(Change.ComponentRemoved(id, Name, oldValue));
        }

        Removed?.Invoke(entity, in oldValue);
        return true;
    }

    internal ref T At(int position)
    {
        return ref _components[position];
    }

    internal override object GetBoxed(int position)
    {
        return _components[position];
    }

    internal override void SetBoxed(Entity entity, object value)
    {
        if (value is not T typed)
        {
            throw new ArgumentException(
                $"Component '{Name ?? typeof(T).Name}' expects a {typeof(T)} but the value is " +
                (value == null ? "null." : $"a {value.GetType()}."), nameof(value));
        }

        Set(entity, typed);
    }

    internal override void Fill(ReadOnlySpan<Entity> entities, IReadOnlyList<object> values)
    {
        for (var i = 0; i < entities.Length; i++)
        {
            Append(entities[i]);
        }

        _components = new T[_dense.Length];
        for (var i = 0; i < values.Count; i++)
        {
            _components[i] = (T)values[i];
        }
    }

    internal override int RemoveHandlers(AssemblyLoadContext retired)
    {
        var removed = 0;
        Added = Retired.Without(Added, retired, ref removed);
        Changed = Retired.Without(Changed, retired, ref removed);
        Removed = Retired.Without(Removed, retired, ref removed);
        return removed;
    }

    private void Insert(Entity entity, in T value)
    {
        if (!_registry.CanAttach(entity))
        {
            throw new InvalidOperationException(
                $"Cannot add {typeof(T).Name} to {entity}: it is not alive in this registry " +
                "(a stale handle, a handle from another registry, or an entity that is being destroyed).");
        }

        ThrowIfLocked("add");

        // Copy first: `value` may be a ref into this pool's own array, which Append can replace.
        var newValue = value;
        var position = Append(entity);
        if (position >= _components.Length)
        {
            Array.Resize(ref _components, _dense.Length);
        }

        _components[position] = newValue;

        if (Name != null && _registry.ShouldEmit(entity, out var id))
        {
            _registry.Emit(Change.ComponentAdded(id, Name, newValue));
        }

        Added?.Invoke(entity, in newValue);
    }

    private void RaiseChanged(Entity entity, in T oldValue, in T newValue)
    {
        if (Name != null && _registry.ShouldEmit(entity, out var id))
        {
            _registry.Emit(Change.ComponentChanged(id, Name, oldValue, newValue));
        }

        Changed?.Invoke(entity, in oldValue, in newValue);
    }

    private static void ThrowMissing(Entity entity)
    {
        throw new InvalidOperationException($"{entity} has no {typeof(T).Name}.");
    }
}
