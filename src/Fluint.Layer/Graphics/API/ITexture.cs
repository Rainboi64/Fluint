//
// ITexture.cs
//
// Copyright (C) 2021 Yaman Alhalabi

using System;

namespace Fluint.Layer.Graphics.API;

public interface ITexture : IDisposable
{
    int Width
    {
        get;
    }

    int Height
    {
        get;
    }

    Format Format
    {
        get;
    }

    TextureView View
    {
        get;
    }

    /// <summary>
    ///     Replaces the whole image. <paramref name="data" /> is tightly packed in the texture's
    ///     <see cref="Format" />; its first row is the one sampled at v = 0.
    /// </summary>
    void SetData<T>(T[] data) where T : unmanaged;
}
