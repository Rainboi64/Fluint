//
// GraphicsResource.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using Fluint.Layer.Graphics.API;

namespace Fluint.Graphics.API.Common;

/// <summary>
///     Base class of everything that holds a GPU object. It registers itself with the device when it is created and
///     removes itself when it is disposed, which is what lets the device know what is still alive.
///     <para>
///         <see cref="Dispose" /> is safe to call more than once. There is no finalizer on purpose: finalizers run
///         on their own thread, and GPU objects are only touched on the main one.
///     </para>
/// </summary>
public abstract class GraphicsResource : IDisposable
{
    protected GraphicsResource(GraphicsDeviceBase device)
    {
        Device = device;
        device.Register(this);
    }

    public GraphicsDeviceBase Device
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

    public void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
    }

    /// <summary>
    ///     Deletes the GPU objects. Called exactly once.
    /// </summary>
    protected abstract void Release();
}

/// <summary>
///     The view type of every backend: the contract's view plus who owns it.
/// </summary>
public abstract class BackendTextureView : TextureView
{
    protected BackendTextureView(GraphicsDeviceBase device, GraphicsResource owner, TextureViewType type, int width,
        int height, Format format, int samples = 1)
    {
        Samples = samples;
        Device = device;
        Owner = owner;
        Type = type;
        Width = width;
        Height = height;
        Format = format;
        Id = device.RegisterView(this);
    }

    public GraphicsDeviceBase Device
    {
        get;
    }

    /// <summary>
    ///     The texture this view looks at. Null for the images of the window, which belong to the device.
    /// </summary>
    public GraphicsResource Owner
    {
        get;
    }

    public Format Format
    {
        get;
    }

    /// <summary>
    ///     True when the colour channels are already multiplied by alpha (see <see cref="ISwapChain" />). The UI
    ///     renderer picks its blend state from this.
    /// </summary>
    public bool IsPremultiplied
    {
        get;
        set;
    }

    public void ThrowIfDisposed()
    {
        Owner?.ThrowIfDisposed();
    }
}

/// <summary>
///     A constant buffer whose size the command list can check against the shader.
/// </summary>
public abstract class BackendConstantBuffer : GraphicsResource, IConstantBuffer
{
    protected BackendConstantBuffer(GraphicsDeviceBase device) : base(device)
    {
    }

    public abstract int SizeInBytes
    {
        get;
    }

    public unsafe void UpdateBuffer<T>(T constants) where T : unmanaged
    {
        Update(new ReadOnlySpan<byte>(&constants, sizeof(T)));
    }

    /// <summary>
    ///     Overwrites the start of the buffer.
    /// </summary>
    public abstract void Update(ReadOnlySpan<byte> data);
}
