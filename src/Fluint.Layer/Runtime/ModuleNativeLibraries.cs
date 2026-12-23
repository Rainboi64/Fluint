//
// ModuleNativeLibraries.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Threading;

namespace Fluint.Layer.Runtime;

/// <summary>
///     Lets modules bring native libraries. .NET looks for those next to the executable and where the executable's
///     own dependency list says, and knows neither the modules folder nor its <c>runtimes</c> subfolder. This adds
///     both as a last resort, so GLFW, Dear ImGui and Assimp are found without copying them around.
/// </summary>
internal static class ModuleNativeLibraries
{
    private static int _isRegistered;

    public static void Register(string modulesFolder)
    {
        if (Interlocked.Exchange(ref _isRegistered, 1) == 0)
        {
            AssemblyLoadContext.Default.ResolvingUnmanagedDll += (_, name) => Load(modulesFolder, name);
        }
    }

    private static nint Load(string modulesFolder, string name)
    {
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
            foreach (var fileName in new[] { name, name + extension, prefix + name + extension })
            {
                var path = Path.Combine(folder, fileName);
                if (File.Exists(path) && NativeLibrary.TryLoad(path, out var handle))
                {
                    return handle;
                }
            }
        }

        return 0;
    }
}
