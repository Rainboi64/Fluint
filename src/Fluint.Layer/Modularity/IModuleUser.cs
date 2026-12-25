//
// IModuleUser.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;
using System.Collections.Generic;

namespace Fluint.Layer.Modularity;

/// <summary>
///     Optional, for a singleton that runs code of instanced modules on threads of its own, such as the job queue
///     with its handlers. It lets a swap wait until that code has stopped.
/// </summary>
/// <remarks>
///     .NET cannot stop a running method from outside, and a DLL stays in memory while a method of it runs. The
///     one that started the method is the only one who can ask it to end and knows when it did.
/// </remarks>
public interface IModuleUser
{
    /// <summary>
    ///     Stops everything that runs inside <paramref name="leaving" /> and starts nothing new in them. Called on
    ///     the main thread, before the switch, on every swap: the list is empty when a module is only added.
    /// </summary>
    /// <param name="leaving">The objects that are about to be replaced, singletons too. Whoever has something that one of them made lets go of it here.</param>
    /// <param name="patience">How long to wait for running code.</param>
    /// <returns>
    ///     Disposed when the swap is over, whether it worked or was cancelled. From then on, look up the modules
    ///     again: the list is the new one, or the old one.
    /// </returns>
    /// <exception cref="ModuleException">Something did not stop in time. The swap is cancelled.</exception>
    IDisposable StopUsing(IReadOnlyCollection<IModule> leaving, TimeSpan patience);
}
