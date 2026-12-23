//
// AssimpNative.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.IO;
using System.Linq;
using Assimp;
using Assimp.Unmanaged;
using Fluint.Layer.Runtime;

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

    // The folder is worked out from the program and not from this DLL: a module that can be swapped is loaded from
    // memory, so its DLL has no location. On Apple Silicon the build puts the arm64 library in the modules folder
    // itself, which is searched first, because the package only has one for Intel.
    private static string FindLibrary()
    {
        var modules = Path.Combine(AppContext.BaseDirectory, InstanceManager.ModulesFolderName);
        return ModuleNativeLibraries.Candidates(modules, "assimp").FirstOrDefault();
    }
}
