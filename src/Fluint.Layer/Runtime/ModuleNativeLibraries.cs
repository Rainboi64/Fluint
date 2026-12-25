//
// ModuleNativeLibraries.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Threading;

namespace Fluint.Layer.Runtime;

/// <summary>
///     Lets modules bring native libraries. .NET looks for those next to the executable and where the executable's
///     own dependency list says, and knows neither the modules folder nor its <c>runtimes</c> subfolder. This adds
///     both as a last resort, so GLFW, Dear ImGui and Assimp are found without copying them around.
/// </summary>
public static class ModuleNativeLibraries
{
    // More than one only in tests, where several programs run in one process.
    private static readonly ConcurrentDictionary<string, bool> Folders = [];
    private static int _isRegistered;

    public static void Register(string modulesFolder)
    {
        Folders.TryAdd(modulesFolder, true);

        if (Interlocked.Exchange(ref _isRegistered, 1) == 0)
        {
            AssemblyLoadContext.Default.ResolvingUnmanagedDll += (_, name) => Load(name);
        }
    }

    /// <summary>
    ///     Loads a library from the modules folder. 0 when there is none. .NET asks the default context only about
    ///     DLLs that were loaded there, so the context of a swappable module calls this itself.
    /// </summary>
    internal static nint Load(string name)
    {
        foreach (var path in Folders.Keys.SelectMany(folder => Candidates(folder, name)))
        {
            if (NativeLibrary.TryLoad(path, out var handle))
            {
                return handle;
            }
        }

        return 0;
    }

    /// <summary>The files in the modules folder that could be the library <paramref name="name" />, best first.</summary>
    public static IEnumerable<string> Candidates(string modulesFolder, string name)
    {
        // Whoever says where a library is means that one, for example a part of macOS. It cannot be in the folder too.
        if (Path.IsPathRooted(name))
        {
            yield break;
        }

        var architecture = RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
        var (system, prefix, extension) = OperatingSystem.IsWindows() ? ("win", "", ".dll")
            : OperatingSystem.IsMacOS() ? ("osx", "lib", ".dylib")
            : ("linux", "lib", ".so");

        foreach (var folder in new[]
                 {
                     modulesFolder,
                     Path.Combine(modulesFolder, "runtimes", $"{system}-{architecture}", "native"),
                     Path.Combine(modulesFolder, "runtimes", system, "native")
                 })
        {
            if (!Directory.Exists(folder))
            {
                continue;
            }

            foreach (var fileName in new[] { name, name + extension, prefix + name + extension })
            {
                var path = Path.Combine(folder, fileName);
                if (File.Exists(path))
                {
                    yield return path;
                }
            }

            // Packages often ship a library with its version in the name and ask for it without: GLFW is
            // "libglfw.3.dylib" on macOS and "libglfw.so.3" on Linux, and the code asks for "glfw".
            foreach (var path in Directory.EnumerateFiles(folder, $"{prefix}{name}.*").Order(StringComparer.Ordinal))
            {
                if (IsVersioned(Path.GetFileName(path), prefix + name, extension))
                {
                    yield return path;
                }
            }
        }
    }

    // True for "libglfw.3.dylib" and "libglfw.so.3.3"; false for "libglfw.dylib" and "libglfw.debug.dylib".
    private static bool IsVersioned(string fileName, string name, string extension)
    {
        var rest = fileName[name.Length..].Replace(extension, "", StringComparison.Ordinal);
        return rest.Length > 1 && fileName.Contains(extension, StringComparison.Ordinal) &&
               rest.All(character => character == '.' || char.IsAsciiDigit(character));
    }
}
