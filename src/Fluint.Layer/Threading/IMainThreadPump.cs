//
// IMainThreadPump.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;

namespace Fluint.Layer.Threading;

/// <summary>
///     The draining end of an <see cref="IMainThreadDispatcher" />, held by the loop that owns the main thread.
///     Disposing it releases the thread: work that is still queued is cancelled and later calls run inline.
/// </summary>
public interface IMainThreadPump : IDisposable
{
    /// <summary>
    ///     Runs the actions that were queued before this call, in the order they were queued. An action queued
    ///     while this runs waits for the next call, so the work done per frame is bounded. An action that throws
    ///     is reported and the rest still run.
    /// </summary>
    /// <returns>How many actions ran.</returns>
    /// <exception cref="InvalidOperationException">Called from another thread, or from inside a queued action.</exception>
    int RunPending();
}
