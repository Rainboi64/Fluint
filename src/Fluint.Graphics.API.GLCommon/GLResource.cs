//
// GLResource.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;

namespace Fluint.Graphics.API.GLCommon;

/// <summary>
///     Base class of everything that holds an OpenGL object. It registers itself with the device when it is
///     created and removes itself when it is disposed, which is what lets the device know what is still alive.
///     <para>
///         <see cref="Dispose" /> is safe to call more than once. That matters because OpenGL reuses the numbers it
///         hands out: deleting "buffer 7" a second time could delete an unrelated buffer that was given the number
///         7 in the meantime.
///     </para>
///     <para>
///         There is no finalizer on purpose. OpenGL objects can only be deleted on the thread that owns the
///         context, and finalizers run on another one.
///     </para>
/// </summary>
public abstract class GLResource : IDisposable
{
    protected GLResource(GLDevice device)
    {
        Device = device;
        device.Register(this);
    }

    public GLDevice Device
    {
        get;
    }

    public bool IsDisposed
    {
        get;
        private set;
    }

    public void Dispose()
    {
        if (IsDisposed)
        {
            return;
        }

        IsDisposed = true;
        Device.Unregister(this);
        Release();
    }

    internal void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
    }

    /// <summary>
    ///     Deletes the OpenGL objects. Called exactly once.
    /// </summary>
    protected abstract void Release();
}
