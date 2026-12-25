//
// ICoreScheduler.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

#nullable enable

using System;

namespace Fluint.Layer.Playing;

/// <summary>Shares work between the cores of the processor.</summary>
/// <remarks>
///     Not the same as <see cref="Work.IWorkQueue" />, whose jobs are stored, can wait and survive a restart, nor as
///     <see cref="Jobs.IJobManager" />, which calls modules at fixed moments. This is for one calculation that is cut into parts
///     and waited for, some hundred times a second.
/// </remarks>
[Initialization(InitializationMethod.Singleton)]
public interface ICoreScheduler : IModule
{
    /// <summary>
    ///     Calls <paramref name="work" /> once for every part, on several threads at once, the calling one included, and returns
    ///     when all are done. Which part runs where and when is not defined.
    /// </summary>
    /// <param name="parts">How many parts there are.</param>
    /// <param name="cores">How many threads to use at most.</param>
    /// <param name="work">
    ///     Gets the number of the part and of the worker, which is below <paramref name="cores" /> and used by one thread at a
    ///     time. When it throws, no new parts are started, and the exception of the lowest part that failed is thrown here.
    /// </param>
    void Run(int parts, int cores, Action<int, int> work);
}
