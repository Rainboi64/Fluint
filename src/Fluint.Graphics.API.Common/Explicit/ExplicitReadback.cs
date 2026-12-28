//
// ExplicitReadback.cs
//
// Copyright (C) 2026 Yaman Alhalabi
//

using System;
using Fluint.Layer.Graphics.API;

namespace Fluint.Graphics.API.Common.Explicit;

/// <summary>
///     The copy is a part of the frame in which somebody has asked, and is read when the GPU is done with that frame.
/// </summary>
internal sealed class ExplicitReadback(ExplicitDevice device) : IReadback
{
    private BackingBuffer _buffer;
    private int _size;
    private long _submission;

    public bool IsAsked => _buffer != null;

    public double Milliseconds
    {
        get;
        private set;
    }

    public void Ask(TextureView view)
    {
        if (IsAsked)
        {
            throw new InvalidOperationException("The pixels from before were not taken yet.");
        }

        _buffer = device.CopyToBuffer((ExplicitTextureView)view, out _size);
        _submission = device.SubmissionIndex;
    }

    public unsafe byte[] Take(bool waits = false)
    {
        if (!IsAsked || !device.HasFinished(_submission, waits, out var milliseconds))
        {
            return null;
        }

        Milliseconds = milliseconds;
        var pixels = new ReadOnlySpan<byte>((void*)_buffer.Mapped, _size).ToArray();
        Dispose();
        return pixels;
    }

    public void Dispose()
    {
        if (_buffer != null)
        {
            device.ReturnBuffer(_buffer);
            _buffer = null;
        }
    }
}
