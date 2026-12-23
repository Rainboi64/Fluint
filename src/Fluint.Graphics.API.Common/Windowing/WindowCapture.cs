//
// WindowCapture.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using System.Threading.Tasks;
using Fluint.Layer.Windowing;

namespace Fluint.Graphics.API.Common.Windowing;

public sealed class WindowCapture : IWindowCapture
{
    private readonly object _gate = new();
    private TaskCompletionSource<WindowImage> _waiting;

    public bool IsWanted
    {
        get
        {
            lock (_gate)
            {
                return _waiting != null;
            }
        }
    }

    public Task<WindowImage> CaptureAsync()
    {
        lock (_gate)
        {
            // Everybody who asks before the next frame gets the same picture. The continuations must not run on the
            // thread that draws.
            _waiting ??= new TaskCompletionSource<WindowImage>(TaskCreationOptions.RunContinuationsAsynchronously);
            return _waiting.Task;
        }
    }

    public void Deliver(WindowImage image)
    {
        Take()?.TrySetResult(image);
    }

    public void Fail(Exception reason)
    {
        Take()?.TrySetException(reason);
    }

    private TaskCompletionSource<WindowImage> Take()
    {
        lock (_gate)
        {
            var waiting = _waiting;
            _waiting = null;
            return waiting;
        }
    }
}
