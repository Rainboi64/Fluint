//
// IMainThreadDispatcher.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Threading.Tasks;

namespace Fluint.Layer.Threading;

/// <summary>
///     Runs work on the main thread: the one that owns the window, the OpenGL context, ImGui and the editor's
///     state. None of those are safe to touch from another thread, so other threads hand their work over
///     instead of doing it themselves. This is the same idea as a UI dispatcher or a
///     <see cref="System.Threading.SynchronizationContext" />.
/// </summary>
/// <remarks>
///     The main loop claims the thread with <see cref="BindToCurrentThread" /> and drains the queue once per
///     frame. While nothing is bound (the console-only <c>--sdk</c> mode has no window loop) there is no main
///     thread to marshal to, so every call runs inline on the caller.
/// </remarks>
[Initialization(InitializationMethod.Singleton)]
public interface IMainThreadDispatcher : IModule
{
    /// <summary>
    ///     True while a loop has claimed the main thread and is draining the queue.
    /// </summary>
    bool IsBound
    {
        get;
    }

    /// <summary>
    ///     True when the caller is already on the bound main thread.
    /// </summary>
    bool IsMainThread
    {
        get;
    }

    /// <summary>
    ///     Queues <paramref name="action" /> for the next frame and returns at once, even when called on the main
    ///     thread. Use it to defer work (changing a collection that is being enumerated this frame) and for
    ///     fire-and-forget calls from other threads. An exception goes to the loop's error handler.
    /// </summary>
    void Post(Action action);

    /// <summary>
    ///     Runs <paramref name="action" /> on the main thread: inline when already there, queued otherwise. The
    ///     task completes when the action has run and carries its exception if it threw.
    /// </summary>
    Task InvokeAsync(Action action);

    /// <inheritdoc cref="InvokeAsync(System.Action)" />
    Task<T> InvokeAsync<T>(Func<T> function);

    /// <summary>
    ///     Like <see cref="InvokeAsync(System.Action)" />, but blocks the caller until the action has run and
    ///     rethrows its exception. Never block the main thread on a thread that is itself waiting here: the two
    ///     would wait for each other forever.
    /// </summary>
    void Invoke(Action action);

    /// <inheritdoc cref="Invoke(System.Action)" />
    T Invoke<T>(Func<T> function);

    /// <summary>
    ///     Makes the calling thread the main thread. Only the returned pump can drain the queue, so no other
    ///     code can run queued work on the wrong thread.
    /// </summary>
    /// <param name="onUnhandledException">Called on the main thread for every queued action that throws.</param>
    /// <exception cref="InvalidOperationException">A thread is already bound.</exception>
    IMainThreadPump BindToCurrentThread(Action<Exception> onUnhandledException = null);
}
