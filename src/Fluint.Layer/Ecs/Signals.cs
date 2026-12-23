//
// Signals.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

namespace Fluint.Layer.Ecs;

/// <summary>Raised after an entity was created.</summary>
public delegate void EntityCreatedHandler(Entity entity);

/// <summary>
///     Raised after an entity was destroyed. Its components are already gone and the handle is no longer alive;
///     <paramref name="id" /> is the stable id it had (<see cref="StableId.None" /> for a local entity).
/// </summary>
public delegate void EntityDestroyedHandler(Entity entity, StableId id);

/// <summary>Raised after a component was added. The entity already has it.</summary>
public delegate void ComponentAddedHandler<T>(Entity entity, in T value) where T : struct;

/// <summary>Raised after <c>Set</c>, <c>Patch</c> or <c>MarkChanged</c> replaced a component's value.</summary>
public delegate void ComponentChangedHandler<T>(Entity entity, in T oldValue, in T newValue) where T : struct;

/// <summary>Raised after a component was removed. The entity no longer has it; <paramref name="oldValue" /> is what it held.</summary>
public delegate void ComponentRemovedHandler<T>(Entity entity, in T oldValue) where T : struct;

/// <summary>Receives the type-erased stream of changes to the shared part of a registry.</summary>
public delegate void ChangeHandler(in Change change);

/// <summary>A callback that edits a component in place.</summary>
public delegate void RefAction<T>(ref T value) where T : struct;
