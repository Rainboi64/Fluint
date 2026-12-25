//
// ModuleLoader.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Fluint.Layer.Runtime;
using System.Runtime.CompilerServices;
using System.Threading;
using Fluint.Layer.Ecs;
using Fluint.Layer.Modularity;

namespace Fluint.Layer.DependencyInjection;

/// <summary>
///     Loads module DLLs and decides where each one goes: a live-swappable module into its own
///     <see cref="ModuleLoadContext" />, everything else into the default context, where it stays until the
///     program ends.
/// </summary>
public sealed class ModuleLoader
{
    private static readonly Lazy<IReadOnlySet<string>> HostAssemblies = new(FindHostAssemblies);

    private readonly HashSet<string> _builtIn = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ModuleFile> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _gate = new();
    private readonly Dictionary<string, LoadedModule> _loaded = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _modulesFolder;

    // Lets GetPath answer without the loader keeping a replaced assembly alive.
    private readonly ConditionalWeakTable<Assembly, string> _paths = [];

    /// <param name="modulesFolder">The folder with the module DLLs and the libraries they share.</param>
    public ModuleLoader(string modulesFolder)
    {
        _modulesFolder = Path.GetFullPath(modulesFolder);
        ModuleNativeLibraries.Register(_modulesFolder);
    }

    internal IReadOnlyCollection<LoadedModule> Loaded
    {
        get
        {
            lock (_gate)
            {
                return _loaded.Values.ToArray();
            }
        }
    }

    /// <summary>
    ///     Whether the process itself brings this assembly: the .NET libraries, <c>Fluint.Layer</c> and whatever
    ///     else the executable references. There must be exactly one copy of those.
    /// </summary>
    internal bool IsHostAssembly(string name)
    {
        return HostAssemblies.Value.Contains(name);
    }

    /// <summary>
    ///     Reads the metadata of the given files. Call it with all modules before loading the first: whether two
    ///     modules share code can only be seen by looking at them together.
    /// </summary>
    internal IReadOnlyList<ModuleFile> Inspect(IEnumerable<string> paths)
    {
        var found = new List<ModuleFile>();

        lock (_gate)
        {
            foreach (var path in paths)
            {
                if (_files.Values.FirstOrDefault(known => known.Path == path && IsBuiltIn(known)) is { } builtIn)
                {
                    found.Add(builtIn);
                }
                else if (File.Exists(path) && ModuleFile.Read(path) is { } file)
                {
                    _files.TryAdd(file.Name, file);
                    found.Add(file);
                }
            }
        }

        return found;
    }

    /// <summary>
    ///     Takes a module that is part of the program and has no DLL in the modules folder, as in a page. From then on it is like one that was found there,
    ///     only that it cannot be swapped.
    /// </summary>
    /// <returns>Where its DLL would be.</returns>
    internal string Include(Assembly assembly)
    {
        lock (_gate)
        {
            var name = assembly.GetName().Name!;
            var path = Path.Combine(_modulesFolder, name + ".dll");
            _files.Add(name, ModuleFile.Of(assembly, path));
            _loaded.Add(name, new LoadedModule(name, SwapLevel.RestartRequired, "it is part of the program", 0, assembly, null));
            _paths.AddOrUpdate(assembly, path);
            _builtIn.Add(name);
            ComponentTypes.RegisterAssembly(assembly);
            return path;
        }
    }

    internal Assembly? BuiltIn(string path)
    {
        lock (_gate)
        {
            return Path.GetFileNameWithoutExtension(path) is var name && _builtIn.Contains(name) ? _loaded[name].Assembly : null;
        }
    }

    private bool IsBuiltIn(ModuleFile file)
    {
        return _builtIn.Contains(file.Name);
    }

    /// <summary>Where a module was loaded from. <c>Assembly.Location</c> is empty for a DLL loaded from memory, and for all of them in a page.</summary>
    internal string GetPath(Assembly assembly)
    {
        return _paths.TryGetValue(assembly, out var path) ? path : assembly.Location;
    }

    /// <summary>Loads a module DLL, or returns the assembly that is already loaded for it.</summary>
    internal Assembly Load(string path)
    {
        lock (_gate)
        {
            var file = _files.Values.FirstOrDefault(known => known.Path == path) ?? Inspect([path]).FirstOrDefault()
                ?? throw new BadImageFormatException($"\"{path}\" is not a .NET assembly.");

            if (_loaded.TryGetValue(file.Name, out var loaded))
            {
                return loaded.Assembly;
            }

            var (level, reason) = GetLevel(file);
            // In a page a room of its own has no use, because .NET cannot throw it away there. And it costs: what is loaded from memory is
            // interpreted, also when the program has the same code compiled ahead.
            var module = level == SwapLevel.Live && !OperatingSystem.IsBrowser()
                ? LoadIsolated(file, 0, reason)
                : new LoadedModule(file.Name, level, reason, 0, Assembly.LoadFrom(path), null);

            Add(module, path);

            if (file.DefinesComponents)
            {
                ComponentTypes.RegisterAssembly(module.Assembly);
            }

            return module.Assembly;
        }
    }

    /// <summary>
    ///     Loads a DLL into a context of its own without making it the current version of anything. The caller
    ///     either calls <see cref="Replace" /> or unloads the context.
    /// </summary>
    internal LoadedModule LoadIsolated(ModuleFile file, int version, string reason)
    {
        var context = new ModuleLoadContext(this, file.Path);

        try
        {
            var assembly = context.LoadMain();
            _paths.AddOrUpdate(assembly, file.Path);
            return new LoadedModule(file.Name, SwapLevel.Live, reason, version, assembly, context);
        }
        catch
        {
            context.Unload();
            throw;
        }
    }

    internal LoadedModule? Find(string name)
    {
        lock (_gate)
        {
            return _loaded.GetValueOrDefault(name);
        }
    }

    /// <summary>The DLL of this name in the modules folder, whether or not it is loaded.</summary>
    internal ModuleFile? FindShipped(string name)
    {
        var path = Path.Combine(_modulesFolder, name + ".dll");
        return File.Exists(path) ? ModuleFile.Read(path) : null;
    }

    /// <summary>Makes <paramref name="module" /> the current version, or forgets the module when it is null.</summary>
    internal void Replace(string name, LoadedModule? module, ModuleFile? file)
    {
        lock (_gate)
        {
            _loaded.Remove(name);
            _files.Remove(name);

            if (module is not null && file is not null)
            {
                _loaded.Add(name, module);
                _files.Add(name, file);
            }
        }
    }

    /// <summary>Loads a library that several modules use into the default context. Null when the modules folder has none.</summary>
    internal Assembly? LoadShared(string name)
    {
        var path = Path.Combine(_modulesFolder, name + ".dll");
        return File.Exists(path) ? Assembly.LoadFrom(path) : null;
    }

    /// <summary>The swap level of a module in the modules folder, and the reason for it.</summary>
    internal (SwapLevel Level, string Reason) GetLevel(ModuleFile file)
    {
        if (IsHostAssembly(file.Name))
        {
            return (SwapLevel.RestartRequired, "the executable itself is built on it");
        }

        // A module that references another module uses its classes directly, not through Fluint.Layer. Swapping
        // only one of them would leave the other holding types of a DLL that is gone.
        var partners = _files.Values
            .Where(other => other.Name != file.Name && IsModule(other)
                                                    && (file.References.Contains(other.Name) ||
                                                        other.References.Contains(file.Name)))
            .Select(other => other.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();

        if (file.DeclaredLevel is { } declared && (declared != SwapLevel.Live || partners.Length == 0))
        {
            return (declared, file.DeclaredReason ?? (declared == SwapLevel.Live ? "declared by the module" : "no reason given"));
        }

        return partners.Length > 0
            ? (SwapLevel.RestartRequired, $"shares code directly with {string.Join(", ", partners)}")
            : (SwapLevel.RestartRequired, "declares no swap level");
    }

    private static bool IsModule(ModuleFile file)
    {
        return file.References.Contains(typeof(IModule).Assembly.GetName().Name!);
    }

    private void Add(LoadedModule module, string path)
    {
        _loaded.Add(module.Name, module);

        // .NET may answer LoadFrom with a copy that was already loaded from elsewhere, and knows from where. In a page it does not.
        if (module.Context is not null || module.Assembly.Location.Length == 0)
        {
            _paths.AddOrUpdate(module.Assembly, path);
        }
    }

    private static IReadOnlySet<string> FindHostAssemblies()
    {
        // The list of DLLs the runtime was started with. It is called "trusted" for historical reasons.
        var platform = (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(path => Path.GetFileNameWithoutExtension(path)!);

        return new HashSet<string>(platform, StringComparer.OrdinalIgnoreCase)
        {
            typeof(IModule).Assembly.GetName().Name!
        };
    }
}

/// <summary>A loaded module DLL. <paramref name="Context" /> is null when it lives in the default context.</summary>
internal sealed record LoadedModule(
    string Name,
    SwapLevel Level,
    string Reason,
    int Version,
    Assembly Assembly,
    ModuleLoadContext? Context);
