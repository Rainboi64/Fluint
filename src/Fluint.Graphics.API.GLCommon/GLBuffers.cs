//
// GLBuffers.cs
//
// Copyright (C) 2021 Yaman Alhalabi

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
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

    public int SizeInBytes
    {
        get;
        private set;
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

        SizeInBytes = size;
    }

    /// <summary>
    ///     Overwrites the start of the existing storage.
    /// </summary>
    protected unsafe void Write(BufferTarget target, ReadOnlySpan<byte> data)
    {
        ThrowIfDisposed();

        if (data.Length > SizeInBytes)
        {
            throw new EngineApiException(Device.BackendName,
                $"{GetType().Name} holds {SizeInBytes} bytes; cannot write {data.Length}.");
        }

        fixed (byte* pointer = data)
        {
            Device.BufferSubData(Handle, target, data.Length, (IntPtr)pointer);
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

    public void Initialize<T>(T[] vertices) where T : unmanaged
    {
        ArgumentNullException.ThrowIfNull(vertices);

        VertexStride = Unsafe.SizeOf<T>();
        Allocate<T>(BufferTarget.ArrayBuffer, vertices, BufferUsageHint.DynamicDraw);
    }
}

public sealed class GLIndexBuffer : GLBuffer, IIndexBuffer
{
    private GLIndexBuffer(GLDevice device) : base(device)
    {
    }

    public bool Is16Bit
    {
        get;
        private init;
    }

    public DrawElementsType ElementType => Is16Bit ? DrawElementsType.UnsignedShort : DrawElementsType.UnsignedInt;

    /// <summary>
    ///     Size of one index in bytes.
    /// </summary>
    public int IndexSize => Is16Bit ? sizeof(ushort) : sizeof(uint);

    public static GLIndexBuffer Create<T>(GLDevice device, T[] indices) where T : unmanaged
    {
        ArgumentNullException.ThrowIfNull(indices);

        if (typeof(T) != typeof(ushort) && typeof(T) != typeof(uint))
        {
            throw new ArgumentException($"Indices must be ushort or uint, not {typeof(T).Name}.", nameof(indices));
        }

        var buffer = new GLIndexBuffer(device)
        {
            Is16Bit = typeof(T) == typeof(ushort)
        };

        // Uploaded through the array-buffer binding point on purpose: the element-array binding is part of
        // whichever vertex array is bound, and filling a buffer should not rewire someone's vertex array.
        buffer.Allocate<T>(BufferTarget.ArrayBuffer, indices, BufferUsageHint.StaticDraw);
        return buffer;
    }
}

public sealed class GLConstantBuffer : GLBuffer, IConstantBuffer
{
    private GLConstantBuffer(GLDevice device) : base(device)
    {
    }

    public static GLConstantBuffer Create<T>(GLDevice device, T constants) where T : unmanaged
    {
        var buffer = new GLConstantBuffer(device);
        buffer.Allocate(BufferTarget.UniformBuffer, new ReadOnlySpan<T>(in constants), BufferUsageHint.DynamicDraw);
        return buffer;
    }

    public void UpdateBuffer<T>(T constants) where T : unmanaged
    {
        Update(MemoryMarshal.AsBytes(new ReadOnlySpan<T>(in constants)));
    }

    /// <summary>
    ///     Copies <paramref name="data" /> into the buffer. The driver queues the copy in order with the draw
    ///     calls around it, so there is no need to wait for the GPU here.
    /// </summary>
    internal void Update(ReadOnlySpan<byte> data)
    {
        Write(BufferTarget.UniformBuffer, data);
    }
}

/// <summary>
///     OpenGL 3.3's way of giving a shader an array it can index: a buffer plus a "buffer texture" that exposes the
///     buffer's bytes as RGBA float texels, read in the shader with <c>texelFetch</c>.
/// </summary>
public sealed class GLStructuredBuffer : GLBuffer, IStructuredBuffer
{
    private const int TexelSize = 4 * sizeof(float);

    public GLStructuredBuffer(GLDevice device) : base(device)
    {
        // The texture follows the buffer: whenever the buffer gets new storage the texture sees it.
        Texture = device.CreateBufferTexture(Handle);
    }

    /// <summary>
    ///     The OpenGL name of the buffer texture.
    /// </summary>
    public int Texture
    {
        get;
    }

    public void UpdateData<T>(T[] data, int count) where T : unmanaged
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, data.Length);

        if (Unsafe.SizeOf<T>() % TexelSize != 0)
        {
            throw new ArgumentException(
                $"{typeof(T).Name} is {Unsafe.SizeOf<T>()} bytes; structured buffer elements must be a multiple of {TexelSize} bytes of floats.");
        }

        Allocate(BufferTarget.TextureBuffer, new ReadOnlySpan<T>(data, 0, count), BufferUsageHint.DynamicDraw);
    }

    protected override void Release()
    {
        GL.DeleteTexture(Texture);
        base.Release();
    }
}
