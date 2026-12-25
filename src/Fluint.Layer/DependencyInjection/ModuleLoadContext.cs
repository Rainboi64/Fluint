//
// ModuleLoadContext.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.IO;
using System.Reflection;
using System.Linq;
using Fluint.Layer.Runtime;
using System.Runtime.Loader;

namespace Fluint.Layer.DependencyInjection;

/// <summary>
///     The private room one live-swappable module is loaded into. "Collectible" means the runtime can throw the
///     whole room away, code included, once nothing refers to anything inside it.
/// </summary>
/// <remarks>
///     <para>
///         <b>Type identity.</b> For the runtime a type is its name plus the loaded copy of the DLL it came
///         from. If the module had its own copy of <c>Fluint.Layer</c>, its <c>ILogger</c> would be a different
///         type from the program's <c>ILogger</c> and every cast would fail. So everything that is shared is
///         answered by the default context, and only what is private to the module is loaded here.
///     </para>
///     <para>
///         <b>Files stay free.</b> DLLs are read into memory first, so the file can be rebuilt while it is in use.
///         A consequence is that <c>Assembly.Location</c> is empty for such a module.
///     </para>
/// </remarks>
internal sealed class ModuleLoadContext : AssemblyLoadContext
{
    private readonly string _folder;
    private readonly ModuleLoader _loader;
    private readonly string _path;
    private AssemblyDependencyResolver? _resolver;

    public ModuleLoadContext(ModuleLoader loader, string path) : base(Path.GetFileNameWithoutExtension(path), true)
    {
        _loader = loader;
        _path = path;
        _folder = Path.GetDirectoryName(path)!;
    }

    // Reads <module>.deps.json when there is one. Created late: it is only needed for private dependencies. A page has none.
    private AssemblyDependencyResolver? Resolver => OperatingSystem.IsBrowser() ? null : _resolver ??= new AssemblyDependencyResolver(_path);

    public Assembly LoadMain()
    {
        return LoadFromMemory(_path);
    }

    /// <summary>
    ///     Asked for every DLL the module references. Returning null means "use the default context's answer".
    /// </summary>
    protected override Assembly? Load(AssemblyName name)
    {
        if (_loader.IsHostAssembly(name.Name!))
        {
            return null;
        }

        // A library in the modules folder is shared by all modules: one copy, in the default context.
        if (_loader.LoadShared(name.Name!) is { } shared)
        {
            return shared;
        }

        var path = Path.Combine(_folder, name.Name + ".dll");

        if (!File.Exists(path))
        {
            path = Resolver?.ResolveAssemblyToPath(name);
        }

        return path is null ? null : LoadFromMemory(path);
    }

    /// <summary>Asked for every native library a <c>[DllImport]</c> in the module names.</summary>
    protected override nint LoadUnmanagedDll(string name)
    {
        var path = Resolver?.ResolveUnmanagedDllToPath(name) ?? ModuleNativeLibraries.Candidates(_folder, name).FirstOrDefault();

        // Then the ones Fluint ships. .NET asks the default context only about modules that were loaded there.
        return path is null ? ModuleNativeLibraries.Load(name) : LoadUnmanagedDllFromPath(path);
    }

    private Assembly LoadFromMemory(string path)
    {
        using var assembly = new MemoryStream(File.ReadAllBytes(path));
        var symbolsPath = Path.ChangeExtension(path, ".pdb");

        if (!File.Exists(symbolsPath))
        {
            return LoadFromStream(assembly);
        }

        // The symbols are what puts file names and line numbers into the module's stack traces.
        using var symbols = new MemoryStream(File.ReadAllBytes(symbolsPath));
        return LoadFromStream(assembly, symbols);
    }
}
