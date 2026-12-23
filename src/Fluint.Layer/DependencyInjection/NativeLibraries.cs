//
// NativeLibraries.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Threading;

namespace Fluint.Layer.DependencyInjection;

/// <summary>
///     Finds native libraries that belong to modules. .NET looks next to the executable, but a module's build puts
///     them in <c>base/runtimes/&lt;platform&gt;/native</c>, where nobody looked before.
/// </summary>
internal static class NativeLibraries
{
    private static readonly Lock Gate = new();

    // Modules folder -> the resolvers of the DLLs in it, created when a library is first missing.
    private static readonly Dictionary<string, Lazy<AssemblyDependencyResolver[]>> Folders = [];

    /// <summary>
    ///     Makes the default context look in a modules folder too, for libraries it cannot find by itself. The
    ///     <c>.deps.json</c> file the build writes next to each module says which file is right for this platform.
    /// </summary>
    public static void ServeDefaultContextFrom(string modulesFolder)
    {
        lock (Gate)
        {
            if (Folders.Count == 0)
            {
                AssemblyLoadContext.Default.ResolvingUnmanagedDll += (_, name) => Resolve(name);
            }

            Folders.TryAdd(modulesFolder, new Lazy<AssemblyDependencyResolver[]>(() =>
                Directory.GetFiles(modulesFolder, "*.deps.json")
                    .Select(file => file[..^".deps.json".Length] + ".dll")
                    .Where(File.Exists)
                    .Select(file => new AssemblyDependencyResolver(file))
                    .ToArray()));
        }
    }

    /// <summary>Looks for a library next to a module and in its <c>runtimes</c> folder.</summary>
    public static string? Find(string folder, string name)
    {
        string[] places = [folder, Path.Combine(folder, "runtimes", RuntimeInformation.RuntimeIdentifier, "native")];
        string[] files = OperatingSystem.IsWindows() ? [name, name + ".dll"]
            : OperatingSystem.IsMacOS() ? [name, $"lib{name}.dylib", name + ".dylib"]
            : [name, $"lib{name}.so", name + ".so"];

        return places.SelectMany(_ => files, Path.Combine).FirstOrDefault(File.Exists);
    }

    /// <summary>Loads a library that came with Fluint's own modules. 0 when there is none with that name.</summary>
    public static nint Resolve(string name)
    {
        KeyValuePair<string, Lazy<AssemblyDependencyResolver[]>>[] folders;

        lock (Gate)
        {
            folders = Folders.ToArray();
        }

        foreach (var (folder, resolvers) in folders)
        {
            if (!Directory.Exists(folder))
            {
                continue;
            }

            var path = resolvers.Value.Select(resolver => resolver.ResolveUnmanagedDllToPath(name))
                .FirstOrDefault(found => found is not null) ?? Find(folder, name);

            if (path is not null && NativeLibrary.TryLoad(path, out var handle))
            {
                return handle;
            }
        }

        return 0;
    }
}
