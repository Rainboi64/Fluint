//
// Pool.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;

namespace Fluint.Layer.Ecs;

/// <summary>
///     The sparse set behind every component pool: which entities have this component, without the values.
/// </summary>
/// <remarks>
///     <para>
///         Two arrays work together. <c>dense</c> is a packed list of the entities that have the component, with no
///         gaps. <c>sparse</c> is indexed by an entity's slot index and stores where that entity sits in
///         <c>dense</c>. An entity is in the set when <c>dense[sparse[entity.Index]] == entity</c>.
///     </para>
///     <para>
///         Adding appends to <c>dense</c>. Removing moves the last entry into the hole ("swap-remove"), so
///         <c>dense</c> stays packed. Add, remove and lookup are all constant time, and iterating touches only the
///         entities that really have the component. The price is that removal changes the order.
///     </para>
///     <para>
///         <see cref="Pool{T}" /> adds a third array holding the values, parallel to <c>dense</c>. This base class
///         exists so that views and <see cref="Registry.Destroy" /> can work with pools of any component type.
///     </para>
/// </remarks>
public abstract class Pool
{
    private IterationScope[] _locks = [];
    private int _lockCount;
    private int[] _sparse = [];

    private protected int _count;
    private protected Entity[] _dense = [];
    private protected readonly Registry _registry;

    private protected Pool(Registry registry, ComponentTypeInfo info)
    {
        _registry = registry;
        ComponentType = info.Type;
        Name = info.Name;
        info.Used = true;
    }

    /// <summary>The component struct this pool stores.</summary>
    public Type ComponentType
    {
        get;
    }

    /// <summary>
    ///     The component's stable name, or null when it is runtime-only and therefore never appears in change
    ///     records or snapshots.
    /// </summary>
    public string? Name
    {
        get;
    }

    /// <summary>How many entities have this component.</summary>
    public int Count => _count;

    /// <summary>
    ///     The entities that have this component, packed. The span is only valid until the next add or remove on
    ///     this pool.
    /// </summary>
    public ReadOnlySpan<Entity> Entities => new(_dense, 0, _count);

    /// <summary>True while a view that reads this pool is being iterated.</summary>
    public bool IsLocked => _lockCount != 0;

    /// <summary>Whether <paramref name="entity" /> has this component. False for a stale or null handle.</summary>
    public bool Contains(Entity entity)
    {
        return IndexOf(entity) >= 0;
    }

    /// <summary>Removes the component from one entity. Returns false when the entity did not have it.</summary>
    public abstract bool Remove(Entity entity);

    /// <summary>Removes the component from every entity, raising the removed signal for each one.</summary>
    public void Clear()
    {
        ThrowIfLocked("clear");
        while (_count > 0)
        {
            Remove(_dense[_count - 1]);
        }
    }

    /// <summary>The position of <paramref name="entity" /> in the dense arrays, or -1.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal int IndexOf(Entity entity)
    {
        var sparse = _sparse;
        var index = entity.Index;
        if ((uint)index < (uint)sparse.Length)
        {
            var position = sparse[index];
            var dense = _dense;

            // sparse is never cleaned up, so the position may be out of date. The dense entry is the proof:
            // unused dense slots hold Entity.Null, and comparing the whole handle (index and version) also
            // rejects a stale handle whose slot index has since been reused.
            if ((uint)position < (uint)dense.Length && dense[position] == entity)
            {
                return position;
            }
        }

        return -1;
    }

    internal Entity EntityAt(int position)
    {
        return _dense[position];
    }

    internal abstract object GetBoxed(int position);

    internal abstract void SetBoxed(Entity entity, object value);

    /// <summary>
    ///     Fills a new, empty pool without raising signals or change records: the components did not change, only
    ///     the struct that stores them was replaced.
    /// </summary>
    internal abstract void Fill(ReadOnlySpan<Entity> entities, IReadOnlyList<object> values);

    /// <summary>Removes signal handlers that belong to a module that is going away. Returns how many.</summary>
    internal abstract int RemoveHandlers(AssemblyLoadContext retired);

    private protected int Append(Entity entity)
    {
        var index = entity.Index;
        if (index >= _sparse.Length)
        {
            Array.Resize(ref _sparse, Math.Max(index + 1, Math.Max(16, _sparse.Length * 2)));
        }

        if (_count == _dense.Length)
        {
            Array.Resize(ref _dense, Math.Max(16, _dense.Length * 2));
        }

        _dense[_count] = entity;
        _sparse[index] = _count;
        return _count++;
    }

    /// <summary>
    ///     Fills the hole at <paramref name="position" /> with the last entry. The caller moves the value the same
    ///     way.
    /// </summary>
    private protected void SwapRemoveAt(int position)
    {
        var last = --_count;
        var moved = _dense[last];
        _dense[position] = moved;
        _sparse[moved.Index] = position;
        _dense[last] = default;
    }

    internal void Lock(IterationScope scope)
    {
        if (_lockCount == _locks.Length)
        {
            Array.Resize(ref _locks, Math.Max(4, _locks.Length * 2));
        }

        _locks[_lockCount++] = scope;
    }

    internal void Unlock(IterationScope scope)
    {
        // Loops normally end in the reverse order they started, so the match is the last entry.
        for (var i = _lockCount - 1; i >= 0; i--)
        {
            if (!ReferenceEquals(_locks[i], scope))
            {
                continue;
            }

            _lockCount--;
            Array.Copy(_locks, i + 1, _locks, i, _lockCount - i);
            _locks[_lockCount] = null!;
            return;
        }
    }

    private protected void ThrowIfLocked(string action)
    {
        if (_lockCount != 0)
        {
            throw new InvalidOperationException(
                $"Cannot {action} {ComponentType.Name} while a view that includes it is being iterated. " +
                "Collect the entities in a list and make the change after the loop.");
        }
    }

    /// <summary>
    ///     During iteration only the entity the loop is standing on may lose a component of a pool the view
    ///     reads. Removing any other entity would move an already visited entry into an unvisited position.
    /// </summary>
    internal void ThrowIfRemoveLocked(Entity entity)
    {
        for (var i = 0; i < _lockCount; i++)
        {
            if (_locks[i].Current != entity)
            {
                throw new InvalidOperationException(
                    $"Cannot remove {ComponentType.Name} from {entity} while a view that includes it is being " +
                    $"iterated and stands on {_locks[i].Current}. Only the current entity may be changed this way; " +
                    "collect the others in a list and remove after the loop.");
            }
        }
    }
}

/// <summary>
///     Shared between one running view enumerator and the pools it locks, so that a pool can ask which entity
///     that loop is standing on.
/// </summary>
internal sealed class IterationScope
{
    public Entity Current;
}
