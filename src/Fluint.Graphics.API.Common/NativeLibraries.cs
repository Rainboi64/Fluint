//
// NativeLibraries.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace Fluint.Graphics.API.Common;

/// <summary>
///     Finds the native libraries that come with NuGet packages. The .NET host only looks next to the executable,
///     but modules are loaded from their own folder, which has its natives under
///     <c>runtimes/&lt;platform&gt;/native</c>.
/// </summary>
public static class NativeLibraries
{
    /// <summary>
    ///     The full path of the first of <paramref name="fileNames" /> that ships with Fluint, or null.
    /// </summary>
    public static string Find(params string[] fileNames)
    {
        foreach (var folder in Folders())
        {
            foreach (var fileName in fileNames)
            {
                var path = Path.Combine(folder, fileName);
                if (File.Exists(path))
                {
                    return path;
                }
            }
        }

        return null;
    }

    /// <summary>
    ///     A library's file name on this operating system: <c>libname.dylib</c>, <c>libname.so</c> or
    ///     <c>name.dll</c>.
    /// </summary>
    public static string FileName(string name)
    {
        if (OperatingSystem.IsWindows())
        {
            return name + ".dll";
        }

        return OperatingSystem.IsMacOS() ? $"lib{name}.dylib" : $"lib{name}.so";
    }

    private static IEnumerable<string> Folders()
    {
        var architecture = RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
        var system = OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsMacOS() ? "osx" : "linux";
        var modules = Path.GetDirectoryName(typeof(NativeLibraries).Assembly.Location);

        foreach (var root in new[] { modules, AppContext.BaseDirectory })
        {
            if (string.IsNullOrEmpty(root))
            {
                continue;
            }

            yield return root;
            yield return Path.Combine(root, "runtimes", $"{system}-{architecture}", "native");
            yield return Path.Combine(root, "runtimes", system, "native");
        }
    }
}
