//
// ModuleTable.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace Fluint.Layer.DependencyInjection;

/// <summary>
///     Which class answers which interface, at one moment. It never changes: a swap builds a new table and
///     replaces the reference, so a thread always works with one complete table, old or new.
/// </summary>
internal sealed class ModuleTable
{
    public ModuleTable(int version, IEnumerable<ModuleRegistration> registrations, IEnumerable<Type> instanced)
    {
        Version = version;
        Registrations = registrations.ToDictionary(registration => registration.Abstraction);
        Instanced = instanced.ToArray();
    }

    public int Version
    {
        get;
    }

    public IReadOnlyDictionary<Type, ModuleRegistration> Registrations
    {
        get;
    }

    /// <summary>The instanced classes, in creation order.</summary>
    public IReadOnlyList<Type> Instanced
    {
        get;
    }

    /// <summary>
    ///     Which constructor to call for a class. It is part of the table because the choice depends on what is
    ///     registered, and because a cache that outlived the table would keep a replaced class in memory.
    /// </summary>
    public ConcurrentDictionary<Type, ModulePacket.ConstructionPlan> Plans
    {
        get;
    } = new();

    public bool TryGet(Type type, out ModuleRegistration registration)
    {
        if (Registrations.TryGetValue(type, out registration!))
        {
            return true;
        }

        // IRepository<Mesh> is answered by the registration for the open definition IRepository<>.
        return type is { IsGenericType: true, IsGenericTypeDefinition: false }
               && Registrations.TryGetValue(type.GetGenericTypeDefinition(), out registration!);
    }
}
