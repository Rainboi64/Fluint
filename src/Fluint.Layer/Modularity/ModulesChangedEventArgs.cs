//
// ModulesChangedEventArgs.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using Fluint.Layer.Ecs;

namespace Fluint.Layer.Modularity;

/// <summary>What <see cref="DependencyInjection.ModulePacket.ModulesChanged" /> tells its handlers.</summary>
public sealed class ModulesChangedEventArgs : EventArgs
{
    private ComponentMigration? _migration;

    internal ModulesChangedEventArgs(string module, bool instancedChanged, ComponentMigration migration)
    {
        Module = module;
        InstancedChanged = instancedChanged;
        _migration = migration;
    }

    /// <summary>The module that was added, replaced or removed.</summary>
    public string Module
    {
        get;
    }

    /// <summary>Whether <c>GetInstances()</c> now returns a different list (commands, jobs, tools, exporters).</summary>
    public bool InstancedChanged
    {
        get;
    }

    /// <summary>
    ///     Converts a recorded change whose component type was replaced, so that an undo history keeps working.
    ///     Any other change is returned as it is. A <see cref="ChangeRecorder" /> that is still attached to its
    ///     registry is converted without asking.
    /// </summary>
    /// <exception cref="System.InvalidOperationException">
    ///     Called after the event was over. By then the old component type is gone.
    /// </exception>
    public Change Migrate(in Change change)
    {
        return (_migration ?? throw new InvalidOperationException(
            "Changes can only be converted while the ModulesChanged event is being raised.")).Convert(in change);
    }

    /// <summary>Lets go of the old component types, so that a handler that keeps this object does no harm.</summary>
    internal void Close()
    {
        _migration = null;
    }
}
