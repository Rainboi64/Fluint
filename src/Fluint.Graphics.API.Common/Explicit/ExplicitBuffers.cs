//
// ExplicitBuffers.cs
//
// Copyright (C) 2026 Yaman Alhalabi

using System;
using System.Runtime.InteropServices;
using Fluint.Layer.Diagnostics;
using Fluint.Layer.Graphics.API;

namespace Fluint.Graphics.API.Common.Explicit;

/// <summary>
///     A piece of memory both the CPU and the GPU can reach, permanently mapped.
/// </summary>
public abstract class BackingBuffer
{
    protected BackingBuffer(int capacity)
    {
        Capacity = capacity;
    }

    public int Capacity
    {
        get;
    }

    /// <summary>
    ///     Where the CPU sees the memory.
    /// </summary>
    public nint Mapped
    {
        get;
        protected init;
    }

    public unsafe void Write(int offset, ReadOnlySpan<byte> data)
    {
        data.CopyTo(new Span<byte>((byte*)Mapped + offset, Capacity - offset));
    }

    public abstract void Destroy();
}

/// <summary>
///     Part of a <see cref="BackingBuffer" />.
/// </summary>
public readonly record struct BufferSlice(BackingBuffer Buffer, int Offset);

/// <summary>
///     A buffer whose contents are replaced as a whole.
///     <para>
///         The GPU runs a few frames behind the CPU, so the old contents may still be waiting to be read when new
///         ones arrive. Overwriting them would corrupt a frame that has already been handed over. Every update
///         therefore moves to a different piece of memory, and the old one is reused only once the GPU has
///         finished with it. OpenGL drivers do the same behind <c>glBufferData</c>, where it is called renaming.
///     </para>
/// </summary>
public abstract class ExplicitBuffer : GraphicsResource
{
    private readonly ExplicitDevice _device;

    protected ExplicitBuffer(ExplicitDevice device) : base(device)
    {
        _device = device;
    }

    /// <summary>
    ///     The memory that currently holds the contents; null while the buffer is empty.
    /// </summary>
    public BackingBuffer Backing
    {
        get;
        private set;
    }

    protected void Replace<T>(ReadOnlySpan<T> data) where T : unmanaged
    {
        ThrowIfDisposed();
        Release();

        if (data.IsEmpty)
        {
            return;
        }

        var bytes = MemoryMarshal.AsBytes(data);
        Backing = _device.RentBuffer(bytes.Length);
        Backing.Write(0, bytes);
    }

    protected override void Release()
    {
        if (Backing != null)
        {
            _device.ReturnBuffer(Backing);
            Backing = null;
        }
    }
}

public sealed class ExplicitVertexBuffer : ExplicitBuffer, IVertexBuffer
{
    public ExplicitVertexBuffer(ExplicitDevice device) : base(device)
    {
    }

    public int VertexStride
    {
        get;
        private set;
    }

    public unsafe void Initialize<T>(ReadOnlySpan<T> vertices) where T : unmanaged
    {
        VertexStride = sizeof(T);
        Replace(vertices);
    }
}

public sealed class ExplicitIndexBuffer : ExplicitBuffer, IIndexBuffer
{
    public ExplicitIndexBuffer(ExplicitDevice device) : base(device)
    {
    }

    public bool Is16Bit
    {
        get;
        private set;
    }

    /// <summary>
    ///     Size of one index in bytes.
    /// </summary>
    public int IndexSize => Is16Bit ? sizeof(ushort) : sizeof(uint);

    public void Initialize<T>(ReadOnlySpan<T> indices) where T : unmanaged
    {
        if (typeof(T) != typeof(ushort) && typeof(T) != typeof(uint))
        {
            throw new ArgumentException($"Indices must be ushort or uint, not {typeof(T).Name}.", nameof(indices));
        }

        Is16Bit = typeof(T) == typeof(ushort);
        Replace(indices);
    }
}

public sealed class ExplicitStructuredBuffer : ExplicitBuffer, IStructuredBuffer
{
    private const int ElementAlignment = 4 * sizeof(float);

    public ExplicitStructuredBuffer(ExplicitDevice device) : base(device)
    {
    }

    public unsafe void UpdateData<T>(T[] data, int count) where T : unmanaged
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, data.Length);

        if (sizeof(T) % ElementAlignment != 0)
        {
            throw new ArgumentException(
                $"{typeof(T).Name} is {sizeof(T)} bytes; structured buffer elements must be a multiple of {ElementAlignment} bytes of floats.");
        }

        Replace(new ReadOnlySpan<T>(data, 0, count));
    }
}

/// <summary>
///     Keeps its contents on the CPU and copies them to a fresh spot in the frame's upload memory whenever a draw
///     needs them and they changed. That is what lets one constant buffer hold different values for every draw of a
///     frame: each draw is pointed at its own copy.
/// </summary>
public sealed class ExplicitConstantBuffer : BackendConstantBuffer
{
    private readonly byte[] _contents;
    private readonly ExplicitDevice _device;
    private BufferSlice _slice;
    private long _sliceSubmission = -1;

    public ExplicitConstantBuffer(ExplicitDevice device, ReadOnlySpan<byte> contents) : base(device)
    {
        _device = device;
        _contents = contents.ToArray();
    }

    public override int SizeInBytes => _contents.Length;

    public override void Update(ReadOnlySpan<byte> data)
    {
        ThrowIfDisposed();

        if (data.Length > _contents.Length)
        {
            throw new EngineApiException(Device.BackendName,
                $"a constant buffer of {_contents.Length} bytes cannot take {data.Length}.");
        }

        data.CopyTo(_contents);
        _sliceSubmission = -1;
    }

    /// <summary>
    ///     The place in GPU memory that holds the current contents, uploading them if necessary. Upload memory is
    ///     recycled after each submission, so an unchanged buffer is copied again once per submission.
    /// </summary>
    public BufferSlice Resolve()
    {
        ThrowIfDisposed();

        if (_sliceSubmission != _device.SubmissionIndex)
        {
            _slice = _device.Upload(_contents);
            _sliceSubmission = _device.SubmissionIndex;
        }

        return _slice;
    }

    protected override void Release()
    {
    }
}
