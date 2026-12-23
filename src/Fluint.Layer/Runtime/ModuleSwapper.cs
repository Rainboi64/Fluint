//
// ModuleSwapper.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Threading;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Ecs;
using Fluint.Layer.Modularity;
using Fluint.Layer.Threading;

namespace Fluint.Layer.Runtime;

/// <summary>The implementation of <see cref="IModuleSwapper" />. One per process, owned by <see cref="InstanceManager" />.</summary>
/// <remarks>
///     The order of a swap, all of it on the main thread:
///     <list type="number">
///         <item>Load the new DLL beside the old one and check that it fits.</item>
///         <item>Pause the old singletons and wait for calls that are still running.</item>
///         <item>Ask the old objects for their state, move ECS components, build the new objects, give them the state.</item>
///         <item>Switch. Up to here any failure cancels the swap and the old version goes on.</item>
///         <item>Dispose the old objects, cut every connection to them, and unload the old DLL.</item>
///     </list>
/// </remarks>
internal sealed class ModuleSwapper : IModuleSwapper
{
    /// <summary>How long a swap waits for a call that is running inside the old version.</summary>
    internal static readonly TimeSpan Patience = TimeSpan.FromSeconds(2);

    private readonly InstanceManager _host;
    private readonly List<PendingUnload> _pending = [];
    private readonly Lock _swapping = new();

    public ModuleSwapper(InstanceManager host)
    {
        _host = host;
    }

    public bool Enabled => _host.Store is not null && !_host.IsTrial;

    public IReadOnlyList<ModuleInfo> Modules
    {
        get
        {
            var modules = _host.Loader.Loaded
                .Select(module => new ModuleInfo(module.Name, module.Level, module.Reason, module.Version))
                .ToList();

            // The Fluint parts of the process itself, so that the list answers "what can I replace?" completely.
            var known = modules.Select(module => module.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            modules.AddRange(AssemblyLoadContext.Default.Assemblies
                .Select(assembly => assembly.GetName().Name!)
                .Where(name => name.StartsWith("Fluint", StringComparison.Ordinal) && _host.Loader.IsHostAssembly(name)
                    && known.Add(name))
                .Select(name => new ModuleInfo(name, SwapLevel.RestartRequired, "the executable itself is built on it", 0)));

            return modules.OrderBy(module => module.Name, StringComparer.Ordinal).ToArray();
        }
    }

    public SwapReport Swap(string module, int version)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(module);

        if (!Enabled)
        {
            return new SwapReport
            {
                Module = module,
                ToVersion = version,
                Error = $"Hot swapping is off. Start Fluint with {HotSwapOptions.HotSwapArgument} <folder> to allow it."
            };
        }

        var dispatcher = _host.Packets.Select(packet =>
                packet.SingletonMappings.TryGetValue(typeof(IMainThreadDispatcher), out var found) ? found : null)
            .OfType<IMainThreadDispatcher>().FirstOrDefault();

        // Without a main loop (the console) the dispatcher runs the action right here.
        var report = dispatcher is null
            ? SwapOnThisThread(module, version)
            : dispatcher.Invoke(() => SwapOnThisThread(module, version));

        _host.Store!.History.Log("swap", module, version, report.Succeeded, report.Succeeded ? null : report.Error);

        if (!report.Succeeded || report.FromVersion is null)
        {
            return report;
        }

        var unload = CheckUnloads().FirstOrDefault(status =>
                         status.Module == report.Module && status.Version == report.FromVersion && !status.Collected)
                     ?? new UnloadStatus(report.Module, report.FromVersion.Value, true, []);

        if (!unload.Collected)
        {
            _host.Store.History.Log("leak", module, report.FromVersion, false, string.Join("; ", unload.LikelyHolders));
        }

        return report with { Unload = unload };
    }

    public IReadOnlyList<UnloadStatus> CheckUnloads()
    {
        PendingUnload[] pending;

        lock (_pending)
        {
            pending = _pending.ToArray();
        }

        if (pending.Length > 0)
        {
            TypeCaches.Clear();
        }

        // Unloading is a request, not a command: the runtime drops the DLL when the garbage collector finds that
        // nothing refers to it. Objects with finalizers need a second round, and the main thread may still be
        // returning from the swap.
        for (var attempt = 0; attempt < 10 && pending.Any(unload => unload.Context.IsAlive); attempt++)
        {
            if (attempt > 2)
            {
                Thread.Sleep(10);
            }

            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        var statuses = pending
            .Select(unload => new UnloadStatus(unload.Module, unload.Version, !unload.Context.IsAlive,
                unload.Context.IsAlive ? DescribeHolders(unload) : []))
            .ToArray();

        lock (_pending)
        {
            _pending.RemoveAll(unload => !unload.Context.IsAlive);
        }

        return statuses;
    }

    // NoInlining: a local variable that holds something of the old DLL would keep it in memory for as long as the
    // method that owns the variable runs. In a method of its own, it is gone when that method returns.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private SwapReport SwapOnThisThread(string module, int version)
    {
        lock (_swapping)
        {
            var from = _host.Loader.Find(module);
            var report = new SwapReport { Module = from?.Name ?? module, FromVersion = from?.Version, ToVersion = version };
            LoadedModule? candidate = null;

            try
            {
                var file = FindCandidate(module, version, from);
                Type[] types = [];

                if (file is not null)
                {
                    var (_, reason) = _host.Loader.GetLevel(file);
                    candidate = _host.Loader.LoadIsolated(file, version, reason);
                    types = ContractCheck.Validate(candidate.Assembly, file.Path);
                }

                report = report with { ToVersion = file is null ? null : version };
                return Switch(report, from, candidate, file, types);
            }
            catch (Exception exception)
            {
                if (candidate is not null)
                {
                    Discard(candidate);
                }

                return report with { Error = exception.GetBaseException().Message };
            }
        }
    }

    /// <summary>Applies the rules about what may replace what. Null means that the module is to be removed.</summary>
    private ModuleFile? FindCandidate(string module, int version, LoadedModule? from)
    {
        if (_host.Loader.IsHostAssembly(module))
        {
            throw new ModuleException(
                $"{module} is part of the running program itself. Replace the file and restart Fluint.");
        }

        if (from is not null && from.Level != SwapLevel.Live)
        {
            throw new ModuleException(from.Level == SwapLevel.SubsystemRestart
                ? $"{module} can only be replaced by restarting the part of the program that runs on it, which " +
                  $"Fluint cannot do yet ({from.Reason}). Restart Fluint."
                : $"{module} can only be replaced by restarting Fluint: {from.Reason}.");
        }

        if (from?.Version == version)
        {
            throw new ModuleException($"{module} already runs this version.");
        }

        if (!_host.Manifest.IsAssemblyActive(module))
        {
            throw new ModuleException($"{module} is disabled, so it is not loaded.");
        }

        ModuleFile? file;

        if (version == 0)
        {
            file = _host.Loader.FindShipped(module);

            if (file is null)
            {
                return from is null ? throw new ModuleException($"There is no module called {module}.") : null;
            }
        }
        else
        {
            var path = _host.Store!.GetVersionPath(module, version);
            file = ModuleFile.Read(path) ?? throw new ModuleException($"\"{path}\" is not a .NET assembly.");
        }

        if (!string.Equals(file.Name, module, StringComparison.OrdinalIgnoreCase))
        {
            throw new ModuleException($"The DLL calls itself {file.Name}, not {module}.");
        }

        var (level, reason) = _host.Loader.GetLevel(file);

        return level == SwapLevel.Live
            ? file
            : throw new ModuleException(
                $"The new version cannot be swapped in while Fluint runs: {reason}. A live-swappable module says " +
                "[assembly: ModuleSwap(SwapLevel.Live)] and references no other module.");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private SwapReport Switch(SwapReport report, LoadedModule? from, LoadedModule? to, ModuleFile? file, Type[] types)
    {
        var classes = types.Where(type => ModulesManager.IsModuleClass(type)
                                          && !_host.DisabledImplementations.Contains(type.FullName!));
        var next = _host.Collection.With(from?.Assembly!, classes);
        var warnings = new List<string>();
        var stages = new List<(ModulePacket Packet, ModulePacket.Stage Stage)>();
        ComponentMigration? migration = null;
        var started = Stopwatch.GetTimestamp();

        try
        {
            foreach (var packet in _host.Packets)
            {
                stages.Add((packet, packet.BeginSwap(next, from?.Context!, Patience)));
            }

            stages.ForEach(entry => entry.Stage.CaptureState());
            migration = ComponentMigration.Begin(from?.Context, to?.Assembly);
            stages.ForEach(entry => entry.Stage.Build());

            // The last step that can fail. Written before the switch: if the program dies in between, the next
            // start goes back to the last known good set, whichever of the two was recorded.
            _host.Store!.History.SetActive(_host.Store.SourceFolder, report.Module, report.ToVersion ?? 0);
        }
        catch
        {
            stages.ForEach(entry => entry.Stage.Abort());
            migration?.Rollback();
            throw;
        }

        var instancedChanged = stages.Any(entry => entry.Stage.InstancedChanged);
        var retired = stages.Select(entry => (entry.Packet, Objects: entry.Stage.Commit(warnings))).ToList();
        _host.Collection = next;
        _host.Loader.Replace(report.Module, to, file);
        var pause = Stopwatch.GetElapsedTime(started);

        migration.Commit();
        warnings.AddRange(migration.Warnings);
        warnings.AddRange(next.Conflicts
            .Where(conflict => conflict.Ignored.Append(conflict.Chosen).Any(type => type.Assembly == to?.Assembly))
            .Select(conflict => conflict.ToString()));

        var survivors = retired.SelectMany(entry => entry.Objects)
            .Select(module => (new WeakReference(module), TypeNames.Describe(module.GetType()))).ToArray();

        foreach (var (packet, objects) in retired)
        {
            packet.ReleaseRetired(from?.Context!, objects, warnings);
            var change = new ModulesChangedEventArgs(report.Module, instancedChanged, migration);
            packet.RaiseModulesChanged(change, warnings);
            change.Close();
        }

        if (from?.Context is not null)
        {
            Unload(from, survivors);
        }

        return report with
        {
            Succeeded = true, Pause = pause, Warnings = warnings, MigratedComponents = migration.Moved
        };
    }

    /// <summary>Removes every trace of a version that did not make it.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void Discard(LoadedModule candidate)
    {
        foreach (var packet in _host.Packets)
        {
            packet.RemoveHandlers(candidate.Context!, []);
        }

        Unload(candidate, []);
    }

    private void Unload(LoadedModule module, (WeakReference, string)[] objects)
    {
        foreach (var registry in Registry.All())
        {
            registry.RemoveHandlers(module.Context!);
        }

        lock (_pending)
        {
            _pending.Add(new PendingUnload(module.Name, module.Version, new WeakReference(module.Context), objects));
        }

        module.Context!.Unload();
    }

    private IReadOnlyList<string> DescribeHolders(PendingUnload unload)
    {
        var holders = unload.Objects
            .Where(entry => entry.Object.IsAlive)
            .Select(entry => $"something still refers to the old {entry.Type} object, although it was replaced")
            .Concat(_host.Packets.SelectMany(packet => packet.DescribeSurvivors(unload.Context)))
            .Distinct()
            .ToList();

        if (holders.Count == 0)
        {
            holders.Add("no module object is left, so it is one of: a thread, task or timer the module started; code " +
                        "of the old version that is still running; an event of a library or of a static class; a " +
                        "library that remembers types it has seen (Newtonsoft.Json does)");
        }

        return holders;
    }

    private sealed record PendingUnload(
        string Module,
        int Version,
        WeakReference Context,
        (WeakReference Object, string Type)[] Objects);
}
