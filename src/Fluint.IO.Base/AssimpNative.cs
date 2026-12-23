//
// AssimpNative.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.IO;
using System.Runtime.InteropServices;
using Assimp;
using Assimp.Unmanaged;

namespace Fluint.IO.Base;

/// <summary>
///     Creates Assimp contexts. AssimpNet loads its native library with code of its own, which only looks beside
///     the executable, so it is told here where the copy in the modules folder is.
/// </summary>
internal static class AssimpNative
{
    private static readonly object Gate = new();

    public static AssimpContext CreateContext()
    {
        lock (Gate)
        {
            var library = AssimpLibrary.Instance;

            if (!library.IsLibraryLoaded && FindLibrary() is { } path)
            {
                library.LoadLibrary(path);
            }
        }

        // When nothing was found, AssimpNet searches in its own way and reports what it could not load.
        return new AssimpContext();
    }

    private static string FindLibrary()
    {
        var folder = Path.GetDirectoryName(typeof(AssimpNative).Assembly.Location);

        if (string.IsNullOrEmpty(folder))
        {
            return null;
        }

        var (system, fileName) = OperatingSystem.IsWindows() ? ("win", "assimp.dll")
            : OperatingSystem.IsMacOS() ? ("osx", "libassimp.dylib")
            : ("linux", "libassimp.so");
        var architecture = RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();

        // Beside the module first: on Apple Silicon the build puts the arm64 library there, because the package
        // only has one for Intel.
        foreach (var candidate in new[]
                 {
                     Path.Combine(folder, fileName),
                     Path.Combine(folder, "runtimes", $"{system}-{architecture}", "native", fileName)
                 })
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}
