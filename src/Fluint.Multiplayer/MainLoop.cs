//
// MainLoop.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Threading;
using Fluint.Layer.Threading;

namespace Fluint.Multiplayer;

/// <summary>
///     Runs something on the main thread again and again while a level is shared: soon after a message arrived, and
///     otherwise every few milliseconds, to see what was edited.
/// </summary>
/// <remarks>
///     A program with a window has a main thread. The console program has none: there, commands run on the thread that
///     asked. With a shared level that would be several at once, so this then provides a main thread of its own, and all
///     commands go through it. It stays when the level is no longer shared: ending it would cancel a command that was
///     just handed to it.
/// </remarks>
internal sealed class MainLoop(IMainThreadDispatcher dispatcher, Action tick) : IDisposable
{
    private const int Interval = 8;

    private readonly Lock _gate = new();
    private int _isPosted;
    private volatile bool _isDisposed;
    private volatile bool _isRunning;
    private Thread? _own;
    private Timer? _timer;

    /// <summary>Starts, when it does not run yet. Afterwards the dispatcher has a main thread.</summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_isRunning)
            {
                return;
            }

            _isRunning = true;
            if (!dispatcher.IsBound)
            {
                using var ready = new ManualResetEventSlim();
                _own = new Thread(() => Run(ready)) { IsBackground = true, Name = "Shared level" };
                _own.Start();
                ready.Wait();
            }

            _timer = new Timer(_ => Wake(), null, Interval, Interval);
        }
    }

    /// <summary>Stops calling the action.</summary>
    public void Stop()
    {
        lock (_gate)
        {
            _isRunning = false;
            _timer?.Dispose();
            _timer = null;
        }
    }

    /// <summary>Runs the action soon. From any thread.</summary>
    public void Wake()
    {
        // Without a main thread the action would run right here, in the middle of something else.
        if (_isRunning && dispatcher.IsBound && Interlocked.Exchange(ref _isPosted, 1) == 0)
        {
            dispatcher.Post(Tick);
        }
    }

    public void Dispose()
    {
        Stop();
        _isDisposed = true;
        if (_own != null && _own != Thread.CurrentThread)
        {
            _own.Join(1000);
        }
    }

    private void Tick()
    {
        Volatile.Write(ref _isPosted, 0);
        if (_isRunning && dispatcher.IsMainThread)
        {
            tick();
        }
    }

    private void Run(ManualResetEventSlim ready)
    {
        IMainThreadPump pump;
        try
        {
            pump = dispatcher.BindToCurrentThread();
        }
        catch (InvalidOperationException)
        {
            return; // Somebody was faster, so there is a main thread now.
        }
        finally
        {
            ready.Set();
        }

        using (pump)
        {
            while (!_isDisposed)
            {
                pump.RunPending();
                Thread.Sleep(_isRunning ? 1 : 10);
            }
        }
    }
}
