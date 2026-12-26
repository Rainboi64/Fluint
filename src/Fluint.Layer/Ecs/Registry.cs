//
// Registry.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Runtime.Loader;
using System.Security.Cryptography;
using Fluint.Layer.DependencyInjection;

namespace Fluint.Layer.Ecs;

/// <summary>
///     A world of entities and their components, stored as one sparse-set pool per component type (the design of
///     the EnTT library).
/// </summary>
/// <remarks>
///     <para>
///         Create as many registries as you need with <c>new</c>: one per open project, a preview world, a server
///         world. They share nothing except the <see cref="ComponentTypes" /> catalogue.
///     </para>
///     <para>
///         <b>Threading.</b> A registry belongs to one thread (the main thread) and has no locks. Code on another
///         thread must not read or write it; give that code a <see cref="TakeSnapshot" /> result instead.
///     </para>
///     <para>
///         <b>Two kinds of identity.</b> <see cref="Entity" /> is a fast handle that is only valid in this registry
///         and this process. <see cref="StableId" /> is the identity that files and other peers use.
///         <see cref="Create()" /> gives an entity both; <see cref="CreateLocal" /> gives it only a handle, for
///         things that must never be saved or shared (a gizmo, a preview).
///     </para>
///     <para>
///         <b>What is shared.</b> Entities with a stable id, and on them the components whose type has a stable name
///         (see <see cref="ComponentAttribute" />). Only that part appears in <see cref="ChangeEmitted" /> and in
///         snapshots. Everything else stays inside this process.
///     </para>
///     <para>
///         <b>Signals.</b> Every signal is raised after the registry has made the change, so a handler always sees
///         a consistent state. For one change the order is: the change is made, <see cref="ChangeEmitted" /> runs,
///         then the typed signal runs. A handler may change the registry; those changes are recorded after the one
///         that caused them.
///     </para>
/// </remarks>
public sealed class Registry
{
    // Every registry that is still in use, so that a module swap can move its component values. Weak references:
    // being in this list does not keep a registry alive.
    private static readonly List<WeakReference<Registry>> Registries = [];

    private readonly Dictionary<string, Pool> _poolsByName = new(StringComparer.Ordinal);
    private readonly Dictionary<StableId, Entity> _byStableId = [];

    private int _aliveCount;
    private Entity[] _dying = [];
    private int _dyingCount;

    // The entity table is itself a sparse set. _entities is packed: positions below _aliveCount hold live
    // entities; positions from _aliveCount to _slotCount hold destroyed ones that wait to be reused and already
    // carry their next version. _entityPositions maps a slot index to its position in _entities.
    private Entity[] _entities = [];
    private int[] _entityPositions = [];
    private ulong _nextSequence = 1;

    // The same pools twice: in the order this registry created them (the order Destroy and snapshots walk
    // them, so it does not depend on what other registries in the process did), and indexed by
    // ComponentTypeInfo.Id (so that finding the pool of a type is one array read).
    private readonly List<Pool> _poolOrder = [];
    private Pool?[] _pools = [];
    private IterationScope[] _scopeCache = [];
    private int _scopeCacheCount;
    private int _slotCount;

    // Indexed by slot index. StableId.None for local entities and free slots.
    private StableId[] _stableIds = [];

    /// <param name="peerId">
    ///     The peer half of every <see cref="StableId" /> this registry hands out. Leave it at 0 to draw a random
    ///     one, which is right for a real session. Pass a fixed value in tests, or when a server assigns peer ids.
    /// </param>
    public Registry(ulong peerId = 0)
    {
        Span<byte> bytes = stackalloc byte[sizeof(ulong)];
        while (peerId == 0)
        {
            RandomNumberGenerator.Fill(bytes);
            peerId = BitConverter.ToUInt64(bytes);
        }

        PeerId = peerId;

        lock (Registries)
        {
            Registries.RemoveAll(static reference => !reference.TryGetTarget(out _));
            Registries.Add(new WeakReference<Registry>(this));
        }
    }

    /// <summary>The peer half of the stable ids this registry creates.</summary>
    public ulong PeerId
    {
        get;
    }

    /// <summary>
    ///     Whether the components only repeat what is written somewhere else, and can be read again from there. When a module is
    ///     replaced, its components are then simply taken out, and the owner reads them again: see
    ///     <see cref="ComponentTypes.Version" />. Otherwise they are moved to the new version, because they are the only copy.
    /// </summary>
    public bool IsDerived
    {
        get;
        init;
    }

    /// <summary>How many entities are alive.</summary>
    public int EntityCount => _aliveCount;

    /// <summary>
    ///     Every live entity, packed. The order is an implementation detail (destroying moves the last entity into
    ///     the hole). The span is only valid until the next create or destroy.
    /// </summary>
    public ReadOnlySpan<Entity> Entities => new(_entities, 0, _aliveCount);

    /// <summary>Raised after an entity was created.</summary>
    public event EntityCreatedHandler? EntityCreated;

    /// <summary>Raised after an entity and all its components were removed.</summary>
    public event EntityDestroyedHandler? EntityDestroyed;

    /// <summary>
    ///     The type-erased stream of every change to the shared part of this registry, in the order the changes
    ///     happened. Undo, incremental save and replication all read this one stream.
    /// </summary>
    public event ChangeHandler? ChangeEmitted;

    // ---------------------------------------------------------------------------------------------------------
    // Entities
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Creates an entity and gives it a new stable id, so that it is saved and shared.</summary>
    public Entity Create()
    {
        return CreateCore(new StableId(PeerId, _nextSequence++));
    }

    /// <summary>
    ///     Creates an entity that already has a stable id: one read from a file, received from another peer, or
    ///     brought back by undo.
    /// </summary>
    public Entity Create(StableId id)
    {
        if (id.IsNone)
        {
            throw new ArgumentException("Use CreateLocal for an entity without a stable id.", nameof(id));
        }

        if (_byStableId.ContainsKey(id))
        {
            throw new InvalidOperationException($"This registry already has an entity with stable id {id}.");
        }

        // Never hand out an id of our own that was given to us from outside.
        if (id.Peer == PeerId && id.Sequence >= _nextSequence)
        {
            _nextSequence = id.Sequence + 1;
        }

        return CreateCore(id);
    }

    /// <summary>
    ///     Creates an entity without a stable id. It never appears in change records or snapshots, so it is never
    ///     saved, undone or sent to other peers.
    /// </summary>
    public Entity CreateLocal()
    {
        return CreateCore(StableId.None);
    }

    /// <summary>
    ///     Removes all components of the entity, then the entity itself, and retires the handle. Returns false
    ///     when the handle was not alive.
    /// </summary>
    /// <remarks>
    ///     Order: one removed signal per component (in the order this registry first used each component type),
    ///     then <see cref="EntityDestroyed" />. While its components are being removed the entity is still alive
    ///     for reading, but nothing can be added to it.
    /// </remarks>
    public bool Destroy(Entity entity)
    {
        if (!IsAlive(entity) || IsDying(entity))
        {
            return false;
        }

        // Check every lock before touching anything, so a refusal leaves the entity whole.
        foreach (var pool in _poolOrder)
        {
            if (pool.Contains(entity))
            {
                pool.ThrowIfRemoveLocked(entity);
            }
        }

        if (_dyingCount == _dying.Length)
        {
            Array.Resize(ref _dying, Math.Max(4, _dying.Length * 2));
        }

        _dying[_dyingCount++] = entity;
        try
        {
            // By index, not foreach: a removed-handler may use a new component type and so add a pool.
            for (var i = 0; i < _poolOrder.Count; i++)
            {
                _poolOrder[i].Remove(entity);
            }
        }
        finally
        {
            _dyingCount--;
        }

        var id = _stableIds[entity.Index];
        if (!id.IsNone)
        {
            _byStableId.Remove(id);
            _stableIds[entity.Index] = default;
        }

        Release(entity);

        if (!id.IsNone)
        {
            ChangeEmitted?.Invoke(Change.EntityDestroyed(id));
        }

        EntityDestroyed?.Invoke(entity, id);
        return true;
    }

    /// <summary>Destroys every entity.</summary>
    public void Clear()
    {
        // Walk down from the last entity. Destroying the last one just shortens the list. Destroy can refuse an
        // entity that is already being destroyed (Clear called from one of its handlers); stepping past it
        // keeps this loop from running forever.
        for (var position = _aliveCount - 1; position >= 0; position--)
        {
            if (position < _aliveCount)
            {
                Destroy(_entities[position]);
            }
        }
    }

    /// <summary>
    ///     Whether the handle refers to a live entity of this registry. False for <see cref="Entity.Null" /> and
    ///     for a stale handle: one whose entity was destroyed, even if its slot has been reused since.
    /// </summary>
    public bool IsAlive(Entity entity)
    {
        var index = entity.Index;
        if ((uint)index >= (uint)_slotCount)
        {
            return false;
        }

        var position = _entityPositions[index];
        return position < _aliveCount && _entities[position] == entity;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Stable ids
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>The entity's stable id, or <see cref="StableId.None" /> for a local entity or a dead handle.</summary>
    public StableId GetStableId(Entity entity)
    {
        return IsAlive(entity) ? _stableIds[entity.Index] : StableId.None;
    }

    /// <summary>Finds the live entity that carries a stable id.</summary>
    public bool TryGetEntity(StableId id, out Entity entity)
    {
        return _byStableId.TryGetValue(id, out entity);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Components
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>
    ///     The pool that stores every <typeparamref name="T" /> of this registry, created on first use. Keep it in
    ///     a field when a system uses it every frame; it also carries the typed signals.
    /// </summary>
    public Pool<T> Pool<T>() where T : struct
    {
        return FindPool<T>() ?? CreatePool<T>();
    }

    /// <inheritdoc cref="Pool{T}.Add" />
    public void Add<T>(Entity entity, in T value = default) where T : struct
    {
        Pool<T>().Add(entity, in value);
    }

    /// <inheritdoc cref="Pool{T}.Set" />
    public void Set<T>(Entity entity, in T value) where T : struct
    {
        Pool<T>().Set(entity, in value);
    }

    /// <inheritdoc cref="Pool{T}.Patch" />
    public void Patch<T>(Entity entity, RefAction<T> edit) where T : struct
    {
        Pool<T>().Patch(entity, edit);
    }

    /// <inheritdoc cref="Pool{T}.MarkChanged" />
    public void MarkChanged<T>(Entity entity, in T previous) where T : struct
    {
        Pool<T>().MarkChanged(entity, in previous);
    }

    /// <inheritdoc cref="Pool{T}.Get" />
    public ref T Get<T>(Entity entity) where T : struct
    {
        return ref Pool<T>().Get(entity);
    }

    /// <inheritdoc cref="Pool{T}.TryGet" />
    public bool TryGet<T>(Entity entity, out T value) where T : struct
    {
        var pool = FindPool<T>();
        if (pool == null)
        {
            value = default;
            return false;
        }

        return pool.TryGet(entity, out value);
    }

    /// <summary>Whether the entity has a <typeparamref name="T" />. False for a stale handle.</summary>
    public bool Has<T>(Entity entity) where T : struct
    {
        var pool = FindPool<T>();
        return pool != null && pool.Contains(entity);
    }

    /// <summary>Removes the entity's <typeparamref name="T" />. Returns false when it had none.</summary>
    public bool Remove<T>(Entity entity) where T : struct
    {
        var pool = FindPool<T>();
        return pool != null && pool.Remove(entity);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Views
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>The entities that have a <typeparamref name="T1" />. See <see cref="View{T1}" /> for the rules.</summary>
    public View<T1> View<T1>() where T1 : struct
    {
        return new View<T1>(this, Pool<T1>(), default);
    }

    /// <summary>The entities that have both component types.</summary>
    public View<T1, T2> View<T1, T2>() where T1 : struct where T2 : struct
    {
        return new View<T1, T2>(this, Pool<T1>(), Pool<T2>(), default);
    }

    /// <summary>The entities that have all three component types.</summary>
    public View<T1, T2, T3> View<T1, T2, T3>() where T1 : struct where T2 : struct where T3 : struct
    {
        return new View<T1, T2, T3>(this, Pool<T1>(), Pool<T2>(), Pool<T3>(), default);
    }

    /// <summary>The entities that have all four component types.</summary>
    public View<T1, T2, T3, T4> View<T1, T2, T3, T4>()
        where T1 : struct where T2 : struct where T3 : struct where T4 : struct
    {
        return new View<T1, T2, T3, T4>(this, Pool<T1>(), Pool<T2>(), Pool<T3>(), Pool<T4>(), default);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Change records and snapshots
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>
    ///     Replays one recorded change on this registry. Returns why it could not, instead of throwing, when the
    ///     change does not fit this registry's state; a replication layer decides what to do then.
    /// </summary>
    /// <remarks>
    ///     Component changes are applied as "make the value this": <see cref="ChangeKind.ComponentAdded" /> and
    ///     <see cref="ChangeKind.ComponentChanged" /> both set <see cref="Change.NewValue" />, and removing a
    ///     component that is already absent succeeds. Applying raises the same signals and change records as a
    ///     direct edit.
    /// </remarks>
    public ApplyResult TryApply(in Change change)
    {
        if (change.EntityId.IsNone)
        {
            throw new ArgumentException("The change names no entity (is it a default value?).", nameof(change));
        }

        if (change.Kind == ChangeKind.EntityCreated)
        {
            if (_byStableId.ContainsKey(change.EntityId))
            {
                return ApplyResult.EntityAlreadyExists;
            }

            Create(change.EntityId);
            return ApplyResult.Applied;
        }

        if (!_byStableId.TryGetValue(change.EntityId, out var entity))
        {
            return ApplyResult.EntityNotFound;
        }

        if (change.Kind == ChangeKind.EntityDestroyed)
        {
            Destroy(entity);
            return ApplyResult.Applied;
        }

        var pool = FindPool(change.TypeName!);
        if (pool == null)
        {
            return ApplyResult.UnknownComponentType;
        }

        switch (change.Kind)
        {
            case ChangeKind.ComponentAdded:
            case ChangeKind.ComponentChanged:
                pool.SetBoxed(entity, change.NewValue!);
                break;
            case ChangeKind.ComponentRemoved:
                pool.Remove(entity);
                break;
            default:
                throw new ArgumentException($"Unknown change kind {change.Kind}.", nameof(change));
        }

        return ApplyResult.Applied;
    }

    /// <summary>Replays one recorded change on this registry and throws when it does not fit.</summary>
    public void Apply(in Change change)
    {
        var result = TryApply(in change);
        if (result != ApplyResult.Applied)
        {
            throw new InvalidOperationException($"Could not apply '{change}': {result}.");
        }
    }

    /// <summary>
    ///     Copies the shared part of the registry: every entity with a stable id and every named component on
    ///     them. The result is independent of the registry and safe to read from another thread.
    /// </summary>
    public RegistrySnapshot TakeSnapshot()
    {
        var entities = SharedEntities();
        var components = new List<ComponentRecord>(SharedComponents());
        return RegistrySnapshot.Sorted(entities, components);
    }

    /// <summary>The stable ids of all entities that have one, in no particular order.</summary>
    internal StableId[] SharedEntities()
    {
        var entities = new StableId[_byStableId.Count];
        var count = 0;
        for (var i = 0; i < _aliveCount; i++)
        {
            var id = _stableIds[_entities[i].Index];
            if (!id.IsNone)
            {
                entities[count++] = id;
            }
        }

        return entities;
    }

    /// <summary>Every named component of those, one after the other. Whoever stops in between begins again when the registry has changed.</summary>
    internal IEnumerable<ComponentRecord> SharedComponents()
    {
        for (var i = 0; i < _poolOrder.Count; i++)
        {
            var pool = _poolOrder[i];
            for (var position = 0; pool.Name != null && position < pool.Count; position++)
            {
                var id = _stableIds[pool.EntityAt(position).Index];
                if (!id.IsNone)
                {
                    yield return new ComponentRecord(id, pool.Name, pool.GetBoxed(position));
                }
            }
        }
    }

    /// <summary>
    ///     Copies the named components of one entity, sorted by type name: the part of <see cref="TakeSnapshot" />
    ///     that concerns this entity. Empty for a local entity and for a stale handle.
    /// </summary>
    public IReadOnlyList<ComponentRecord> GetComponents(Entity entity)
    {
        var id = GetStableId(entity);
        var components = new List<ComponentRecord>();
        if (id.IsNone)
        {
            return components;
        }

        foreach (var pool in _poolOrder)
        {
            if (pool.Name != null && pool.Contains(entity))
            {
                components.Add(new ComponentRecord(id, pool.Name, pool.GetBoxed(pool.IndexOf(entity))));
            }
        }

        components.Sort(static (left, right) => string.CompareOrdinal(left.TypeName, right.TypeName));
        return components;
    }

    /// <summary>
    ///     Adds the contents of a snapshot to this registry. Nothing is added when the snapshot names an unknown
    ///     component type or an entity this registry already has.
    /// </summary>
    public void Load(RegistrySnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        // Validate everything first, so a bad snapshot does not leave half of itself behind.
        var pools = new Pool[snapshot.Components.Count];
        for (var i = 0; i < pools.Length; i++)
        {
            var record = snapshot.Components[i];
            var pool = FindPool(record.TypeName) ?? throw new InvalidOperationException(
                $"The snapshot contains component type '{record.TypeName}', which is not registered. " +
                "Is the module that defines it loaded, and was ComponentTypes.RegisterAssembly called for it?");
            if (record.Value?.GetType() != pool.ComponentType)
            {
                throw new InvalidOperationException(
                    $"The snapshot's '{record.TypeName}' for entity {record.EntityId} holds a " +
                    $"{record.Value?.GetType().ToString() ?? "null"}, not a {pool.ComponentType}.");
            }

            pools[i] = pool;
        }

        foreach (var id in snapshot.Entities)
        {
            if (_byStableId.ContainsKey(id))
            {
                throw new InvalidOperationException($"This registry already has an entity with stable id {id}.");
            }
        }

        foreach (var id in snapshot.Entities)
        {
            Create(id);
        }

        for (var i = 0; i < pools.Length; i++)
        {
            var record = snapshot.Components[i];
            if (!_byStableId.TryGetValue(record.EntityId, out var entity))
            {
                throw new InvalidOperationException(
                    $"The snapshot has a '{record.TypeName}' for entity {record.EntityId}, which it does not list.");
            }

            pools[i].SetBoxed(entity, record.Value);
        }
    }

    /// <summary>Builds a new registry from a snapshot.</summary>
    public static Registry FromSnapshot(RegistrySnapshot snapshot, ulong peerId = 0)
    {
        var registry = new Registry(peerId);
        registry.Load(snapshot);
        return registry;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Internals shared with pools and views
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>Whether a component may be added to the entity: it is alive and not in the middle of being destroyed.</summary>
    internal bool CanAttach(Entity entity)
    {
        return IsAlive(entity) && !IsDying(entity);
    }

    /// <summary>
    ///     Whether a change to this entity belongs in the change stream: somebody listens and the entity has a
    ///     stable id. Checked before boxing a value, so an unobserved registry never boxes.
    /// </summary>
    internal bool ShouldEmit(Entity entity, out StableId id)
    {
        if (ChangeEmitted == null)
        {
            id = default;
            return false;
        }

        id = _stableIds[entity.Index];
        return !id.IsNone;
    }

    internal void Emit(in Change change)
    {
        ChangeEmitted?.Invoke(in change);
    }

    internal static Registry[] All()
    {
        lock (Registries)
        {
            var alive = new List<Registry>();
            foreach (var reference in Registries)
            {
                if (reference.TryGetTarget(out var registry))
                {
                    alive.Add(registry);
                }
            }

            return alive.ToArray();
        }
    }

    internal Pool? PoolOf(ComponentTypeInfo info)
    {
        return info.Id < _pools.Length ? _pools[info.Id] : null;
    }

    /// <summary>
    ///     Puts <paramref name="next" /> in the place of <paramref name="old" />, or just takes the old one out
    ///     when it is null. Returns where in the order it was.
    /// </summary>
    internal int ReplacePool(ComponentTypeInfo oldInfo, Pool old, ComponentTypeInfo? nextInfo, Pool? next)
    {
        var position = _poolOrder.IndexOf(old);
        _pools[oldInfo.Id] = null;

        if (old.Name != null)
        {
            _poolsByName.Remove(old.Name);
        }

        if (next == null)
        {
            _poolOrder.RemoveAt(position);
            return position;
        }

        _poolOrder[position] = next;
        Place(nextInfo!, next);
        return position;
    }

    internal void InsertPool(ComponentTypeInfo info, Pool pool, int position)
    {
        _poolOrder.Insert(position, pool);
        Place(info, pool);
    }

    /// <summary>Removes signal handlers of a module that is going away. Returns how many.</summary>
    internal int RemoveHandlers(AssemblyLoadContext retired)
    {
        var removed = 0;
        EntityCreated = Retired.Without(EntityCreated, retired, ref removed);
        EntityDestroyed = Retired.Without(EntityDestroyed, retired, ref removed);
        ChangeEmitted = Retired.Without(ChangeEmitted, retired, ref removed);

        foreach (var pool in _poolOrder)
        {
            removed += pool.RemoveHandlers(retired);
        }

        return removed;
    }

    internal void MigrateRecorders(ComponentMigration migration)
    {
        foreach (var handler in ChangeEmitted?.GetInvocationList() ?? [])
        {
            (handler.Target as ChangeRecorder)?.Migrate(migration);
        }
    }

    internal IterationScope RentScope()
    {
        return _scopeCacheCount > 0 ? _scopeCache[--_scopeCacheCount] : new IterationScope();
    }

    internal void ReturnScope(IterationScope scope)
    {
        scope.Current = default;
        if (_scopeCacheCount == _scopeCache.Length)
        {
            Array.Resize(ref _scopeCache, Math.Max(4, _scopeCache.Length * 2));
        }

        _scopeCache[_scopeCacheCount++] = scope;
    }

    private Entity CreateCore(StableId id)
    {
        Entity entity;
        if (_aliveCount < _slotCount)
        {
            // Reuse the most recently destroyed slot. Its version was already increased by Release.
            entity = _entities[_aliveCount];
        }
        else
        {
            if (_slotCount == _entities.Length)
            {
                var capacity = Math.Max(16, _slotCount * 2);
                Array.Resize(ref _entities, capacity);
                Array.Resize(ref _entityPositions, capacity);
                Array.Resize(ref _stableIds, capacity);
            }

            entity = new Entity(_slotCount, 1);
            _entities[_slotCount] = entity;
            _entityPositions[_slotCount] = _slotCount;
            _slotCount++;
        }

        _aliveCount++;
        _stableIds[entity.Index] = id;

        if (!id.IsNone)
        {
            _byStableId.Add(id, entity);
            ChangeEmitted?.Invoke(Change.EntityCreated(id));
        }

        EntityCreated?.Invoke(entity);
        return entity;
    }

    private void Release(Entity entity)
    {
        // Swap the entity with the last live one, then shrink the live range over it. What is left in the free
        // range is the same slot index with the next version: the old handle can never match it again.
        var position = _entityPositions[entity.Index];
        var last = _aliveCount - 1;
        var moved = _entities[last];
        _entities[position] = moved;
        _entityPositions[moved.Index] = position;

        var nextVersion = entity.Version + 1;
        if (nextVersion == 0)
        {
            nextVersion = 1; // Version 0 means "null"; skip it when the counter wraps.
        }

        _entities[last] = new Entity(entity.Index, nextVersion);
        _entityPositions[entity.Index] = last;
        _aliveCount = last;
    }

    private bool IsDying(Entity entity)
    {
        for (var i = 0; i < _dyingCount; i++)
        {
            if (_dying[i] == entity)
            {
                return true;
            }
        }

        return false;
    }

    private Pool<T>? FindPool<T>() where T : struct
    {
        var id = ComponentType<T>.Id;
        var pools = _pools;
        return (uint)id < (uint)pools.Length ? (Pool<T>?)pools[id] : null;
    }

    private Pool<T> CreatePool<T>() where T : struct
    {
        var info = ComponentType<T>.Info;
        var pool = new Pool<T>(this, info);
        _poolOrder.Add(pool);
        Place(info, pool);
        return pool;
    }

    private void Place(ComponentTypeInfo info, Pool pool)
    {
        if (info.Id >= _pools.Length)
        {
            Array.Resize(ref _pools, Math.Max(info.Id + 1, Math.Max(16, _pools.Length * 2)));
        }

        _pools[info.Id] = pool;
        if (pool.Name != null)
        {
            _poolsByName.Add(pool.Name, pool);
        }
    }

    /// <summary>The pool for a component known only by its stable name, created on first use. Null when the name is unknown.</summary>
    private Pool? FindPool(string name)
    {
        if (_poolsByName.TryGetValue(name, out var pool))
        {
            return pool;
        }

        return ComponentTypes.TryGetInfo(name, out var info) ? info.CreatePool(this) : null;
    }
}
