//
// LoadedOnce.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Concurrent;
using System.Threading;
using Fluint.Layer.DependencyInjection;

namespace Fluint.Tests;

/// <summary>
///     The modules of a manifest, loaded for the first test and shared by the others. <see cref="ModulesManager.LoadManifest" />
///     loads every DLL into a place of its own each time, so .NET would compile the same code again for every test. A test still
///     gets a collection and a packet of its own, and with them its own objects. A test about replacing modules needs the real one.
/// </summary>
internal static class LoadedOnce
{
    private static readonly ConcurrentDictionary<ModuleManifest, Lazy<ModuleCollection>> Known = new();

    public static ModuleCollection LoadManifest(ModuleManifest manifest, Action<ModuleCollection> configure)
    {
        var loaded = Known.GetOrAdd(manifest, static key => new Lazy<ModuleCollection>(() => ModulesManager.LoadManifest(key), LazyThreadSafetyMode.ExecutionAndPublication)).Value;
        var collection = new ModuleCollection();
        foreach (var module in loaded.Registrations)
        {
            collection.AddModule(module.Abstraction, module.Implementation, module.Lifetime);
        }

        foreach (var module in loaded.Instanced)
        {
            collection.AddInstanced(module);
        }

        configure(collection);
        return collection;
    }
}
