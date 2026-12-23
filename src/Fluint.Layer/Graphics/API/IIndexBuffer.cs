//
// IIndexBuffer.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System;

namespace Fluint.Layer.Graphics.API;

public interface IIndexBuffer : IDisposable
{
    bool Is16Bit
    {
        get;
    }

    /// <summary>
    ///     Replaces the contents immediately. <typeparamref name="T" /> must be <see cref="ushort" /> or
    ///     <see cref="uint" />.
    /// </summary>
    void Initialize<T>(ReadOnlySpan<T> indices) where T : unmanaged;
}
