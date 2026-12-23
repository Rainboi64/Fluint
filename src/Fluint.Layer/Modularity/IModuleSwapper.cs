//
// IModuleSwapper.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System.Collections.Generic;

namespace Fluint.Layer.Modularity;

/// <summary>
///     Replaces modules in the running program. A host service: the loader registers it, so a module gets it as
///     a constructor parameter or with <c>packet.Resolve&lt;IModuleSwapper&gt;()</c>.
/// </summary>
/// <remarks>
///     It only does the replacing. Creating, building and trying a module is <see cref="IModuleWorkshop" />,
///     which is what people and tools should normally use.
/// </remarks>
public interface IModuleSwapper
{
    /// <summary>
    ///     Whether swapping is switched on (<c>--hotswap &lt;folder&gt;</c>). When it is off, everything here
    ///     that only reads still works.
    /// </summary>
    bool Enabled
    {
        get;
    }

    /// <summary>Every loaded module DLL with its swap level.</summary>
    IReadOnlyList<ModuleInfo> Modules
    {
        get;
    }

    /// <summary>
    ///     Replaces a module by a version from the module store, on the main thread. The call returns when the
    ///     swap is done or was cancelled; it does not throw for a module that cannot be swapped, the report says
    ///     why.
    /// </summary>
    /// <param name="module">The assembly name.</param>
    /// <param name="version">
    ///     A version number from the store. 0 goes back to the DLL that came with Fluint, or removes the module
    ///     if there is none.
    /// </param>
    SwapReport Swap(string module, int version);

    /// <summary>
    ///     Looks again at every replaced version that was still in memory, and forgets those that are gone. This
    ///     runs a full garbage collection, so do not call it every frame.
    /// </summary>
    IReadOnlyList<UnloadStatus> CheckUnloads();
}
