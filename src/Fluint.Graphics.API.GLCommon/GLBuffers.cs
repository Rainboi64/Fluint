//
// GLBuffers.cs
//
// Copyright (C) 2021 Yaman Alhalabi

using System;
using System.Runtime.CompilerServices;
using Fluint.Graphics.API.Common;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;
using OpenTK.Graphics.OpenGL4;

namespace Fluint.Graphics.API.GLCommon;

/// <summary>
///     A block of memory on the GPU. An OpenGL buffer has no type: "vertex buffer" or "index buffer" only describes
///     how it is used when something is drawn.
/// </summary>
public abstract class GLBuffer : GLResource
{
    protected GLBuffer(GLDevice device) : base(device)
    {
        Handle = device.CreateBuffer();
    }

    /// <summary>
    ///     The OpenGL buffer name.
    /// </summary>
    public int Handle
    {
        get;
    }

    /// <summary>
    ///     Replaces the buffer's storage with a copy of <paramref name="data" />.
    /// </summary>
    protected unsafe void Allocate<T>(BufferTarget target, ReadOnlySpan<T> data, BufferUsageHint usage)
        where T : unmanaged
    {
        ThrowIfDisposed();

        // The size is computed from the element type and count; a wrong size here either uploads garbage or reads
        // past the end of the array.
        var size = data.Length * sizeof(T);

        fixed (T* pointer = data)
        {
            Device.BufferData(Handle, target, size, (IntPtr)pointer, usage);
        }
    }

    protected override void Release()
    {
        GL.DeleteBuffer(Handle);
    }
}

public sealed class GLVertexBuffer : GLBuffer, IVertexBuffer
{
    public GLVertexBuffer(GLDevice device) : base(device)
    {
    }

    public int VertexStride
    {
        get;
        private set;
    }

    public void Initialize<T>(ReadOnlySpan<T> vertices) where T : unmanaged
    {
        VertexStride = Unsafe.SizeOf<T>();
        Allocate<T>(BufferTarget.ArrayBuffer, vertices, BufferUsageHint.DynamicDraw);
    }
}

public sealed class GLIndexBuffer : GLBuffer, IIndexBuffer
{
    public GLIndexBuffer(GLDevice device) : base(device)
    {
    }

    public bool Is16Bit
    {
        get;
        private set;
    }

    public DrawElementsType ElementType => Is16Bit ? DrawElementsType.UnsignedShort : DrawElementsType.UnsignedInt;

    /// <summary>
    ///     Size of one index in bytes.
    /// </summary>
    public int IndexSize => Is16Bit ? sizeof(ushort) : sizeof(uint);

    public unsafe void Initialize<T>(ReadOnlySpan<T> indices) where T : unmanaged
    {
        if (typeof(T) != typeof(ushort) && typeof(T) != typeof(uint))
        {
            throw new ArgumentException($"Indices must be ushort or uint, not {typeof(T).Name}.", nameof(indices));
        }

        Is16Bit = typeof(T) == typeof(ushort);

        ThrowIfDisposed();
        fixed (T* pointer = indices)
        {
            Device.IndexBufferData(Handle, indices.Length * sizeof(T), (IntPtr)pointer, BufferUsageHint.DynamicDraw);
        }
    }
}

public sealed class GLConstantBuffer : BackendConstantBuffer
{
    public unsafe GLConstantBuffer(GLDevice device, ReadOnlySpan<byte> data) : base(device)
    {
        SizeInBytes = data.Length;
        Handle = device.CreateBuffer();

        fixed (byte* pointer = data)
        {
            device.BufferData(Handle, BufferTarget.UniformBuffer, data.Length, (IntPtr)pointer,
                BufferUsageHint.DynamicDraw);
        }
    }

    /// <summary>
    ///     The OpenGL buffer name.
    /// </summary>
    public int Handle
    {
        get;
    }

    public override int SizeInBytes
    {
        get;
    }

    /// <summary>
    ///     Copies <paramref name="data" /> into the buffer. The driver queues the copy in order with the draw
    ///     calls around it, so there is no need to wait for the GPU here.
    /// </summary>
    public override unsafe void Update(ReadOnlySpan<byte> data)
    {
        ThrowIfDisposed();

        if (data.Length > SizeInBytes)
        {
            throw new EngineApiException(Device.BackendName,
                $"a constant buffer of {SizeInBytes} bytes cannot take {data.Length}.");
        }

        fixed (byte* pointer = data)
        {
            ((GLDevice)Device).BufferSubData(Handle, BufferTarget.UniformBuffer, data.Length, (IntPtr)pointer);
        }
    }

    protected override void Release()
    {
        GL.DeleteBuffer(Handle);
    }
}

/// <summary>
///     An array that shaders can index, four floats per entry. How it reaches the shader depends on the kind of OpenGL.
/// </summary>
public abstract class GLStructuredBuffer(GLDevice device) : GLResource(device), IStructuredBuffer
{
    /// <summary>Size of one entry in bytes.</summary>
    protected const int TexelSize = 4 * sizeof(float);

    public unsafe void UpdateData<T>(T[] data, int count) where T : unmanaged
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, data.Length);

        if (sizeof(T) % TexelSize != 0)
        {
            throw new ArgumentException(
                $"{typeof(T).Name} is {sizeof(T)} bytes; structured buffer elements must be a multiple of {TexelSize} bytes of floats.");
        }

        ThrowIfDisposed();
        fixed (T* pointer = data)
        {
            Upload((IntPtr)pointer, count * sizeof(T));
        }
    }

    /// <summary>
    ///     Lets shaders read it from a texture unit.
    /// </summary>
    public abstract void Bind(int unit);

    protected abstract void Upload(IntPtr data, int sizeInBytes);
}

/// <summary>
///     OpenGL 3.3's way of giving a shader an array it can index: a buffer plus a "buffer texture" that exposes the
///     buffer's bytes as RGBA float texels, read in the shader with <c>texelFetch</c>.
/// </summary>
public sealed class GLBufferTexture : GLStructuredBuffer
{
    private readonly int _buffer;

    public GLBufferTexture(GLDevice device) : base(device)
    {
        // The texture follows the buffer: whenever the buffer gets new storage the texture sees it.
        _buffer = device.CreateBuffer();
        Texture = device.CreateBufferTexture(_buffer);
    }

    /// <summary>
    ///     The OpenGL name of the buffer texture.
    /// </summary>
    public int Texture
    {
        get;
    }

    public override void Bind(int unit)
    {
        Device.BindTextureUnit(unit, TextureTarget.TextureBuffer, Texture);
    }

    protected override void Upload(IntPtr data, int sizeInBytes)
    {
        Device.BufferData(_buffer, BufferTarget.TextureBuffer, sizeInBytes, data, BufferUsageHint.DynamicDraw);
    }

    protected override void Release()
    {
        GL.DeleteTexture(Texture);
        GL.DeleteBuffer(_buffer);
    }
}
