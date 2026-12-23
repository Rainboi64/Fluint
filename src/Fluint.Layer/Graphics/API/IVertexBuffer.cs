//
// IVertexBuffer.cs
//
// Copyright (C) 2021 Yaman Alhalabi

using System;

namespace Fluint.Layer.Graphics.API;

public interface IVertexBuffer : IDisposable
{
    /// <summary>
    ///     Size of one vertex in bytes.
    /// </summary>
    int VertexStride
    {
        get;
    }

    /// <summary>
    ///     Replaces the contents immediately.
    /// </summary>
    void Initialize<T>(ReadOnlySpan<T> vertices) where T : unmanaged;
}
