//
// ChangeRecorder.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;

namespace Fluint.Layer.Ecs;

/// <summary>
///     Listens to a registry and collects its changes, in the order they happened, into a list.
/// </summary>
/// <remarks>
///     The list is the raw material for an undo step, an incremental save or a network packet. A recorder only
///     sees changes made while it is attached; dispose it to detach.
/// </remarks>
public sealed class ChangeRecorder : IDisposable
{
    private readonly List<Change> _changes = [];
    private readonly Registry _registry;
    private bool _attached;

    public ChangeRecorder(Registry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        _registry = registry;
        _registry.ChangeEmitted += OnChange;
        _attached = true;
    }

    /// <summary>The changes recorded so far, oldest first.</summary>
    public IReadOnlyList<Change> Changes => _changes;

    /// <summary>Returns the recorded changes and starts an empty list.</summary>
    public Change[] Drain()
    {
        var drained = _changes.ToArray();
        _changes.Clear();
        return drained;
    }

    public void Clear()
    {
        _changes.Clear();
    }

    public void Dispose()
    {
        if (_attached)
        {
            _registry.ChangeEmitted -= OnChange;
            _attached = false;
        }
    }

    /// <summary>Rewrites recorded values after a component type was replaced.</summary>
    internal void Migrate(ComponentMigration migration)
    {
        for (var i = 0; i < _changes.Count; i++)
        {
            var change = _changes[i];
            _changes[i] = migration.Convert(in change);
        }
    }

    private void OnChange(in Change change)
    {
        _changes.Add(change);
    }
}
